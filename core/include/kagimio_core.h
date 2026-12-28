/*
 * KagiMio Core C ABI Header (kagimio_core.dll)
 * License: GPL-3.0-or-later
 *
 * Ownership & memory hygiene rules:
 * - Every `char*` returned by this library (except `km_core_version()`) and every non-NULL
 *   string written to an `out_*` pointer MUST be freed with `km_string_free()`.
 * - `km_string_free()` volatile-zeroizes all bytes of the buffer before releasing memory.
 * - `km_core_version()` returns a static string that MUST NOT be passed to `km_string_free()`.
 * - All exported functions catch panics internally and never unwind across the C ABI boundary.
 * - No background push WebSocket, icon fetcher, or update checker is ever started by this library.
 */

#ifndef KAGIMIO_CORE_H
#define KAGIMIO_CORE_H

#include <stdint.h>

#ifdef __cplusplus
extern "C" {
#endif

typedef struct KmCore KmCore;

/* Returns the static NUL-terminated version string. Do NOT call km_string_free() on it. */
const char* km_core_version(void);

/*
 * Opens a KagiMio core instance exclusively inside `data_dir`.
 * Rejects NULL or empty/whitespace-only paths.
 * Returns NULL on error and optionally writes a redacted error string to `*out_err`
 * (free via km_string_free).
 */
KmCore* km_core_new(const char* data_dir, char** out_err);

/* Locks the core, shuts down its internal runtime cleanly, and frees the handle. */
void km_core_free(KmCore* core);

/* Volatile-zeroizes every byte of a library-allocated string and frees it. Safe on NULL. */
void km_string_free(char* s);

/*
 * Returns redacted state JSON:
 *   {"ok":true,"state":"logged_out|locked|unlocked","email":"...","server_url":"...",
 *    "item_count":N,"version":"...","kdf_algorithm":"pbkdf2|argon2id","kdf_iterations":N,
 *    "kdf_memory_mib":M,"kdf_parallelism":P}
 * (`email`, `server_url`, and `kdf_*` are omitted when `state` is "logged_out";
 *  `kdf_memory_mib` and `kdf_parallelism` are omitted when `kdf_algorithm` is "pbkdf2".)
 * Free result with km_string_free().
 */
char* km_core_state_json(KmCore* core);

/* Immediately locks the vault and wipes in-memory keys. Returns 1 on success, 0 on error. */
int32_t km_core_lock(KmCore* core);

/* Pure offline idle check: locks the vault if idle timeout elapsed. Returns 1 if locked, 0 otherwise. */
int32_t km_core_lock_if_idle(KmCore* core);

/*
 * Authenticates with a Bitwarden/Vaultwarden server and performs an initial read-only sync.
 * `two_factor_code` may be NULL or empty (supports optional prefixes "email:", "yubikey:",
 * "totp:", "device:"; bare codes default to Authenticator TOTP).
 * Returns redacted JSON (`{"ok":true|false,...}`). On success or when the password hash is
 * accepted and a two-step / new-device challenge is returned (`KM-TWO-FACTOR-REQUIRED` /
 * `KM-DEVICE-VERIFICATION-REQUIRED`), the response also includes `matched_kdf`:
 *   {"algorithm":"argon2id"|"pbkdf2","iterations":N,"memory_mib":M,"parallelism":P}
 * (`memory_mib` and `parallelism` are omitted when `algorithm` is "pbkdf2").
 * Free result with km_string_free().
 */
char* km_core_login_password(
    KmCore* core,
    const char* server_url,
    const char* email,
    const char* password,
    const char* two_factor_code);

/*
 * Extended login supporting an optional caller-supplied KDF override (`kdf_json`).
 * `two_factor_code` follows the same format as `km_core_login_password()`.
 * `kdf_json` may be NULL or empty (auto from server prelogin, with automatic Bitwarden
 * default Argon2id recovery when prelogin returns an unverified flat legacy PBKDF2 600,000
 * reply), or JSON:
 *   {"algorithm":"auto"}
 *   {"algorithm":"pbkdf2","iterations":600000}
 *   {"algorithm":"argon2id","iterations":6,"memory_mib":32,"parallelism":4}
 * Bounds enforced: PBKDF2 iterations 5000..=100000000; Argon2id iterations 2..=100,
 * memory_mib 16..=1024, parallelism 1..=16. Invalid or out-of-bounds KDF parameters are
 * rejected cleanly with error_code "KM-INVALID-KDF".
 * On success, the exact KDF used is saved so offline `km_core_unlock_master()` matches.
 * Returns redacted JSON (`{"ok":true|false,...}`), including optional `matched_kdf`
 * (`{"algorithm":"argon2id"|"pbkdf2","iterations":N,"memory_mib":M?,"parallelism":P?}`)
 * on success or when advancing to a two-step / new-device challenge.
 * Free result with km_string_free().
 */
char* km_core_login_password_ex(
    KmCore* core,
    const char* server_url,
    const char* email,
    const char* password,
    const char* two_factor_code,
    const char* kdf_json);

/*
 * Unlocks the local vault offline with the master password.
 * Returns redacted JSON (`{"ok":true|false,...}`). Free result with km_string_free().
 */
char* km_core_unlock_master(KmCore* core, const char* password);

/*
 * Performs a read-only vault sync for the currently logged-in account.
 * Returns redacted JSON (`{"ok":true|false,...}`). Free result with km_string_free().
 */
char* km_core_sync_readonly(KmCore* core);

/*
 * Returns strictly redacted item list JSON (`{"ok":true|false,"items":[...]}`).
 * `query` may be NULL or "" to list all non-trashed items.
 * Each item contains ONLY: id, name, username, uri_hosts, folder_id, favorite, has_totp,
 * reprompt, item_type. Never contains passwords, TOTP secrets, or note bodies.
 * Free result with km_string_free().
 */
char* km_core_list_items_json(KmCore* core, const char* query);

/*
 * Extracts a single login item's username, password, and computed current TOTP code.
 * Only succeeds (returns 1) while the vault is unlocked. When locked or on any error, returns 0,
 * sets all non-NULL secret output pointers to NULL, and writes a redacted error to `*out_err`.
 * Free every non-NULL output string with km_string_free().
 */
int32_t km_core_take_login_secret(
    KmCore* core,
    const char* item_id,
    char** out_username,
    char** out_password,
    char** out_totp,
    char** out_err);

/* ============================================================================
 * Session & Auth
 * ============================================================================ */

/*
 * Logs out the current account, wipes in-memory keys, and deletes local session files.
 * Returns redacted JSON (`{"ok":true|false,...}`). Free result with km_string_free().
 */
char* km_core_logout(KmCore* core);

/*
 * Requests that the server send a two-step login verification code by email.
 * Rejects plain HTTP for non-loopback servers (`KM-INSECURE-URL`). Password buffer is
 * zeroized immediately after use.
 * Returns redacted JSON (`{"ok":true|false,...}`). Free result with km_string_free().
 */
char* km_core_request_email_code(
    KmCore* core,
    const char* server_url,
    const char* email,
    const char* password);

/*
 * Extended email verification code request supporting an optional caller-supplied KDF
 * override (`kdf_json`, same schema and validation rules as `km_core_login_password_ex()`).
 * Rejects invalid/out-of-bounds KDF parameters (`KM-INVALID-KDF`) and plain HTTP for
 * non-loopback servers (`KM-INSECURE-URL`). Password buffer is zeroized immediately.
 * Returns redacted JSON (`{"ok":true|false,...}`). Free result with km_string_free().
 */
char* km_core_request_email_code_ex(
    KmCore* core,
    const char* server_url,
    const char* email,
    const char* password,
    const char* kdf_json);

/*
 * Read-only public prelogin inspection (no password, token, or session request is sent).
 * Rejects plain HTTP for non-loopback servers (`KM-INSECURE-URL`).
 * Returns JSON:
 *   {"ok":true,"algorithm":"pbkdf2|argon2id","iterations":N,"memory_mib":M,"parallelism":P,"nested":bool}
 * (`memory_mib` and `parallelism` are omitted when `algorithm` is "pbkdf2")
 * or {"ok":false,"error_code":"...","message":"..."}.
 * Free result with km_string_free().
 */
char* km_core_prelogin_info_json(
    KmCore* core,
    const char* server_url,
    const char* email);

/*
 * Persists and applies the idle auto-lock timeout in minutes (`0` = never auto-lock) so
 * `km_core_lock_if_idle()` honors the configured value. Requires an unlocked vault so
 * `settings.json` can be MAC-signed.
 * Returns redacted JSON (`{"ok":true|false,"auto_lock_minutes":N,...}`).
 * Free result with km_string_free().
 */
char* km_core_set_auto_lock_minutes(KmCore* core, uint32_t minutes);

/* ============================================================================
 * Device Unlock (Windows Hello / Touch ID Key Wrapping)
 * ============================================================================ */

/* Returns 1 if device unlock is enrolled for the current account, 0 otherwise. */
int32_t km_core_has_device_unlock(KmCore* core);

/*
 * Returns the Base64-encoded opaque platform handle stored for device unlock:
 *   {"ok":true,"handle_b64":"..."}
 * or {"ok":false,"error_code":"...","message":"..."} if not enrolled.
 * Free result with km_string_free().
 */
char* km_core_device_unlock_handle(KmCore* core);

/*
 * Enrolls device unlock for the currently unlocked account.
 * `secret_b64` must Base64-decode to at least 32 bytes; `handle_b64` must be non-empty Base64.
 * Requires valid master `password`. All incoming secret buffers are zeroized immediately.
 * Returns redacted JSON (`{"ok":true|false,...}`). Free result with km_string_free().
 */
char* km_core_enable_device_unlock(
    KmCore* core,
    const char* secret_b64,
    const char* handle_b64,
    const char* password);

/*
 * Unlocks the local vault offline using a Base64-encoded hardware-backed device secret.
 * Incoming secret buffer is zeroized immediately after use.
 * Returns redacted JSON (`{"ok":true|false,...}`). Free result with km_string_free().
 */
char* km_core_unlock_with_device(KmCore* core, const char* secret_b64);

/*
 * Disables device unlock and removes stored unlock material (requires an unlocked vault).
 * Returns redacted JSON (`{"ok":true|false,...}`). Free result with km_string_free().
 */
char* km_core_disable_device_unlock(KmCore* core);

/* ============================================================================
 * Rich Redacted Listing & On-Demand Single-Item Detail
 * ============================================================================ */

/*
 * Returns rich, strictly redacted item list JSON (`{"ok":true|false,"items":[...]}`).
 * `query` may be NULL or "" to list all matching items; set `include_trashed` non-zero to
 * include Recycle Bin items.
 * Each item contains ONLY: id, name, username, uri_hosts, folder_id, favorite, has_totp,
 * reprompt, item_type, trashed, shared, revision_date, creation_date (ISO-8601 strings or null).
 * NEVER contains passwords, TOTP secrets, CVVs, card numbers, or note bodies.
 * Free result with km_string_free().
 */
char* km_core_list_vault_items_json(
    KmCore* core,
    const char* query,
    int32_t include_trashed);

/*
 * Fetches a single decrypted vault item's full detail on demand (unlocked only, active or
 * trashed).
 * Returns:
 *   {"ok":true,"item":{"id":...,"item_type":...,"name":...,"favorite":...,"trashed":...,
 *     "shared":...,"notes":...,"username":...,"password":...,"totp_uri":...,"totp_code":...,
 *     "totp_period":...,"totp_remaining":...,"uris":[{"uri":...,"match_mode":"default|domain|
 *     host|starts_with|exact|regex|never"}],"card":{"cardholder_name":...,"number":...,
 *     "exp_month":...,"exp_year":...,"code":...,"brand":...},"revision_date":...,
 *     "creation_date":...}}
 * or {"ok":false,"error_code":...,"message":...}.
 * MUST free/zeroize result with km_string_free().
 */
char* km_core_get_item_detail_json(KmCore* core, const char* item_id);

/* ============================================================================
 * Full Vault CRUD
 * ============================================================================ */

/*
 * Creates a new vault item (`login`, `secure_note`, or `card`) from a UTF-8 JSON payload.
 * Incoming JSON buffer is zeroized immediately after parsing.
 * Supports: item_type ("login"|"secure_note"|"card"), name, username, password, totp,
 * uris ([{"uri":"...","match_mode":"default|domain|host|starts_with|exact|regex|never"}]),
 * notes, favorite, reprompt, folder, card ({cardholder_name,number,exp_month,exp_year,code,brand}).
 * Returns {"ok":true,"item_id":"...","state":"unlocked","item_count":N,...}.
 * Free result with km_string_free().
 */
char* km_core_create_item_json(KmCore* core, const char* item_json);

/*
 * Applies partial updates to an existing active vault item by `item_id`.
 * Incoming patch JSON buffer is zeroized immediately after parsing. Omitted keys are untouched;
 * explicit `null` or `""` clears optional fields.
 * Returns {"ok":true,"item_id":"...","state":"unlocked","item_count":N,...}.
 * Free result with km_string_free().
 */
char* km_core_update_item_json(
    KmCore* core,
    const char* item_id,
    const char* patch_json);

/*
 * Sets (`favorite != 0`) or clears (`favorite == 0`) the favorite flag on an active item.
 * Returns {"ok":true,"item_id":"...","state":"unlocked","item_count":N,...}.
 * Free result with km_string_free().
 */
char* km_core_set_favorite(KmCore* core, const char* item_id, int32_t favorite);

/*
 * Moves an active vault item to the trash (Recycle Bin).
 * Returns {"ok":true,"item_id":"...","state":"unlocked","item_count":N,...}.
 * Free result with km_string_free().
 */
char* km_core_trash_item(KmCore* core, const char* item_id);

/*
 * Restores a trashed vault item from the Recycle Bin.
 * Returns {"ok":true,"item_id":"...","state":"unlocked","item_count":N,...}.
 * Free result with km_string_free().
 */
char* km_core_restore_item(KmCore* core, const char* item_id);

/*
 * Permanently deletes a vault item (whether active or currently in the Recycle Bin).
 * Returns {"ok":true,"item_id":"...","state":"unlocked","item_count":N,...}.
 * Free result with km_string_free().
 */
char* km_core_delete_item(KmCore* core, const char* item_id);

#ifdef __cplusplus
}
#endif

#endif /* KAGIMIO_CORE_H */
