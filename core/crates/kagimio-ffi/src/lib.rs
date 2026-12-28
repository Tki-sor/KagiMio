//! Minimal, memory-safe C ABI (`cdylib` + `rlib`) for KagiMio desktop shells (e.g. Avalonia).
//!
//! Security and isolation invariants:
//! - Every exported function is guarded by `std::panic::catch_unwind`; panics never unwind across FFI.
//! - Every heap-allocated string returned by this library MUST be freed with [`km_string_free`],
//!   which volatile-zeroizes every byte before releasing the allocation.
//! - `km_core_new` requires an explicit isolated data directory and never falls back to shared
//!   or upstream profile paths.
//! - This crate NEVER spawns `push::follow`, NEVER calls `keep_house`, NEVER fetches website
//!   icons, and NEVER performs background update checks.
//! - `km_core_list_items_json` returns strictly redacted summaries and NEVER includes passwords,
//!   TOTP secrets, or secure note bodies.
//! - `km_core_take_login_secret` only succeeds when unlocked and returns single-shot credentials
//!   while immediately zeroizing Rust-side buffers.

use std::{
    ffi::{CStr, CString, c_char},
    panic::{AssertUnwindSafe, catch_unwind},
    path::PathBuf,
    ptr,
    sync::Arc,
    time::Duration,
};

use core_lib::{
    Change, CollectionAccessUser, CollectionDetailsView, CollectionView, Core, Error, FolderView,
    ItemDetail, ItemKind, ItemQuery, KdfParams, LoginRequest, NewItem, OrgUserView,
    OrganizationView, Paths, Property, RedactedItemSummary, ServerUrls, Status, TwoFactorAnswer,
    TwoFactorProvider, UriInput, UriMatch, VaultItemSummary, VaultState,
};
use data_encoding::BASE64;
use serde::{Deserialize, Deserializer, Serialize};
use zeroize::{Zeroize, Zeroizing};

/// Opaque handle owning a [`Core`] instance and a lightweight dedicated Tokio runtime.
pub struct KmCore {
    core: Arc<Core>,
    runtime: Option<tokio::runtime::Runtime>,
}

const VERSION_CSTR: &CStr = match CStr::from_bytes_with_nul(concat!(env!("CARGO_PKG_VERSION"), "\0").as_bytes()) {
    Ok(v) => v,
    Err(_) => unreachable!(),
};

#[derive(Serialize)]
struct StateResponse {
    ok: bool,
    state: &'static str,
    #[serde(skip_serializing_if = "Option::is_none")]
    email: Option<String>,
    #[serde(skip_serializing_if = "Option::is_none")]
    display_name: Option<String>,
    #[serde(skip_serializing_if = "Option::is_none")]
    server_url: Option<String>,
    item_count: usize,
    version: &'static str,
    #[serde(skip_serializing_if = "Option::is_none")]
    kdf_algorithm: Option<&'static str>,
    #[serde(skip_serializing_if = "Option::is_none")]
    kdf_iterations: Option<u32>,
    #[serde(skip_serializing_if = "Option::is_none")]
    kdf_memory_mib: Option<u32>,
    #[serde(skip_serializing_if = "Option::is_none")]
    kdf_parallelism: Option<u32>,
}

#[derive(Serialize)]
struct PreloginInfoResponse {
    ok: bool,
    #[serde(skip_serializing_if = "Option::is_none")]
    algorithm: Option<&'static str>,
    #[serde(skip_serializing_if = "Option::is_none")]
    iterations: Option<u32>,
    #[serde(skip_serializing_if = "Option::is_none")]
    memory_mib: Option<u32>,
    #[serde(skip_serializing_if = "Option::is_none")]
    parallelism: Option<u32>,
    #[serde(skip_serializing_if = "Option::is_none")]
    nested: Option<bool>,
    #[serde(skip_serializing_if = "Option::is_none")]
    error_code: Option<String>,
    #[serde(skip_serializing_if = "Option::is_none")]
    message: Option<&'static str>,
}

#[derive(Deserialize)]
struct KdfOverridePayload {
    algorithm: String,
    #[serde(default)]
    iterations: Option<u32>,
    #[serde(default)]
    memory_mib: Option<u32>,
    #[serde(default)]
    parallelism: Option<u32>,
}

#[derive(Serialize)]
struct KdfResponseInfo {
    algorithm: &'static str,
    iterations: u32,
    #[serde(skip_serializing_if = "Option::is_none")]
    memory_mib: Option<u32>,
    #[serde(skip_serializing_if = "Option::is_none")]
    parallelism: Option<u32>,
}

impl From<&KdfParams> for KdfResponseInfo {
    fn from(kdf: &KdfParams) -> Self {
        match kdf {
            KdfParams::Pbkdf2 { iterations } => Self {
                algorithm: "pbkdf2",
                iterations: *iterations,
                memory_mib: None,
                parallelism: None,
            },
            KdfParams::Argon2id {
                iterations,
                memory_mib,
                parallelism,
            } => Self {
                algorithm: "argon2id",
                iterations: *iterations,
                memory_mib: Some(*memory_mib),
                parallelism: Some(*parallelism),
            },
        }
    }
}

#[derive(Serialize)]
struct ActionResponse {
    ok: bool,
    #[serde(skip_serializing_if = "Option::is_none")]
    item_id: Option<String>,
    #[serde(skip_serializing_if = "Option::is_none")]
    state: Option<&'static str>,
    #[serde(skip_serializing_if = "Option::is_none")]
    email: Option<String>,
    #[serde(skip_serializing_if = "Option::is_none")]
    server_url: Option<String>,
    #[serde(skip_serializing_if = "Option::is_none")]
    item_count: Option<usize>,
    #[serde(skip_serializing_if = "Option::is_none")]
    auto_lock_minutes: Option<u32>,
    #[serde(skip_serializing_if = "Option::is_none")]
    error_code: Option<String>,
    #[serde(skip_serializing_if = "Option::is_none")]
    message: Option<&'static str>,
    #[serde(skip_serializing_if = "Option::is_none")]
    two_factor_providers: Option<Vec<&'static str>>,
    #[serde(skip_serializing_if = "Option::is_none")]
    matched_kdf: Option<KdfResponseInfo>,
}

#[derive(Serialize)]
struct ListResponse {
    ok: bool,
    items: Vec<RedactedItemSummary>,
    #[serde(skip_serializing_if = "Option::is_none")]
    error_code: Option<String>,
    #[serde(skip_serializing_if = "Option::is_none")]
    message: Option<&'static str>,
}

#[derive(Serialize)]
struct VaultListResponse {
    ok: bool,
    items: Vec<VaultItemSummary>,
    #[serde(skip_serializing_if = "Option::is_none")]
    error_code: Option<String>,
    #[serde(skip_serializing_if = "Option::is_none")]
    message: Option<&'static str>,
}

#[derive(Serialize)]
struct DeviceHandleResponse {
    ok: bool,
    #[serde(skip_serializing_if = "Option::is_none")]
    handle_b64: Option<String>,
    #[serde(skip_serializing_if = "Option::is_none")]
    error_code: Option<String>,
    #[serde(skip_serializing_if = "Option::is_none")]
    message: Option<&'static str>,
}

#[derive(Serialize)]
struct DetailUriDto<'a> {
    uri: &'a str,
    match_mode: &'static str,
}

#[derive(Serialize)]
struct DetailCardDto<'a> {
    cardholder_name: Option<&'a str>,
    number: Option<&'a str>,
    exp_month: Option<&'a str>,
    exp_year: Option<&'a str>,
    code: Option<&'a str>,
    brand: Option<&'a str>,
}

#[derive(Serialize)]
struct ItemDetailDto<'a> {
    id: &'a str,
    item_type: ItemKind,
    name: &'a str,
    favorite: bool,
    trashed: bool,
    shared: bool,
    folder_id: Option<&'a str>,
    folder_name: Option<&'a str>,
    organization_id: Option<&'a str>,
    organization_name: Option<&'a str>,
    collection_ids: &'a [String],
    can_edit: bool,
    can_view_password: bool,
    notes: Option<&'a str>,
    username: Option<&'a str>,
    password: Option<&'a str>,
    totp_uri: Option<&'a str>,
    totp_code: Option<&'a str>,
    totp_period: Option<u64>,
    totp_remaining: Option<u64>,
    uris: Vec<DetailUriDto<'a>>,
    card: Option<DetailCardDto<'a>>,
    revision_date: Option<&'a str>,
    creation_date: Option<&'a str>,
}

#[derive(Serialize)]
struct ItemDetailResponse<'a> {
    ok: bool,
    #[serde(skip_serializing_if = "Option::is_none")]
    item: Option<ItemDetailDto<'a>>,
    #[serde(skip_serializing_if = "Option::is_none")]
    error_code: Option<String>,
    #[serde(skip_serializing_if = "Option::is_none")]
    message: Option<&'static str>,
}

fn vault_state_str(state: VaultState) -> &'static str {
    match state {
        VaultState::LoggedOut => "logged_out",
        VaultState::Locked => "locked",
        VaultState::Unlocked => "unlocked",
    }
}

fn kdf_fields(
    kdf: Option<&KdfParams>,
) -> (
    Option<&'static str>,
    Option<u32>,
    Option<u32>,
    Option<u32>,
) {
    match kdf {
        Some(KdfParams::Pbkdf2 { iterations }) => (Some("pbkdf2"), Some(*iterations), None, None),
        Some(KdfParams::Argon2id {
            iterations,
            memory_mib,
            parallelism,
        }) => (
            Some("argon2id"),
            Some(*iterations),
            Some(*memory_mib),
            Some(*parallelism),
        ),
        None => (None, None, None, None),
    }
}

fn parse_kdf_json(raw: Option<&str>) -> Result<Option<KdfParams>, (&'static str, &'static str)> {
    let Some(text) = raw.map(str::trim).filter(|s| !s.is_empty()) else {
        return Ok(None);
    };
    let payload: KdfOverridePayload =
        serde_json::from_str(text).map_err(|_| ("KM-INVALID-KDF", "invalid KDF JSON payload"))?;
    let kdf = match payload.algorithm.trim().to_ascii_lowercase().as_str() {
        "auto" => return Ok(None),
        "pbkdf2" => {
            let iterations = payload
                .iterations
                .ok_or(("KM-INVALID-KDF", "PBKDF2 requires iterations"))?;
            KdfParams::Pbkdf2 { iterations }
        }
        "argon2id" => {
            let iterations = payload.iterations.ok_or((
                "KM-INVALID-KDF",
                "Argon2id requires iterations, memory_mib, and parallelism",
            ))?;
            let memory_mib = payload.memory_mib.ok_or((
                "KM-INVALID-KDF",
                "Argon2id requires iterations, memory_mib, and parallelism",
            ))?;
            let parallelism = payload.parallelism.ok_or((
                "KM-INVALID-KDF",
                "Argon2id requires iterations, memory_mib, and parallelism",
            ))?;
            KdfParams::Argon2id {
                iterations,
                memory_mib,
                parallelism,
            }
        }
        _ => return Err(("KM-INVALID-KDF", "unsupported KDF algorithm")),
    };
    kdf.check()
        .map_err(|_| ("KM-INVALID-KDF", "KDF parameters are out of allowed bounds"))?;
    Ok(Some(kdf))
}

fn prelogin_error_json(code: &str, message: &'static str) -> *mut c_char {
    json_c_string(&PreloginInfoResponse {
        ok: false,
        algorithm: None,
        iterations: None,
        memory_mib: None,
        parallelism: None,
        nested: None,
        error_code: Some(code.to_owned()),
        message: Some(message),
    })
}

fn provider_name(provider: TwoFactorProvider) -> &'static str {
    match provider {
        TwoFactorProvider::Authenticator => "authenticator",
        TwoFactorProvider::Email => "email",
        TwoFactorProvider::Duo => "duo",
        TwoFactorProvider::Yubikey => "yubikey",
        TwoFactorProvider::OrganizationDuo => "organization_duo",
        TwoFactorProvider::WebAuthn => "webauthn",
        TwoFactorProvider::Other(_) => "other",
    }
}

/// Maps any [`Error`] into a strictly redacted `(error_code, static_message)` pair.
///
/// Raw OAuth bodies, server stack traces, passwords, emails, and user inputs are never echoed.
fn redact_error(error: &Error, report: Option<&str>) -> (String, &'static str) {
    match error {
        Error::NotLoggedIn => ("KM-NOT-LOGGED-IN".to_owned(), "not logged in"),
        Error::Locked => ("KM-LOCKED".to_owned(), "vault is locked"),
        Error::InvalidCredentials => (
            report
                .filter(|code| code.starts_with("KM-"))
                .unwrap_or("KM-INVALID-CREDENTIALS")
                .to_owned(),
            "incorrect email or master password",
        ),
        Error::WrongPassword => ("KM-WRONG-PASSWORD".to_owned(), "incorrect master password"),
        Error::TwoFactorRequired(_) => (
            "KM-TWO-FACTOR-REQUIRED".to_owned(),
            "two-step login code is required",
        ),
        Error::DeviceVerificationRequired => (
            "KM-DEVICE-VERIFICATION-REQUIRED".to_owned(),
            "new device verification code is required",
        ),
        Error::InvalidCode(_) => ("KM-INVALID-CODE".to_owned(), "invalid verification code"),
        Error::SessionExpired => (
            "KM-SESSION-EXPIRED".to_owned(),
            "session expired; please log in again",
        ),
        Error::PasswordRequired => (
            "KM-PASSWORD-REQUIRED".to_owned(),
            "master password verification is required",
        ),
        Error::NotFound(_) => ("KM-NOT-FOUND".to_owned(), "item not found"),
        Error::Ambiguous { .. } | Error::AmbiguousSend { .. } => (
            "KM-AMBIGUOUS".to_owned(),
            "multiple items match the query",
        ),
        Error::NoSuchField(_) => ("KM-NO-SUCH-FIELD".to_owned(), "requested field is not available"),
        Error::Network(_) => ("KM-NETWORK".to_owned(), "could not reach server"),
        Error::Server(_) => ("KM-SERVER".to_owned(), "server rejected the request"),
        Error::Unsupported(detail) => {
            if detail.contains("newer client") || detail.contains("Update KagiMio") {
                (
                    "KM-CLIENT-VERSION".to_owned(),
                    "server requires a newer client version",
                )
            } else if detail.contains("attachments") {
                (
                    "KM-UNSUPPORTED-ATTACHMENTS".to_owned(),
                    "items with attachments cannot be migrated via share yet",
                )
            } else {
                (
                    "KM-UNSUPPORTED".to_owned(),
                    "account or server feature is not supported",
                )
            }
        }
        Error::InvalidInput(detail) => {
            if detail.contains("plain HTTP") {
                (
                    "KM-INSECURE-URL".to_owned(),
                    "plain HTTP is not allowed for remote servers",
                )
            } else if detail.contains("not set up") {
                (
                    "KM-DEVICE-UNLOCK-NOT-CONFIGURED".to_owned(),
                    "device unlock is not configured",
                )
            } else if detail.contains("no longer valid") || detail.contains("keys have changed") {
                (
                    "KM-DEVICE-UNLOCK-INVALID".to_owned(),
                    "device unlock credential is no longer valid",
                )
            } else if detail.contains("invalid KDF") {
                ("KM-INVALID-KDF".to_owned(), "invalid KDF parameters")
            } else if detail.contains("password is hidden") {
                (
                    "KM-PERMISSION-DENIED".to_owned(),
                    "cannot copy an item whose password is hidden",
                )
            } else if detail.contains("permission") {
                (
                    "KM-PERMISSION-DENIED".to_owned(),
                    "insufficient permission for this operation",
                )
            } else if detail.contains("already exists") {
                (
                    "KM-ALREADY-EXISTS".to_owned(),
                    "a folder with that name already exists",
                )
            } else {
                ("KM-INVALID-INPUT".to_owned(), "invalid input")
            }
        }
        Error::Crypto(_) => ("KM-CRYPTO".to_owned(), "cryptographic operation failed"),
        Error::Storage(_) => ("KM-STORAGE".to_owned(), "local storage operation failed"),
    }
}

/// Allocates a NUL-terminated heap C string. Callers must free via [`km_string_free`].
fn alloc_c_string(text: &str) -> *mut c_char {
    match CString::new(text.as_bytes()) {
        Ok(cstr) => cstr.into_raw(),
        Err(_) => {
            let mut sanitized: Vec<u8> = text
                .as_bytes()
                .iter()
                .map(|&b| if b == 0 { b' ' } else { b })
                .collect();
            let raw = CString::new(sanitized.as_slice())
                .map(CString::into_raw)
                .unwrap_or(ptr::null_mut());
            sanitized.zeroize();
            raw
        }
    }
}

/// Allocates a heap C string from a secret buffer, rejecting interior NUL bytes.
fn alloc_secret_c_string(secret: &Zeroizing<String>) -> Result<*mut c_char, (&'static str, &'static str)> {
    CString::new(secret.as_bytes())
        .map(CString::into_raw)
        .map_err(|_| ("KM-INVALID-SECRET", "secret contains an invalid NUL byte"))
}

fn json_c_string<T: Serialize>(value: &T) -> *mut c_char {
    match serde_json::to_string(value) {
        Ok(json) => alloc_c_string(&json),
        Err(_) => alloc_c_string(
            r#"{"ok":false,"error_code":"KM-INTERNAL","message":"failed to encode response"}"#,
        ),
    }
}

/// Serializes `value` containing decrypted secrets into a [`Zeroizing`] buffer before copying
/// to a heap C string (which the caller must free/zeroize via [`km_string_free`]).
fn json_secret_c_string<T: Serialize>(value: &T) -> *mut c_char {
    match serde_json::to_string(value) {
        Ok(json) => {
            let json = Zeroizing::new(json);
            alloc_c_string(&json)
        }
        Err(_) => alloc_c_string(
            r#"{"ok":false,"error_code":"KM-INTERNAL","message":"failed to encode response"}"#,
        ),
    }
}

fn error_action_json(code: &str, message: &'static str) -> *mut c_char {
    json_c_string(&ActionResponse {
        ok: false,
        item_id: None,
        state: None,
        email: None,
        server_url: None,
        item_count: None,
        auto_lock_minutes: None,
        error_code: Some(code.to_owned()),
        message: Some(message),
        two_factor_providers: None,
        matched_kdf: None,
    })
}

fn status_action_json(status: Status) -> *mut c_char {
    status_action_json_with_kdf(status, None)
}

fn status_action_json_with_kdf(status: Status, matched_kdf: Option<&KdfParams>) -> *mut c_char {
    let logged_in = status.state != VaultState::LoggedOut;
    json_c_string(&ActionResponse {
        ok: true,
        item_id: None,
        state: Some(vault_state_str(status.state)),
        email: if logged_in { status.email } else { None },
        server_url: if logged_in { status.server } else { None },
        item_count: Some(status.items.unwrap_or(0)),
        auto_lock_minutes: None,
        error_code: None,
        message: None,
        two_factor_providers: None,
        matched_kdf: matched_kdf.map(KdfResponseInfo::from),
    })
}

fn item_action_json(item_id: String, status: Status) -> *mut c_char {
    let logged_in = status.state != VaultState::LoggedOut;
    json_c_string(&ActionResponse {
        ok: true,
        item_id: Some(item_id),
        state: Some(vault_state_str(status.state)),
        email: if logged_in { status.email } else { None },
        server_url: if logged_in { status.server } else { None },
        item_count: Some(status.items.unwrap_or(0)),
        auto_lock_minutes: None,
        error_code: None,
        message: None,
        two_factor_providers: None,
        matched_kdf: None,
    })
}

fn error_to_action_json(error: &Error, report: Option<&str>) -> *mut c_char {
    error_to_action_json_with_kdf(error, report, None)
}

fn error_to_action_json_with_kdf(
    error: &Error,
    report: Option<&str>,
    matched_kdf: Option<&KdfParams>,
) -> *mut c_char {
    let (code, message) = redact_error(error, report);
    let providers = match error {
        Error::TwoFactorRequired(list) => Some(list.iter().copied().map(provider_name).collect()),
        _ => None,
    };
    json_c_string(&ActionResponse {
        ok: false,
        item_id: None,
        state: None,
        email: None,
        server_url: None,
        item_count: None,
        auto_lock_minutes: None,
        error_code: Some(code),
        message: Some(message),
        two_factor_providers: providers,
        matched_kdf: matched_kdf.map(KdfResponseInfo::from),
    })
}

unsafe fn read_c_str(ptr: *const c_char) -> Result<String, (&'static str, &'static str)> {
    if ptr.is_null() {
        return Err(("KM-INVALID-INPUT", "required string argument is null"));
    }
    let cstr = unsafe { CStr::from_ptr(ptr) };
    cstr.to_str()
        .map(str::to_owned)
        .map_err(|_| ("KM-INVALID-INPUT", "string argument is not valid UTF-8"))
}

unsafe fn read_c_secret(ptr: *const c_char) -> Result<Zeroizing<String>, (&'static str, &'static str)> {
    if ptr.is_null() {
        return Err(("KM-INVALID-INPUT", "required secret argument is null"));
    }
    let cstr = unsafe { CStr::from_ptr(ptr) };
    cstr.to_str()
        .map(|s| Zeroizing::new(s.to_owned()))
        .map_err(|_| ("KM-INVALID-INPUT", "secret argument is not valid UTF-8"))
}

unsafe fn read_optional_c_str(ptr: *const c_char) -> Result<Option<String>, (&'static str, &'static str)> {
    if ptr.is_null() {
        return Ok(None);
    }
    let cstr = unsafe { CStr::from_ptr(ptr) };
    cstr.to_str()
        .map(|s| {
            let trimmed = s.trim();
            if trimmed.is_empty() {
                None
            } else {
                Some(trimmed.to_owned())
            }
        })
        .map_err(|_| ("KM-INVALID-INPUT", "optional string argument is not valid UTF-8"))
}

unsafe fn write_out_string(slot: *mut *mut c_char, value: *mut c_char) {
    if !slot.is_null() {
        unsafe {
            *slot = value;
        }
    } else if !value.is_null() {
        unsafe {
            km_string_free(value);
        }
    }
}

unsafe fn clear_out_slot(slot: *mut *mut c_char) {
    if !slot.is_null() {
        unsafe {
            *slot = ptr::null_mut();
        }
    }
}

fn parse_two_factor_input(raw: Option<String>) -> (Option<TwoFactorAnswer>, Option<String>) {
    let Some(code) = raw else {
        return (None, None);
    };
    if let Some(rest) = code.strip_prefix("device:") {
        return (None, Some(rest.trim().to_owned()));
    }
    if let Some(rest) = code.strip_prefix("email:") {
        return (
            Some(TwoFactorAnswer {
                provider: TwoFactorProvider::Email,
                code: rest.trim().to_owned(),
            }),
            None,
        );
    }
    if let Some(rest) = code.strip_prefix("yubikey:") {
        return (
            Some(TwoFactorAnswer {
                provider: TwoFactorProvider::Yubikey,
                code: rest.trim().to_owned(),
            }),
            None,
        );
    }
    if let Some(rest) = code.strip_prefix("totp:") {
        return (
            Some(TwoFactorAnswer {
                provider: TwoFactorProvider::Authenticator,
                code: rest.trim().to_owned(),
            }),
            None,
        );
    }
    (
        Some(TwoFactorAnswer {
            provider: TwoFactorProvider::Authenticator,
            code,
        }),
        None,
    )
}

/// Returns a static NUL-terminated version string (e.g. `"0.1.0"`).
///
/// The returned pointer has static lifetime and MUST NOT be passed to [`km_string_free`].
#[unsafe(no_mangle)]
pub extern "C" fn km_core_version() -> *const c_char {
    catch_unwind(|| VERSION_CSTR.as_ptr()).unwrap_or(VERSION_CSTR.as_ptr())
}

/// Creates a new [`KmCore`] handle bound exclusively to `data_dir`.
///
/// Rejects NULL or empty/whitespace-only paths so the core can never accidentally touch a
/// shared or upstream directory. On failure, writes a redacted error string to `out_err` (if
/// non-NULL; must be freed with [`km_string_free`]) and returns NULL.
///
/// # Safety
/// `data_dir` must be a valid NUL-terminated UTF-8 string; `out_err` may be NULL or a valid
/// writable pointer.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn km_core_new(
    data_dir: *const c_char,
    out_err: *mut *mut c_char,
) -> *mut KmCore {
    unsafe { clear_out_slot(out_err) };
    let result = catch_unwind(AssertUnwindSafe(|| {
        let dir = match unsafe { read_c_str(data_dir) } {
            Ok(path) => path,
            Err((code, msg)) => {
                unsafe { write_out_string(out_err, alloc_c_string(&format!("{code}: {msg}"))) };
                return ptr::null_mut();
            }
        };
        let trimmed = dir.trim();
        if trimmed.is_empty() {
            unsafe {
                write_out_string(
                    out_err,
                    alloc_c_string("KM-INVALID-INPUT: data_dir must be a non-empty path"),
                )
            };
            return ptr::null_mut();
        }
        let paths = Paths::in_dir(PathBuf::from(trimmed));
        let core = match Core::open(paths) {
            Ok(core) => Arc::new(core),
            Err(error) => {
                let (code, msg) = redact_error(&error, None);
                unsafe { write_out_string(out_err, alloc_c_string(&format!("{code}: {msg}"))) };
                return ptr::null_mut();
            }
        };
        let runtime = match tokio::runtime::Builder::new_multi_thread()
            .worker_threads(2)
            .thread_name("kagimio-core")
            .enable_all()
            .build()
        {
            Ok(rt) => rt,
            Err(_) => {
                unsafe {
                    write_out_string(
                        out_err,
                        alloc_c_string("KM-INTERNAL: failed to initialize runtime"),
                    )
                };
                return ptr::null_mut();
            }
        };
        Box::into_raw(Box::new(KmCore {
            core,
            runtime: Some(runtime),
        }))
    }));
    match result {
        Ok(handle) => handle,
        Err(_) => {
            unsafe { write_out_string(out_err, alloc_c_string("KM-PANIC: internal panic")) };
            ptr::null_mut()
        }
    }
}

/// Locks the core (wiping in-memory keys), waits briefly for any in-flight runtime tasks to
/// settle, shuts down the Tokio runtime, and frees the [`KmCore`] handle.
///
/// # Safety
/// `core` must be NULL or a live pointer previously returned by [`km_core_new`], and must not
/// be used after this call.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn km_core_free(core: *mut KmCore) {
    let _ = catch_unwind(AssertUnwindSafe(|| {
        if core.is_null() {
            return;
        }
        let mut boxed = unsafe { Box::from_raw(core) };
        boxed.core.lock();
        if let Some(runtime) = boxed.runtime.take() {
            runtime.shutdown_timeout(Duration::from_secs(5));
        }
    }));
}

/// Volatile-zeroizes every byte of a heap string returned by this library and frees it.
///
/// Passing NULL is a safe no-op.
///
/// # Safety
/// `s` must be NULL or a pointer previously returned by this library (excluding
/// [`km_core_version`]).
#[unsafe(no_mangle)]
pub unsafe extern "C" fn km_string_free(s: *mut c_char) {
    let _ = catch_unwind(AssertUnwindSafe(|| {
        if s.is_null() {
            return;
        }
        let cstr = unsafe { CString::from_raw(s) };
        let mut bytes = cstr.into_bytes_with_nul();
        bytes.zeroize();
    }));
}

/// Returns a redacted JSON snapshot of the current core state:
/// `{"ok":true,"state":"logged_out|locked|unlocked","email":...,"server_url":...,"item_count":N,"version":"...","kdf_algorithm":...,"kdf_iterations":...,"kdf_memory_mib":...,"kdf_parallelism":...}`.
///
/// Caller must free the returned string via [`km_string_free`].
///
/// # Safety
/// `core` must be a valid [`KmCore`] pointer returned by [`km_core_new`].
#[unsafe(no_mangle)]
pub unsafe extern "C" fn km_core_state_json(core: *mut KmCore) -> *mut c_char {
    catch_unwind(AssertUnwindSafe(|| {
        if core.is_null() {
            return error_action_json("KM-INVALID-INPUT", "core handle is null");
        }
        let handle = unsafe { &*core };
        let status = handle.core.status();
        let logged_in = status.state != VaultState::LoggedOut;
        let (kdf_algorithm, kdf_iterations, kdf_memory_mib, kdf_parallelism) =
            kdf_fields(if logged_in { status.kdf.as_ref() } else { None });
        json_c_string(&StateResponse {
            ok: true,
            state: vault_state_str(status.state),
            email: if logged_in { status.email } else { None },
            display_name: if logged_in { status.display_name } else { None },
            server_url: if logged_in { status.server } else { None },
            item_count: status.items.unwrap_or(0),
            version: core_lib::VERSION,
            kdf_algorithm,
            kdf_iterations,
            kdf_memory_mib,
            kdf_parallelism,
        })
    }))
    .unwrap_or_else(|_| error_action_json("KM-PANIC", "internal panic"))
}

/// Immediately locks the vault and forgets all in-memory decryption keys.
///
/// Returns `1` on success, `0` if `core` is NULL or an internal panic occurred.
///
/// # Safety
/// `core` must be a valid [`KmCore`] pointer returned by [`km_core_new`].
#[unsafe(no_mangle)]
pub unsafe extern "C" fn km_core_lock(core: *mut KmCore) -> i32 {
    catch_unwind(AssertUnwindSafe(|| {
        if core.is_null() {
            return 0;
        }
        let handle = unsafe { &*core };
        handle.core.lock();
        1
    }))
    .unwrap_or(0)
}

/// Pure offline idle-timeout check: locks the vault and forgets in-memory keys if the idle
/// timeout has elapsed.
///
/// Returns `1` if the vault was locked by this call, `0` otherwise.
///
/// # Safety
/// `core` must be a valid [`KmCore`] pointer returned by [`km_core_new`].
#[unsafe(no_mangle)]
pub unsafe extern "C" fn km_core_lock_if_idle(core: *mut KmCore) -> i32 {
    catch_unwind(AssertUnwindSafe(|| {
        if core.is_null() {
            return 0;
        }
        let handle = unsafe { &*core };
        i32::from(handle.core.lock_if_idle())
    }))
    .unwrap_or(0)
}

unsafe fn login_password_impl(
    core: *mut KmCore,
    server_url: *const c_char,
    email: *const c_char,
    password: *const c_char,
    two_factor_code: *const c_char,
    kdf_json: *const c_char,
) -> *mut c_char {
    catch_unwind(AssertUnwindSafe(|| {
        if core.is_null() {
            return error_action_json("KM-INVALID-INPUT", "core handle is null");
        }
        let server = match unsafe { read_c_str(server_url) } {
            Ok(v) => v,
            Err((code, msg)) => return error_action_json(code, msg),
        };
        let email = match unsafe { read_c_str(email) } {
            Ok(v) => v,
            Err((code, msg)) => return error_action_json(code, msg),
        };
        let password = match unsafe { read_c_secret(password) } {
            Ok(v) => v,
            Err((code, msg)) => return error_action_json(code, msg),
        };
        let two_factor_raw = match unsafe { read_optional_c_str(two_factor_code) } {
            Ok(v) => v,
            Err((code, msg)) => {
                drop(password);
                return error_action_json(code, msg);
            }
        };
        let kdf_raw = match unsafe { read_optional_c_str(kdf_json) } {
            Ok(v) => v,
            Err((code, msg)) => {
                drop(password);
                return error_action_json(code, msg);
            }
        };
        let kdf_override = match parse_kdf_json(kdf_raw.as_deref()) {
            Ok(v) => v,
            Err((code, msg)) => {
                drop(password);
                return error_action_json(code, msg);
            }
        };
        let (two_factor, device_verification_code) = parse_two_factor_input(two_factor_raw);
        let request = LoginRequest {
            server,
            email,
            password,
            allow_unencrypted: false,
            two_factor,
            device_verification_code,
            kdf_override,
        };

        let handle = unsafe { &*core };
        let Some(runtime) = handle.runtime.as_ref() else {
            return error_action_json("KM-INTERNAL", "runtime is not active");
        };
        let mut report = None;
        let mut matched_kdf = None;
        let outcome = runtime.block_on(handle.core.login_with_diagnostics(
            request,
            &mut report,
            &mut matched_kdf,
        ));
        match outcome {
            Ok(status) => status_action_json_with_kdf(status, matched_kdf.as_ref()),
            Err(error) => {
                let kdf_hint = if matches!(
                    error,
                    Error::TwoFactorRequired(_) | Error::DeviceVerificationRequired
                ) {
                    matched_kdf.as_ref()
                } else {
                    None
                };
                error_to_action_json_with_kdf(&error, report.as_deref(), kdf_hint)
            }
        }
    }))
    .unwrap_or_else(|_| error_action_json("KM-PANIC", "internal panic"))
}

/// Authenticates with a Bitwarden/Vaultwarden server using email and master password, then
/// performs an initial read-only sync.
///
/// `two_factor_code` may be NULL or empty. Optional prefixes `email:`, `yubikey:`, `totp:`, or
/// `device:` select the challenge channel; bare codes default to Authenticator TOTP.
/// The password buffer is zeroized immediately after use. Errors are strictly redacted.
/// Caller must free the returned JSON string via [`km_string_free`].
///
/// # Safety
/// `core` must be a valid [`KmCore`] pointer; `server_url`, `email`, and `password` must be
/// valid NUL-terminated UTF-8 strings; `two_factor_code` may be NULL or a valid UTF-8 C string.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn km_core_login_password(
    core: *mut KmCore,
    server_url: *const c_char,
    email: *const c_char,
    password: *const c_char,
    two_factor_code: *const c_char,
) -> *mut c_char {
    unsafe {
        login_password_impl(
            core,
            server_url,
            email,
            password,
            two_factor_code,
            ptr::null(),
        )
    }
}

/// Authenticates with a Bitwarden/Vaultwarden server using email, master password, optional
/// two-step code, and optional explicit KDF override JSON, then performs an initial read-only sync.
///
/// `kdf_json` may be NULL or empty (use server prelogin parameters), or JSON:
/// - `{"algorithm":"auto"}` (use server prelogin parameters)
/// - `{"algorithm":"pbkdf2","iterations":600000}`
/// - `{"algorithm":"argon2id","iterations":6,"memory_mib":32,"parallelism":4}`
///
/// Out-of-bounds or invalid KDF JSON is rejected cleanly with `KM-INVALID-KDF`.
/// The password buffer is zeroized immediately after use. Errors are strictly redacted.
/// Caller must free the returned JSON string via [`km_string_free`].
///
/// # Safety
/// `core` must be a valid [`KmCore`] pointer; `server_url`, `email`, and `password` must be
/// valid NUL-terminated UTF-8 strings; `two_factor_code` and `kdf_json` may be NULL or valid
/// UTF-8 C strings.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn km_core_login_password_ex(
    core: *mut KmCore,
    server_url: *const c_char,
    email: *const c_char,
    password: *const c_char,
    two_factor_code: *const c_char,
    kdf_json: *const c_char,
) -> *mut c_char {
    unsafe {
        login_password_impl(
            core,
            server_url,
            email,
            password,
            two_factor_code,
            kdf_json,
        )
    }
}

/// Unlocks the local vault offline using the master password.
///
/// The password buffer is zeroized immediately after key derivation.
/// Caller must free the returned JSON string via [`km_string_free`].
///
/// # Safety
/// `core` must be a valid [`KmCore`] pointer; `password` must be a valid NUL-terminated UTF-8 string.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn km_core_unlock_master(
    core: *mut KmCore,
    password: *const c_char,
) -> *mut c_char {
    catch_unwind(AssertUnwindSafe(|| {
        if core.is_null() {
            return error_action_json("KM-INVALID-INPUT", "core handle is null");
        }
        let password = match unsafe { read_c_secret(password) } {
            Ok(v) => v,
            Err((code, msg)) => return error_action_json(code, msg),
        };
        let handle = unsafe { &*core };
        let Some(runtime) = handle.runtime.as_ref() else {
            return error_action_json("KM-INTERNAL", "runtime is not active");
        };
        let outcome = runtime.block_on(handle.core.unlock(&password));
        drop(password);
        match outcome {
            Ok(status) => status_action_json(status),
            Err(error) => error_to_action_json(&error, None),
        }
    }))
    .unwrap_or_else(|_| error_action_json("KM-PANIC", "internal panic"))
}

/// Performs a read-only vault sync for the currently logged-in account (never writes to the server).
///
/// Caller must free the returned JSON string via [`km_string_free`].
///
/// # Safety
/// `core` must be a valid [`KmCore`] pointer returned by [`km_core_new`].
#[unsafe(no_mangle)]
pub unsafe extern "C" fn km_core_sync_readonly(core: *mut KmCore) -> *mut c_char {
    catch_unwind(AssertUnwindSafe(|| {
        if core.is_null() {
            return error_action_json("KM-INVALID-INPUT", "core handle is null");
        }
        let handle = unsafe { &*core };
        let Some(runtime) = handle.runtime.as_ref() else {
            return error_action_json("KM-INTERNAL", "runtime is not active");
        };
        match runtime.block_on(handle.core.sync()) {
            Ok(status) => status_action_json(status),
            Err(error) => error_to_action_json(&error, None),
        }
    }))
    .unwrap_or_else(|_| error_action_json("KM-PANIC", "internal panic"))
}

/// Returns a strictly redacted JSON list of vault items matching `query` (NULL or `""` lists all
/// non-trashed items).
///
/// Each item contains ONLY `id`, `name`, `username`, `uri_hosts`, `folder_id`, `favorite`,
/// `has_totp`, `reprompt`, and `item_type`. Passwords, TOTP secrets, and secure notes are NEVER
/// included. When locked or logged out, returns `"ok": false` with `"items": []` and a redacted
/// error code (`KM-LOCKED` / `KM-NOT-LOGGED-IN`).
///
/// Caller must free the returned JSON string via [`km_string_free`].
///
/// # Safety
/// `core` must be a valid [`KmCore`] pointer; `query` may be NULL or a valid UTF-8 C string.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn km_core_list_items_json(
    core: *mut KmCore,
    query: *const c_char,
) -> *mut c_char {
    catch_unwind(AssertUnwindSafe(|| {
        if core.is_null() {
            return json_c_string(&ListResponse {
                ok: false,
                items: Vec::new(),
                error_code: Some("KM-INVALID-INPUT".to_owned()),
                message: Some("core handle is null"),
            });
        }
        let query = match unsafe { read_optional_c_str(query) } {
            Ok(q) => q.unwrap_or_default(),
            Err((code, msg)) => {
                return json_c_string(&ListResponse {
                    ok: false,
                    items: Vec::new(),
                    error_code: Some(code.to_owned()),
                    message: Some(msg),
                });
            }
        };
        let handle = unsafe { &*core };
        match handle.core.list_redacted(&query) {
            Ok(items) => json_c_string(&ListResponse {
                ok: true,
                items,
                error_code: None,
                message: None,
            }),
            Err(error) => {
                let (code, msg) = redact_error(&error, None);
                json_c_string(&ListResponse {
                    ok: false,
                    items: Vec::new(),
                    error_code: Some(code),
                    message: Some(msg),
                })
            }
        }
    }))
    .unwrap_or_else(|_| {
        json_c_string(&ListResponse {
            ok: false,
            items: Vec::new(),
            error_code: Some("KM-PANIC".to_owned()),
            message: Some("internal panic"),
        })
    })
}

/// Extracts a single login item's username, password, and computed current TOTP code.
///
/// Fails with return code `0` (and sets every non-NULL output pointer to NULL) unless the vault
/// is currently unlocked and `item_id` refers to a login item. Every non-NULL string written to
/// `out_username`, `out_password`, `out_totp`, or `out_err` MUST be freed with [`km_string_free`].
///
/// Returns `1` on success, `0` on failure.
///
/// # Safety
/// `core` must be a valid [`KmCore`] pointer; `item_id` must be a valid UTF-8 C string; each
/// `out_*` parameter may be NULL or a valid writable pointer.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn km_core_take_login_secret(
    core: *mut KmCore,
    item_id: *const c_char,
    out_username: *mut *mut c_char,
    out_password: *mut *mut c_char,
    out_totp: *mut *mut c_char,
    out_err: *mut *mut c_char,
) -> i32 {
    unsafe {
        clear_out_slot(out_username);
        clear_out_slot(out_password);
        clear_out_slot(out_totp);
        clear_out_slot(out_err);
    }
    let result = catch_unwind(AssertUnwindSafe(|| {
        if core.is_null() {
            unsafe {
                write_out_string(
                    out_err,
                    alloc_c_string("KM-INVALID-INPUT: core handle is null"),
                )
            };
            return 0;
        }
        let id = match unsafe { read_c_str(item_id) } {
            Ok(v) if !v.trim().is_empty() => v,
            Ok(_) => {
                unsafe {
                    write_out_string(
                        out_err,
                        alloc_c_string("KM-INVALID-INPUT: item_id cannot be empty"),
                    )
                };
                return 0;
            }
            Err((code, msg)) => {
                unsafe { write_out_string(out_err, alloc_c_string(&format!("{code}: {msg}"))) };
                return 0;
            }
        };
        let handle = unsafe { &*core };
        let secret = match handle.core.take_login_secret(&id) {
            Ok(secret) => secret,
            Err(error) => {
                let (code, msg) = redact_error(&error, None);
                unsafe { write_out_string(out_err, alloc_c_string(&format!("{code}: {msg}"))) };
                return 0;
            }
        };

        let user_ptr = if !out_username.is_null() {
            match secret.username.as_ref() {
                Some(u) => match alloc_secret_c_string(u) {
                    Ok(p) => p,
                    Err((code, msg)) => {
                        unsafe {
                            write_out_string(out_err, alloc_c_string(&format!("{code}: {msg}")))
                        };
                        return 0;
                    }
                },
                None => ptr::null_mut(),
            }
        } else {
            ptr::null_mut()
        };

        let pass_ptr = if !out_password.is_null() {
            match secret.password.as_ref() {
                Some(p) => match alloc_secret_c_string(p) {
                    Ok(ptr_val) => ptr_val,
                    Err((code, msg)) => {
                        unsafe {
                            km_string_free(user_ptr);
                            write_out_string(out_err, alloc_c_string(&format!("{code}: {msg}")));
                        }
                        return 0;
                    }
                },
                None => ptr::null_mut(),
            }
        } else {
            ptr::null_mut()
        };

        let totp_ptr = if !out_totp.is_null() {
            match secret.totp_code.as_ref() {
                Some(t) => match alloc_secret_c_string(t) {
                    Ok(ptr_val) => ptr_val,
                    Err((code, msg)) => {
                        unsafe {
                            km_string_free(user_ptr);
                            km_string_free(pass_ptr);
                            write_out_string(out_err, alloc_c_string(&format!("{code}: {msg}")));
                        }
                        return 0;
                    }
                },
                None => ptr::null_mut(),
            }
        } else {
            ptr::null_mut()
        };

        // Explicitly drop Rust-side Zeroizing buffers before returning pointers to caller.
        drop(secret);

        unsafe {
            write_out_string(out_username, user_ptr);
            write_out_string(out_password, pass_ptr);
            write_out_string(out_totp, totp_ptr);
        }
        1
    }));
    match result {
        Ok(rc) => rc,
        Err(_) => {
            unsafe {
                clear_out_slot(out_username);
                clear_out_slot(out_password);
                clear_out_slot(out_totp);
                write_out_string(out_err, alloc_c_string("KM-PANIC: internal panic"));
            }
            0
        }
    }
}

// =============================================================================================
// Production C ABI Extensions: Session/Auth, Device Unlock, Rich Listing, Detail, Vault CRUD
// =============================================================================================

fn uri_match_str(mode: UriMatch) -> &'static str {
    match mode {
        UriMatch::Default => "default",
        UriMatch::Domain => "domain",
        UriMatch::Host => "host",
        UriMatch::StartsWith => "starts_with",
        UriMatch::Exact => "exact",
        UriMatch::RegularExpression => "regex",
        UriMatch::Never => "never",
    }
}

fn parse_uri_match(mode: Option<&str>) -> Result<UriMatch, (&'static str, &'static str)> {
    let Some(raw) = mode.map(str::trim).filter(|s| !s.is_empty()) else {
        return Ok(UriMatch::Default);
    };
    match raw.to_ascii_lowercase().as_str() {
        "default" => Ok(UriMatch::Default),
        "domain" => Ok(UriMatch::Domain),
        "host" => Ok(UriMatch::Host),
        "starts_with" => Ok(UriMatch::StartsWith),
        "exact" => Ok(UriMatch::Exact),
        "regex" | "regular_expression" => Ok(UriMatch::RegularExpression),
        "never" => Ok(UriMatch::Never),
        _ => Err(("KM-INVALID-INPUT", "invalid URI match_mode")),
    }
}

fn parse_item_kind(raw: Option<&str>) -> Result<ItemKind, (&'static str, &'static str)> {
    let Some(raw) = raw.map(str::trim).filter(|s| !s.is_empty()) else {
        return Err(("KM-INVALID-INPUT", "item_type is required"));
    };
    match raw.to_ascii_lowercase().as_str() {
        "login" => Ok(ItemKind::Login),
        "secure_note" | "note" => Ok(ItemKind::SecureNote),
        "card" => Ok(ItemKind::Card),
        _ => Err(("KM-INVALID-INPUT", "unsupported item_type")),
    }
}

fn decode_b64_secret(
    raw: &Zeroizing<String>,
) -> Result<Zeroizing<Vec<u8>>, (&'static str, &'static str)> {
    BASE64
        .decode(raw.trim().as_bytes())
        .map(Zeroizing::new)
        .map_err(|_| ("KM-INVALID-INPUT", "invalid base64 encoding"))
}

fn detail_response_json(detail: &ItemDetail) -> *mut c_char {
    let uris = detail
        .uris
        .iter()
        .map(|u| DetailUriDto {
            uri: u.uri.as_str(),
            match_mode: uri_match_str(u.match_mode),
        })
        .collect();
    let card = detail.card.as_ref().map(|c| DetailCardDto {
        cardholder_name: c.cardholder_name.as_deref().map(String::as_str),
        number: c.number.as_deref().map(String::as_str),
        exp_month: c.exp_month.as_deref().map(String::as_str),
        exp_year: c.exp_year.as_deref().map(String::as_str),
        code: c.code.as_deref().map(String::as_str),
        brand: c.brand.as_deref().map(String::as_str),
    });
    json_secret_c_string(&ItemDetailResponse {
        ok: true,
        item: Some(ItemDetailDto {
            id: detail.id.as_str(),
            item_type: detail.item_type,
            name: detail.name.as_str(),
            favorite: detail.favorite,
            trashed: detail.trashed,
            shared: detail.shared,
            folder_id: detail.folder_id.as_deref(),
            folder_name: detail.folder_name.as_deref(),
            organization_id: detail.organization_id.as_deref(),
            organization_name: detail.organization_name.as_deref(),
            collection_ids: &detail.collection_ids,
            can_edit: detail.can_edit,
            can_view_password: detail.can_view_password,
            notes: detail.notes.as_deref().map(String::as_str),
            username: detail.username.as_deref().map(String::as_str),
            password: detail.password.as_deref().map(String::as_str),
            totp_uri: detail.totp_uri.as_deref().map(String::as_str),
            totp_code: detail.totp_code.as_deref().map(String::as_str),
            totp_period: detail.totp_period,
            totp_remaining: detail.totp_remaining,
            uris,
            card,
            revision_date: detail.revision_date.as_deref(),
            creation_date: detail.creation_date.as_deref(),
        }),
        error_code: None,
        message: None,
    })
}

fn null_as_default_vec<'de, D, T>(deserializer: D) -> Result<Vec<T>, D::Error>
where
    D: Deserializer<'de>,
    T: Deserialize<'de>,
{
    Ok(Option::<Vec<T>>::deserialize(deserializer)?.unwrap_or_default())
}

#[derive(Deserialize)]
#[serde(untagged)]
enum UriInputDto {
    Bare(String),
    Detailed {
        uri: String,
        #[serde(default)]
        match_mode: Option<String>,
    },
}

impl UriInputDto {
    fn into_uri_input(self) -> Result<UriInput, (&'static str, &'static str)> {
        match self {
            UriInputDto::Bare(uri) => {
                if uri.trim().is_empty() {
                    return Err(("KM-INVALID-INPUT", "URI cannot be empty"));
                }
                Ok(UriInput {
                    uri,
                    matching: UriMatch::Default,
                })
            }
            UriInputDto::Detailed { uri, match_mode } => {
                if uri.trim().is_empty() {
                    return Err(("KM-INVALID-INPUT", "URI cannot be empty"));
                }
                let matching = parse_uri_match(match_mode.as_deref())?;
                Ok(UriInput { uri, matching })
            }
        }
    }
}

#[derive(Deserialize, Default)]
struct CardPayload {
    #[serde(default)]
    cardholder_name: Option<String>,
    #[serde(default)]
    number: Option<String>,
    #[serde(default)]
    exp_month: Option<String>,
    #[serde(default)]
    exp_year: Option<String>,
    #[serde(default)]
    code: Option<String>,
    #[serde(default)]
    brand: Option<String>,
}

impl Drop for CardPayload {
    fn drop(&mut self) {
        if let Some(s) = &mut self.cardholder_name {
            s.zeroize();
        }
        if let Some(s) = &mut self.number {
            s.zeroize();
        }
        if let Some(s) = &mut self.exp_month {
            s.zeroize();
        }
        if let Some(s) = &mut self.exp_year {
            s.zeroize();
        }
        if let Some(s) = &mut self.code {
            s.zeroize();
        }
        if let Some(s) = &mut self.brand {
            s.zeroize();
        }
    }
}

#[derive(Deserialize)]
struct CreateItemPayload {
    #[serde(default, alias = "type")]
    item_type: Option<String>,
    #[serde(default)]
    name: String,
    #[serde(default)]
    username: Option<String>,
    #[serde(default)]
    password: Option<String>,
    #[serde(default, alias = "totp_uri")]
    totp: Option<String>,
    #[serde(default, deserialize_with = "null_as_default_vec")]
    uris: Vec<UriInputDto>,
    #[serde(default)]
    notes: Option<String>,
    #[serde(default)]
    favorite: Option<bool>,
    #[serde(default)]
    reprompt: Option<bool>,
    #[serde(default)]
    folder: Option<String>,
    #[serde(default)]
    folder_id: Option<String>,
    #[serde(default)]
    organization_id: Option<String>,
    #[serde(default)]
    collection_ids: Option<Vec<String>>,
    #[serde(default)]
    card: Option<CardPayload>,
    // Optional flat card fields when `card` object is omitted.
    #[serde(default)]
    cardholder_name: Option<String>,
    #[serde(default)]
    number: Option<String>,
    #[serde(default)]
    exp_month: Option<String>,
    #[serde(default)]
    exp_year: Option<String>,
    #[serde(default)]
    code: Option<String>,
    #[serde(default)]
    brand: Option<String>,
}

impl Drop for CreateItemPayload {
    fn drop(&mut self) {
        if let Some(s) = &mut self.username {
            s.zeroize();
        }
        if let Some(s) = &mut self.password {
            s.zeroize();
        }
        if let Some(s) = &mut self.totp {
            s.zeroize();
        }
        if let Some(s) = &mut self.notes {
            s.zeroize();
        }
        if let Some(s) = &mut self.cardholder_name {
            s.zeroize();
        }
        if let Some(s) = &mut self.number {
            s.zeroize();
        }
        if let Some(s) = &mut self.exp_month {
            s.zeroize();
        }
        if let Some(s) = &mut self.exp_year {
            s.zeroize();
        }
        if let Some(s) = &mut self.code {
            s.zeroize();
        }
        if let Some(s) = &mut self.brand {
            s.zeroize();
        }
    }
}

#[derive(Default)]
enum PatchString {
    #[default]
    Missing,
    Null,
    Value(Zeroizing<String>),
}

impl PatchString {
    fn take_option(&mut self) -> Option<Option<String>> {
        match std::mem::take(self) {
            PatchString::Missing => None,
            PatchString::Null => Some(None),
            PatchString::Value(mut v) => {
                if v.is_empty() {
                    Some(None)
                } else {
                    Some(Some(std::mem::take(&mut *v)))
                }
            }
        }
    }
}

fn deserialize_patch_string<'de, D>(deserializer: D) -> Result<PatchString, D::Error>
where
    D: Deserializer<'de>,
{
    match Option::<String>::deserialize(deserializer)? {
        None => Ok(PatchString::Null),
        Some(s) if s.is_empty() => Ok(PatchString::Null),
        Some(s) => Ok(PatchString::Value(Zeroizing::new(s))),
    }
}

#[derive(Deserialize, Default)]
struct CardPatchPayload {
    #[serde(default, deserialize_with = "deserialize_patch_string")]
    cardholder_name: PatchString,
    #[serde(default, deserialize_with = "deserialize_patch_string")]
    number: PatchString,
    #[serde(default, deserialize_with = "deserialize_patch_string")]
    exp_month: PatchString,
    #[serde(default, deserialize_with = "deserialize_patch_string")]
    exp_year: PatchString,
    #[serde(default, deserialize_with = "deserialize_patch_string")]
    code: PatchString,
    #[serde(default, deserialize_with = "deserialize_patch_string")]
    brand: PatchString,
}

#[derive(Deserialize, Default)]
struct UpdateItemPayload {
    #[serde(default)]
    name: Option<String>,
    #[serde(default, deserialize_with = "deserialize_patch_string")]
    username: PatchString,
    #[serde(default, deserialize_with = "deserialize_patch_string")]
    password: PatchString,
    #[serde(
        default,
        alias = "totp_uri",
        deserialize_with = "deserialize_patch_string"
    )]
    totp: PatchString,
    #[serde(default, deserialize_with = "deserialize_patch_string")]
    notes: PatchString,
    #[serde(default)]
    favorite: Option<bool>,
    #[serde(default)]
    reprompt: Option<bool>,
    #[serde(default, deserialize_with = "deserialize_patch_string")]
    folder: PatchString,
    #[serde(default)]
    folder_id: Option<String>,
    #[serde(default)]
    set_folder: bool,
    #[serde(default)]
    collection_ids: Option<Vec<String>>,
    #[serde(default)]
    uris: Option<Vec<UriInputDto>>,
    #[serde(default)]
    card: Option<CardPatchPayload>,
    // Optional flat card fields when `card` object is omitted.
    #[serde(default, deserialize_with = "deserialize_patch_string")]
    cardholder_name: PatchString,
    #[serde(default, deserialize_with = "deserialize_patch_string")]
    number: PatchString,
    #[serde(default, deserialize_with = "deserialize_patch_string")]
    exp_month: PatchString,
    #[serde(default, deserialize_with = "deserialize_patch_string")]
    exp_year: PatchString,
    #[serde(default, deserialize_with = "deserialize_patch_string")]
    code: PatchString,
    #[serde(default, deserialize_with = "deserialize_patch_string")]
    brand: PatchString,
}

fn non_empty_opt(opt: Option<String>) -> Option<String> {
    opt.filter(|s| !s.is_empty())
}

struct ParsedCreateItem {
    item: NewItem,
    folder_id: Option<String>,
    organization_id: Option<String>,
    collection_ids: Vec<String>,
}

fn build_new_item(
    mut payload: CreateItemPayload,
) -> Result<ParsedCreateItem, (&'static str, &'static str)> {
    let kind = parse_item_kind(payload.item_type.as_deref())?;
    let name = payload.name.trim().to_owned();
    if name.is_empty() {
        return Err(("KM-INVALID-INPUT", "item name is required"));
    }
    let mut item = NewItem::named(kind, &name);
    item.notes = non_empty_opt(payload.notes.take());
    item.folder = non_empty_opt(payload.folder.take());
    item.favorite = payload.favorite.unwrap_or(false);
    item.reprompt = payload.reprompt.unwrap_or(false);
    let folder_id = non_empty_opt(payload.folder_id.take().map(|s| s.trim().to_owned()));
    let organization_id =
        non_empty_opt(payload.organization_id.take().map(|s| s.trim().to_owned()));
    let collection_ids = payload.collection_ids.take().unwrap_or_default();

    match kind {
        ItemKind::Login => {
            item.username = non_empty_opt(payload.username.take());
            item.password = non_empty_opt(payload.password.take());
            item.totp = non_empty_opt(payload.totp.take());
            let mut uris = Vec::with_capacity(payload.uris.len());
            for dto in std::mem::take(&mut payload.uris) {
                uris.push(dto.into_uri_input()?);
            }
            item.uris = uris;
        }
        ItemKind::SecureNote => {}
        ItemKind::Card => {
            let mut card = payload.card.take().unwrap_or_default();
            let fields = [
                (
                    Property::CardholderName,
                    card.cardholder_name
                        .take()
                        .or_else(|| payload.cardholder_name.take()),
                ),
                (
                    Property::CardNumber,
                    card.number.take().or_else(|| payload.number.take()),
                ),
                (
                    Property::CardExpiryMonth,
                    card.exp_month.take().or_else(|| payload.exp_month.take()),
                ),
                (
                    Property::CardExpiryYear,
                    card.exp_year.take().or_else(|| payload.exp_year.take()),
                ),
                (
                    Property::CardSecurityCode,
                    card.code.take().or_else(|| payload.code.take()),
                ),
                (
                    Property::CardBrand,
                    card.brand.take().or_else(|| payload.brand.take()),
                ),
            ];
            for (prop, value) in fields {
                if let Some(v) = non_empty_opt(value) {
                    item.properties.push((prop, v));
                }
            }
        }
        _ => return Err(("KM-INVALID-INPUT", "unsupported item_type")),
    }
    Ok(ParsedCreateItem {
        item,
        folder_id,
        organization_id,
        collection_ids,
    })
}

fn build_changes(
    mut payload: UpdateItemPayload,
) -> Result<(Vec<Change>, Option<Vec<String>>), (&'static str, &'static str)> {
    let mut changes = Vec::new();
    if let Some(name) = payload.name.take() {
        if name.trim().is_empty() {
            return Err(("KM-INVALID-INPUT", "item name cannot be empty"));
        }
        changes.push(Change::Name(name));
    }
    if let Some(username) = payload.username.take_option() {
        changes.push(Change::Username(username));
    }
    if let Some(password) = payload.password.take_option() {
        changes.push(Change::Password(password));
    }
    if let Some(totp) = payload.totp.take_option() {
        changes.push(Change::Totp(totp));
    }
    if let Some(notes) = payload.notes.take_option() {
        changes.push(Change::Notes(notes));
    }
    if let Some(favorite) = payload.favorite {
        changes.push(Change::Favorite(favorite));
    }
    if let Some(reprompt) = payload.reprompt {
        changes.push(Change::Reprompt(reprompt));
    }
    if payload.set_folder {
        let fid = non_empty_opt(payload.folder_id.take().map(|s| s.trim().to_owned()));
        changes.push(Change::FolderId(fid));
    } else if let Some(fid) = non_empty_opt(payload.folder_id.take().map(|s| s.trim().to_owned())) {
        changes.push(Change::FolderId(Some(fid)));
    } else if let Some(folder) = payload.folder.take_option() {
        changes.push(Change::Folder(folder));
    }
    if let Some(raw_uris) = payload.uris.take() {
        let mut uris = Vec::with_capacity(raw_uris.len());
        for dto in raw_uris {
            uris.push(dto.into_uri_input()?);
        }
        changes.push(Change::Uris(uris));
    }
    if let Some(mut card) = payload.card.take() {
        let pairs = [
            (Property::CardholderName, card.cardholder_name.take_option()),
            (Property::CardNumber, card.number.take_option()),
            (Property::CardExpiryMonth, card.exp_month.take_option()),
            (Property::CardExpiryYear, card.exp_year.take_option()),
            (Property::CardSecurityCode, card.code.take_option()),
            (Property::CardBrand, card.brand.take_option()),
        ];
        for (prop, opt) in pairs {
            if let Some(val) = opt {
                changes.push(Change::Set(prop, val));
            }
        }
    } else {
        let pairs = [
            (
                Property::CardholderName,
                payload.cardholder_name.take_option(),
            ),
            (Property::CardNumber, payload.number.take_option()),
            (Property::CardExpiryMonth, payload.exp_month.take_option()),
            (Property::CardExpiryYear, payload.exp_year.take_option()),
            (Property::CardSecurityCode, payload.code.take_option()),
            (Property::CardBrand, payload.brand.take_option()),
        ];
        for (prop, opt) in pairs {
            if let Some(val) = opt {
                changes.push(Change::Set(prop, val));
            }
        }
    }
    let collection_ids = payload.collection_ids.take();
    if changes.is_empty() && collection_ids.is_none() {
        return Err(("KM-INVALID-INPUT", "no changes specified"));
    }
    Ok((changes, collection_ids))
}

/// Logs out the current account, wipes all in-memory keys, and deletes local session files.
///
/// Caller must free the returned JSON string via [`km_string_free`].
///
/// # Safety
/// `core` must be a valid [`KmCore`] pointer returned by [`km_core_new`].
#[unsafe(no_mangle)]
pub unsafe extern "C" fn km_core_logout(core: *mut KmCore) -> *mut c_char {
    catch_unwind(AssertUnwindSafe(|| {
        if core.is_null() {
            return error_action_json("KM-INVALID-INPUT", "core handle is null");
        }
        let handle = unsafe { &*core };
        match handle.core.logout() {
            Ok(()) => status_action_json(handle.core.status()),
            Err(error) => error_to_action_json(&error, None),
        }
    }))
    .unwrap_or_else(|_| error_action_json("KM-PANIC", "internal panic"))
}

unsafe fn request_email_code_impl(
    core: *mut KmCore,
    server_url: *const c_char,
    email: *const c_char,
    password: *const c_char,
    kdf_json: *const c_char,
) -> *mut c_char {
    catch_unwind(AssertUnwindSafe(|| {
        if core.is_null() {
            return error_action_json("KM-INVALID-INPUT", "core handle is null");
        }
        let server = match unsafe { read_c_str(server_url) } {
            Ok(v) => v,
            Err((code, msg)) => return error_action_json(code, msg),
        };
        let email = match unsafe { read_c_str(email) } {
            Ok(v) => v,
            Err((code, msg)) => return error_action_json(code, msg),
        };
        let password = match unsafe { read_c_secret(password) } {
            Ok(v) => v,
            Err((code, msg)) => return error_action_json(code, msg),
        };
        let kdf_raw = match unsafe { read_optional_c_str(kdf_json) } {
            Ok(v) => v,
            Err((code, msg)) => {
                drop(password);
                return error_action_json(code, msg);
            }
        };
        let kdf_override = match parse_kdf_json(kdf_raw.as_deref()) {
            Ok(v) => v,
            Err((code, msg)) => {
                drop(password);
                return error_action_json(code, msg);
            }
        };
        match ServerUrls::from_base(&server) {
            Ok(urls) if urls.is_unencrypted() => {
                drop(password);
                return error_action_json(
                    "KM-INSECURE-URL",
                    "plain HTTP is not allowed for remote servers",
                );
            }
            Err(error) => {
                drop(password);
                return error_to_action_json(&error, None);
            }
            Ok(_) => {}
        }
        let handle = unsafe { &*core };
        let Some(runtime) = handle.runtime.as_ref() else {
            drop(password);
            return error_action_json("KM-INTERNAL", "runtime is not active");
        };
        let outcome = runtime.block_on(
            handle
                .core
                .request_email_code_with_kdf(&server, &email, &password, kdf_override),
        );
        drop(password);
        match outcome {
            Ok(()) => status_action_json(handle.core.status()),
            Err(error) => error_to_action_json(&error, None),
        }
    }))
    .unwrap_or_else(|_| error_action_json("KM-PANIC", "internal panic"))
}

/// Requests that the server send a two-step login verification code by email.
///
/// Rejects plain HTTP for non-loopback servers (`KM-INSECURE-URL`). The password buffer is
/// zeroized immediately after key derivation.
/// Caller must free the returned JSON string via [`km_string_free`].
///
/// # Safety
/// `core` must be a valid [`KmCore`] pointer; `server_url`, `email`, and `password` must be
/// valid NUL-terminated UTF-8 strings.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn km_core_request_email_code(
    core: *mut KmCore,
    server_url: *const c_char,
    email: *const c_char,
    password: *const c_char,
) -> *mut c_char {
    unsafe { request_email_code_impl(core, server_url, email, password, ptr::null()) }
}

/// Requests that the server send a two-step login verification code by email, optionally
/// overriding the KDF parameters returned by the server's prelogin endpoint.
///
/// `kdf_json` follows the same format as [`km_core_login_password_ex`]. Rejects invalid or
/// out-of-bounds KDF parameters with `KM-INVALID-KDF` and remote plain HTTP with
/// `KM-INSECURE-URL`. The password buffer is zeroized immediately after key derivation.
/// Caller must free the returned JSON string via [`km_string_free`].
///
/// # Safety
/// `core` must be a valid [`KmCore`] pointer; `server_url`, `email`, and `password` must be
/// valid NUL-terminated UTF-8 strings; `kdf_json` may be NULL or a valid UTF-8 C string.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn km_core_request_email_code_ex(
    core: *mut KmCore,
    server_url: *const c_char,
    email: *const c_char,
    password: *const c_char,
    kdf_json: *const c_char,
) -> *mut c_char {
    unsafe { request_email_code_impl(core, server_url, email, password, kdf_json) }
}

/// Fetches public key derivation settings from the server's prelogin endpoint without sending
/// any password, token, or session request.
///
/// Returns:
/// `{"ok":true,"algorithm":"pbkdf2|argon2id","iterations":N,"memory_mib":...,"parallelism":...,"nested":bool}`
/// (with `memory_mib` and `parallelism` omitted for `pbkdf2`), or
/// `{"ok":false,"error_code":"...","message":"..."}`.
///
/// Rejects remote plain HTTP with `KM-INSECURE-URL`.
/// Caller must free the returned JSON string via [`km_string_free`].
///
/// # Safety
/// `core` must be a valid [`KmCore`] pointer; `server_url` and `email` must be valid
/// NUL-terminated UTF-8 strings.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn km_core_prelogin_info_json(
    core: *mut KmCore,
    server_url: *const c_char,
    email: *const c_char,
) -> *mut c_char {
    catch_unwind(AssertUnwindSafe(|| {
        if core.is_null() {
            return prelogin_error_json("KM-INVALID-INPUT", "core handle is null");
        }
        let server = match unsafe { read_c_str(server_url) } {
            Ok(v) => v,
            Err((code, msg)) => return prelogin_error_json(code, msg),
        };
        let email = match unsafe { read_c_str(email) } {
            Ok(v) => v,
            Err((code, msg)) => return prelogin_error_json(code, msg),
        };
        let handle = unsafe { &*core };
        let Some(runtime) = handle.runtime.as_ref() else {
            return prelogin_error_json("KM-INTERNAL", "runtime is not active");
        };
        match runtime.block_on(handle.core.prelogin_params(&server, &email)) {
            Ok(summary) => {
                let (algorithm, iterations, memory_mib, parallelism) =
                    kdf_fields(Some(&summary.kdf));
                json_c_string(&PreloginInfoResponse {
                    ok: true,
                    algorithm,
                    iterations,
                    memory_mib,
                    parallelism,
                    nested: Some(summary.nested),
                    error_code: None,
                    message: None,
                })
            }
            Err(error) => {
                let (code, msg) = redact_error(&error, None);
                prelogin_error_json(&code, msg)
            }
        }
    }))
    .unwrap_or_else(|_| prelogin_error_json("KM-PANIC", "internal panic"))
}

/// Persists and applies the idle auto-lock timeout in minutes (`0` = never auto-lock).
///
/// Requires the vault to be unlocked so `settings.json` can be MAC-signed with the vault's
/// local key. Resets the idle timer on success.
/// Caller must free the returned JSON string via [`km_string_free`].
///
/// # Safety
/// `core` must be a valid [`KmCore`] pointer returned by [`km_core_new`].
#[unsafe(no_mangle)]
pub unsafe extern "C" fn km_core_set_auto_lock_minutes(
    core: *mut KmCore,
    minutes: u32,
) -> *mut c_char {
    catch_unwind(AssertUnwindSafe(|| {
        if core.is_null() {
            return error_action_json("KM-INVALID-INPUT", "core handle is null");
        }
        let handle = unsafe { &*core };
        let mut settings = handle.core.settings();
        settings.lock_timeout_secs = u64::from(minutes).saturating_mul(60);
        match handle.core.set_settings(settings) {
            Ok(()) => {
                handle.core.note_use();
                let status = handle.core.status();
                let logged_in = status.state != VaultState::LoggedOut;
                json_c_string(&ActionResponse {
                    ok: true,
                    item_id: None,
                    state: Some(vault_state_str(status.state)),
                    email: if logged_in { status.email } else { None },
                    server_url: if logged_in { status.server } else { None },
                    item_count: Some(status.items.unwrap_or(0)),
                    auto_lock_minutes: Some(minutes),
                    error_code: None,
                    message: None,
                    two_factor_providers: None,
                    matched_kdf: None,
                })
            }
            Err(error) => error_to_action_json(&error, None),
        }
    }))
    .unwrap_or_else(|_| error_action_json("KM-PANIC", "internal panic"))
}

/// Returns `1` if device unlock (Windows Hello / Touch ID) is enrolled for the current account,
/// or `0` otherwise.
///
/// # Safety
/// `core` must be a valid [`KmCore`] pointer returned by [`km_core_new`].
#[unsafe(no_mangle)]
pub unsafe extern "C" fn km_core_has_device_unlock(core: *mut KmCore) -> i32 {
    catch_unwind(AssertUnwindSafe(|| {
        if core.is_null() {
            return 0;
        }
        let handle = unsafe { &*core };
        i32::from(handle.core.status().device_unlock)
    }))
    .unwrap_or(0)
}

/// Returns the opaque Base64-encoded platform handle stored when device unlock was enabled:
/// `{"ok":true,"handle_b64":"..."}`, or `{"ok":false,"error_code":...,"message":...}` if not
/// enrolled.
///
/// Caller must free the returned JSON string via [`km_string_free`].
///
/// # Safety
/// `core` must be a valid [`KmCore`] pointer returned by [`km_core_new`].
#[unsafe(no_mangle)]
pub unsafe extern "C" fn km_core_device_unlock_handle(core: *mut KmCore) -> *mut c_char {
    catch_unwind(AssertUnwindSafe(|| {
        if core.is_null() {
            return json_c_string(&DeviceHandleResponse {
                ok: false,
                handle_b64: None,
                error_code: Some("KM-INVALID-INPUT".to_owned()),
                message: Some("core handle is null"),
            });
        }
        let handle = unsafe { &*core };
        match handle.core.device_unlock_handle() {
            Some(bytes) => json_c_string(&DeviceHandleResponse {
                ok: true,
                handle_b64: Some(BASE64.encode(&bytes)),
                error_code: None,
                message: None,
            }),
            None => {
                let status = handle.core.status();
                let (code, msg) = if status.state == VaultState::LoggedOut {
                    ("KM-NOT-LOGGED-IN", "not logged in")
                } else {
                    (
                        "KM-DEVICE-UNLOCK-NOT-CONFIGURED",
                        "device unlock is not configured",
                    )
                };
                json_c_string(&DeviceHandleResponse {
                    ok: false,
                    handle_b64: None,
                    error_code: Some(code.to_owned()),
                    message: Some(msg),
                })
            }
        }
    }))
    .unwrap_or_else(|_| {
        json_c_string(&DeviceHandleResponse {
            ok: false,
            handle_b64: None,
            error_code: Some("KM-PANIC".to_owned()),
            message: Some("internal panic"),
        })
    })
}

/// Enrolls device unlock (Windows Hello / Touch ID) for the currently unlocked account.
///
/// Base64-decodes `secret_b64` (must decode to at least 32 bytes) and `handle_b64` into
/// zeroizing buffers, verifies `password`, wraps the user key, and immediately zeroizes all
/// secret buffers.
/// Caller must free the returned JSON string via [`km_string_free`].
///
/// # Safety
/// `core` must be a valid [`KmCore`] pointer; `secret_b64`, `handle_b64`, and `password` must
/// be valid NUL-terminated UTF-8 strings.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn km_core_enable_device_unlock(
    core: *mut KmCore,
    secret_b64: *const c_char,
    handle_b64: *const c_char,
    password: *const c_char,
) -> *mut c_char {
    catch_unwind(AssertUnwindSafe(|| {
        if core.is_null() {
            return error_action_json("KM-INVALID-INPUT", "core handle is null");
        }
        let secret_str = match unsafe { read_c_secret(secret_b64) } {
            Ok(v) => v,
            Err((code, msg)) => return error_action_json(code, msg),
        };
        let handle_str = match unsafe { read_c_secret(handle_b64) } {
            Ok(v) => v,
            Err((code, msg)) => return error_action_json(code, msg),
        };
        let password = match unsafe { read_c_secret(password) } {
            Ok(v) => v,
            Err((code, msg)) => return error_action_json(code, msg),
        };
        let secret_bytes = match decode_b64_secret(&secret_str) {
            Ok(v) => v,
            Err((code, msg)) => return error_action_json(code, msg),
        };
        drop(secret_str);
        let handle_bytes = match decode_b64_secret(&handle_str) {
            Ok(v) => v,
            Err((code, msg)) => return error_action_json(code, msg),
        };
        drop(handle_str);
        if handle_bytes.is_empty() {
            return error_action_json("KM-INVALID-INPUT", "device unlock handle cannot be empty");
        }

        let handle = unsafe { &*core };
        let Some(runtime) = handle.runtime.as_ref() else {
            return error_action_json("KM-INTERNAL", "runtime is not active");
        };
        let outcome = runtime.block_on(handle.core.enable_device_unlock(
            &secret_bytes,
            &handle_bytes,
            &password,
        ));
        drop(secret_bytes);
        drop(handle_bytes);
        drop(password);
        match outcome {
            Ok(()) => status_action_json(handle.core.status()),
            Err(error) => error_to_action_json(&error, None),
        }
    }))
    .unwrap_or_else(|_| error_action_json("KM-PANIC", "internal panic"))
}

/// Unlocks the local vault offline using a Base64-encoded hardware-backed device secret.
///
/// The decoded secret buffer is zeroized immediately after use.
/// Caller must free the returned JSON string via [`km_string_free`].
///
/// # Safety
/// `core` must be a valid [`KmCore`] pointer; `secret_b64` must be a valid NUL-terminated UTF-8
/// string.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn km_core_unlock_with_device(
    core: *mut KmCore,
    secret_b64: *const c_char,
) -> *mut c_char {
    catch_unwind(AssertUnwindSafe(|| {
        if core.is_null() {
            return error_action_json("KM-INVALID-INPUT", "core handle is null");
        }
        let secret_str = match unsafe { read_c_secret(secret_b64) } {
            Ok(v) => v,
            Err((code, msg)) => return error_action_json(code, msg),
        };
        let secret_bytes = match decode_b64_secret(&secret_str) {
            Ok(v) => v,
            Err((code, msg)) => return error_action_json(code, msg),
        };
        drop(secret_str);

        let handle = unsafe { &*core };
        let outcome = handle.core.unlock_with_device(&secret_bytes);
        drop(secret_bytes);
        match outcome {
            Ok(status) => status_action_json(status),
            Err(error) => error_to_action_json(&error, None),
        }
    }))
    .unwrap_or_else(|_| error_action_json("KM-PANIC", "internal panic"))
}

/// Disables device unlock for the current account and deletes stored unlock material.
///
/// Requires the vault to be unlocked (`KM-LOCKED` if locked).
/// Caller must free the returned JSON string via [`km_string_free`].
///
/// # Safety
/// `core` must be a valid [`KmCore`] pointer returned by [`km_core_new`].
#[unsafe(no_mangle)]
pub unsafe extern "C" fn km_core_disable_device_unlock(core: *mut KmCore) -> *mut c_char {
    catch_unwind(AssertUnwindSafe(|| {
        if core.is_null() {
            return error_action_json("KM-INVALID-INPUT", "core handle is null");
        }
        let handle = unsafe { &*core };
        match handle.core.disable_device_unlock() {
            Ok(()) => status_action_json(handle.core.status()),
            Err(error) => error_to_action_json(&error, None),
        }
    }))
    .unwrap_or_else(|_| error_action_json("KM-PANIC", "internal panic"))
}

/// Returns a rich, strictly redacted JSON list of vault items matching `query` (NULL or `""`
/// lists all items), optionally including trashed items when `include_trashed != 0`.
///
/// Each item contains ONLY `id`, `name`, `username`, `uri_hosts`, `folder_id`, `folder_name`,
/// `organization_id`, `organization_name`, `collection_ids`, `can_edit`, `can_view_password`,
/// `favorite`, `has_totp`, `reprompt`, `item_type`, `trashed`, `shared`, `revision_date`, and
/// `creation_date`. Passwords, TOTP secrets, CVVs, card numbers, and note bodies are NEVER
/// included.
/// Caller must free the returned JSON string via [`km_string_free`].
///
/// # Safety
/// `core` must be a valid [`KmCore`] pointer; `query` may be NULL or a valid UTF-8 C string.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn km_core_list_vault_items_json(
    core: *mut KmCore,
    query: *const c_char,
    include_trashed: i32,
) -> *mut c_char {
    catch_unwind(AssertUnwindSafe(|| {
        if core.is_null() {
            return json_c_string(&VaultListResponse {
                ok: false,
                items: Vec::new(),
                error_code: Some("KM-INVALID-INPUT".to_owned()),
                message: Some("core handle is null"),
            });
        }
        let query = match unsafe { read_optional_c_str(query) } {
            Ok(q) => q.unwrap_or_default(),
            Err((code, msg)) => {
                return json_c_string(&VaultListResponse {
                    ok: false,
                    items: Vec::new(),
                    error_code: Some(code.to_owned()),
                    message: Some(msg),
                });
            }
        };
        let handle = unsafe { &*core };
        match handle.core.list_vault_redacted(&query, include_trashed != 0) {
            Ok(items) => json_c_string(&VaultListResponse {
                ok: true,
                items,
                error_code: None,
                message: None,
            }),
            Err(error) => {
                let (code, msg) = redact_error(&error, None);
                json_c_string(&VaultListResponse {
                    ok: false,
                    items: Vec::new(),
                    error_code: Some(code),
                    message: Some(msg),
                })
            }
        }
    }))
    .unwrap_or_else(|_| {
        json_c_string(&VaultListResponse {
            ok: false,
            items: Vec::new(),
            error_code: Some("KM-PANIC".to_owned()),
            message: Some("internal panic"),
        })
    })
}

/// Fetches a single decrypted vault item's full detail on demand (unlocked only).
///
/// Returns `{"ok":true,"item":{...}}` or `{"ok":false,"error_code":...,"message":...}`.
/// All Rust-side secret buffers are zeroized immediately; caller MUST free/zeroize the returned
/// heap string via [`km_string_free`].
///
/// # Safety
/// `core` must be a valid [`KmCore`] pointer; `item_id` must be a valid NUL-terminated UTF-8
/// string.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn km_core_get_item_detail_json(
    core: *mut KmCore,
    item_id: *const c_char,
) -> *mut c_char {
    catch_unwind(AssertUnwindSafe(|| {
        if core.is_null() {
            return json_c_string(&ItemDetailResponse {
                ok: false,
                item: None,
                error_code: Some("KM-INVALID-INPUT".to_owned()),
                message: Some("core handle is null"),
            });
        }
        let id = match unsafe { read_c_str(item_id) } {
            Ok(v) if !v.trim().is_empty() => v,
            Ok(_) => {
                return json_c_string(&ItemDetailResponse {
                    ok: false,
                    item: None,
                    error_code: Some("KM-INVALID-INPUT".to_owned()),
                    message: Some("item_id cannot be empty"),
                });
            }
            Err((code, msg)) => {
                return json_c_string(&ItemDetailResponse {
                    ok: false,
                    item: None,
                    error_code: Some(code.to_owned()),
                    message: Some(msg),
                });
            }
        };
        let handle = unsafe { &*core };
        match handle.core.take_item_detail(&id) {
            Ok(detail) => {
                let raw = detail_response_json(&detail);
                drop(detail);
                raw
            }
            Err(error) => {
                let (code, msg) = redact_error(&error, None);
                json_c_string(&ItemDetailResponse {
                    ok: false,
                    item: None,
                    error_code: Some(code),
                    message: Some(msg),
                })
            }
        }
    }))
    .unwrap_or_else(|_| {
        json_c_string(&ItemDetailResponse {
            ok: false,
            item: None,
            error_code: Some("KM-PANIC".to_owned()),
            message: Some("internal panic"),
        })
    })
}

/// Creates a new vault item (`login`, `secure_note`, or `card`) from a JSON payload.
///
/// The incoming JSON buffer is wrapped in [`Zeroizing`] and wiped immediately after parsing.
/// Returns `{"ok":true,"item_id":"...","state":"unlocked",...}` on success.
/// Caller must free the returned JSON string via [`km_string_free`].
///
/// # Safety
/// `core` must be a valid [`KmCore`] pointer; `item_json` must be a valid NUL-terminated UTF-8
/// JSON string.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn km_core_create_item_json(
    core: *mut KmCore,
    item_json: *const c_char,
) -> *mut c_char {
    catch_unwind(AssertUnwindSafe(|| {
        if core.is_null() {
            return error_action_json("KM-INVALID-INPUT", "core handle is null");
        }
        let raw_json = match unsafe { read_c_secret(item_json) } {
            Ok(v) => v,
            Err((code, msg)) => return error_action_json(code, msg),
        };
        let payload: CreateItemPayload = match serde_json::from_str(&raw_json) {
            Ok(p) => p,
            Err(_) => {
                drop(raw_json);
                return error_action_json("KM-INVALID-INPUT", "invalid item JSON payload");
            }
        };
        drop(raw_json);
        let parsed = match build_new_item(payload) {
            Ok(item) => item,
            Err((code, msg)) => return error_action_json(code, msg),
        };

        let handle = unsafe { &*core };
        let Some(runtime) = handle.runtime.as_ref() else {
            return error_action_json("KM-INTERNAL", "runtime is not active");
        };
        let outcome = if let Some(org_id) = parsed.organization_id.as_deref() {
            runtime.block_on(handle.core.create_item_in_organization_with_folder_id(
                parsed.item,
                parsed.folder_id.as_deref(),
                org_id,
                &parsed.collection_ids,
            ))
        } else {
            runtime.block_on(
                handle
                    .core
                    .create_item_with_folder_id(parsed.item, parsed.folder_id.as_deref()),
            )
        };
        match outcome {
            Ok(summary) => item_action_json(summary.id, handle.core.status()),
            Err(error) => error_to_action_json(&error, None),
        }
    }))
    .unwrap_or_else(|_| error_action_json("KM-PANIC", "internal panic"))
}

/// Applies partial updates to an existing vault item by `item_id`.
///
/// The incoming patch JSON buffer is wrapped in [`Zeroizing`] and wiped immediately after
/// parsing. Omitted keys are untouched; explicit `null` or `""` clears optional fields.
/// Returns `{"ok":true,"item_id":"...","state":"unlocked",...}` on success.
/// Caller must free the returned JSON string via [`km_string_free`].
///
/// # Safety
/// `core` must be a valid [`KmCore`] pointer; `item_id` and `patch_json` must be valid
/// NUL-terminated UTF-8 strings.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn km_core_update_item_json(
    core: *mut KmCore,
    item_id: *const c_char,
    patch_json: *const c_char,
) -> *mut c_char {
    catch_unwind(AssertUnwindSafe(|| {
        if core.is_null() {
            return error_action_json("KM-INVALID-INPUT", "core handle is null");
        }
        let id = match unsafe { read_c_str(item_id) } {
            Ok(v) if !v.trim().is_empty() => v.trim().to_owned(),
            Ok(_) => return error_action_json("KM-INVALID-INPUT", "item_id cannot be empty"),
            Err((code, msg)) => return error_action_json(code, msg),
        };
        let raw_json = match unsafe { read_c_secret(patch_json) } {
            Ok(v) => v,
            Err((code, msg)) => return error_action_json(code, msg),
        };
        let payload: UpdateItemPayload = match serde_json::from_str(&raw_json) {
            Ok(p) => p,
            Err(_) => {
                drop(raw_json);
                return error_action_json("KM-INVALID-INPUT", "invalid patch JSON payload");
            }
        };
        drop(raw_json);
        let (changes, collection_ids) = match build_changes(payload) {
            Ok(c) => c,
            Err((code, msg)) => return error_action_json(code, msg),
        };

        let handle = unsafe { &*core };
        let Some(runtime) = handle.runtime.as_ref() else {
            return error_action_json("KM-INTERNAL", "runtime is not active");
        };
        let mut updated_id = id.clone();
        if !changes.is_empty() {
            let query = ItemQuery {
                text: id.clone(),
                ..Default::default()
            };
            match runtime.block_on(handle.core.edit(&query, changes)) {
                Ok(summary) => updated_id = summary.id,
                Err(error) => return error_to_action_json(&error, None),
            }
        }
        if let Some(cols) = collection_ids {
            let is_org_item = handle
                .core
                .peek_list()
                .ok()
                .and_then(|list| {
                    list.into_iter()
                        .find(|item| item.id.eq_ignore_ascii_case(&updated_id))
                        .map(|item| item.organization.is_some())
                })
                .unwrap_or(false);
            if !cols.is_empty() || is_org_item {
                if let Err(error) =
                    runtime.block_on(handle.core.update_item_collections(&updated_id, &cols))
                {
                    return error_to_action_json(&error, None);
                }
            }
        }
        item_action_json(updated_id, handle.core.status())
    }))
    .unwrap_or_else(|_| error_action_json("KM-PANIC", "internal panic"))
}

/// Sets or clears the favorite flag on an existing active vault item.
///
/// Caller must free the returned JSON string via [`km_string_free`].
///
/// # Safety
/// `core` must be a valid [`KmCore`] pointer; `item_id` must be a valid NUL-terminated UTF-8
/// string.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn km_core_set_favorite(
    core: *mut KmCore,
    item_id: *const c_char,
    favorite: i32,
) -> *mut c_char {
    catch_unwind(AssertUnwindSafe(|| {
        if core.is_null() {
            return error_action_json("KM-INVALID-INPUT", "core handle is null");
        }
        let id = match unsafe { read_c_str(item_id) } {
            Ok(v) if !v.trim().is_empty() => v.trim().to_owned(),
            Ok(_) => return error_action_json("KM-INVALID-INPUT", "item_id cannot be empty"),
            Err((code, msg)) => return error_action_json(code, msg),
        };
        let handle = unsafe { &*core };
        let Some(runtime) = handle.runtime.as_ref() else {
            return error_action_json("KM-INTERNAL", "runtime is not active");
        };
        let query = ItemQuery {
            text: id,
            ..Default::default()
        };
        match runtime.block_on(handle.core.edit(&query, vec![Change::Favorite(favorite != 0)])) {
            Ok(summary) => item_action_json(summary.id, handle.core.status()),
            Err(error) => error_to_action_json(&error, None),
        }
    }))
    .unwrap_or_else(|_| error_action_json("KM-PANIC", "internal panic"))
}

/// Moves an active vault item to the trash (Recycle Bin).
///
/// Caller must free the returned JSON string via [`km_string_free`].
///
/// # Safety
/// `core` must be a valid [`KmCore`] pointer; `item_id` must be a valid NUL-terminated UTF-8
/// string.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn km_core_trash_item(
    core: *mut KmCore,
    item_id: *const c_char,
) -> *mut c_char {
    catch_unwind(AssertUnwindSafe(|| {
        if core.is_null() {
            return error_action_json("KM-INVALID-INPUT", "core handle is null");
        }
        let id = match unsafe { read_c_str(item_id) } {
            Ok(v) if !v.trim().is_empty() => v.trim().to_owned(),
            Ok(_) => return error_action_json("KM-INVALID-INPUT", "item_id cannot be empty"),
            Err((code, msg)) => return error_action_json(code, msg),
        };
        let handle = unsafe { &*core };
        let Some(runtime) = handle.runtime.as_ref() else {
            return error_action_json("KM-INTERNAL", "runtime is not active");
        };
        let query = ItemQuery {
            text: id,
            in_trash: false,
            ..Default::default()
        };
        match runtime.block_on(handle.core.trash(&query)) {
            Ok(summary) => item_action_json(summary.id, handle.core.status()),
            Err(error) => error_to_action_json(&error, None),
        }
    }))
    .unwrap_or_else(|_| error_action_json("KM-PANIC", "internal panic"))
}

/// Restores a trashed vault item from the Recycle Bin.
///
/// Caller must free the returned JSON string via [`km_string_free`].
///
/// # Safety
/// `core` must be a valid [`KmCore`] pointer; `item_id` must be a valid NUL-terminated UTF-8
/// string.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn km_core_restore_item(
    core: *mut KmCore,
    item_id: *const c_char,
) -> *mut c_char {
    catch_unwind(AssertUnwindSafe(|| {
        if core.is_null() {
            return error_action_json("KM-INVALID-INPUT", "core handle is null");
        }
        let id = match unsafe { read_c_str(item_id) } {
            Ok(v) if !v.trim().is_empty() => v.trim().to_owned(),
            Ok(_) => return error_action_json("KM-INVALID-INPUT", "item_id cannot be empty"),
            Err((code, msg)) => return error_action_json(code, msg),
        };
        let handle = unsafe { &*core };
        let Some(runtime) = handle.runtime.as_ref() else {
            return error_action_json("KM-INTERNAL", "runtime is not active");
        };
        let query = ItemQuery {
            text: id,
            in_trash: true,
            ..Default::default()
        };
        match runtime.block_on(handle.core.restore(&query)) {
            Ok(summary) => item_action_json(summary.id, handle.core.status()),
            Err(error) => error_to_action_json(&error, None),
        }
    }))
    .unwrap_or_else(|_| error_action_json("KM-PANIC", "internal panic"))
}

/// Permanently deletes a vault item (whether active or currently in the Recycle Bin).
///
/// Caller must free the returned JSON string via [`km_string_free`].
///
/// # Safety
/// `core` must be a valid [`KmCore`] pointer; `item_id` must be a valid NUL-terminated UTF-8
/// string.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn km_core_delete_item(
    core: *mut KmCore,
    item_id: *const c_char,
) -> *mut c_char {
    catch_unwind(AssertUnwindSafe(|| {
        if core.is_null() {
            return error_action_json("KM-INVALID-INPUT", "core handle is null");
        }
        let id = match unsafe { read_c_str(item_id) } {
            Ok(v) if !v.trim().is_empty() => v.trim().to_owned(),
            Ok(_) => return error_action_json("KM-INVALID-INPUT", "item_id cannot be empty"),
            Err((code, msg)) => return error_action_json(code, msg),
        };
        let handle = unsafe { &*core };
        let Some(runtime) = handle.runtime.as_ref() else {
            return error_action_json("KM-INTERNAL", "runtime is not active");
        };
        let in_trash = handle
            .core
            .peek_list()
            .ok()
            .and_then(|list| {
                list.into_iter()
                    .find(|item| item.id.eq_ignore_ascii_case(&id))
                    .map(|item| item.trashed)
            })
            .unwrap_or(false);
        let query = ItemQuery {
            text: id,
            in_trash,
            ..Default::default()
        };
        match runtime.block_on(handle.core.delete(&query)) {
            Ok(summary) => item_action_json(summary.id, handle.core.status()),
            Err(error) => error_to_action_json(&error, None),
        }
    }))
    .unwrap_or_else(|_| error_action_json("KM-PANIC", "internal panic"))
}

// =============================================================================================
// Folders, Organizations, Shared Collections, Cross-Space Transfer & Collection Permissions
// =============================================================================================

#[derive(Serialize)]
struct DirectoryResponse {
    ok: bool,
    folders: Vec<FolderView>,
    organizations: Vec<OrganizationView>,
    collections: Vec<CollectionView>,
    #[serde(skip_serializing_if = "Option::is_none")]
    error_code: Option<String>,
    #[serde(skip_serializing_if = "Option::is_none")]
    message: Option<&'static str>,
}

#[derive(Serialize)]
struct FolderResponse {
    ok: bool,
    #[serde(skip_serializing_if = "Option::is_none")]
    folder: Option<FolderView>,
    #[serde(skip_serializing_if = "Option::is_none")]
    error_code: Option<String>,
    #[serde(skip_serializing_if = "Option::is_none")]
    message: Option<&'static str>,
}

#[derive(Serialize)]
struct AffectedCountResponse {
    ok: bool,
    affected_count: usize,
    #[serde(skip_serializing_if = "Option::is_none")]
    error_code: Option<String>,
    #[serde(skip_serializing_if = "Option::is_none")]
    message: Option<&'static str>,
}

#[derive(Serialize)]
struct OrgUsersResponse {
    ok: bool,
    users: Vec<OrgUserView>,
    #[serde(skip_serializing_if = "Option::is_none")]
    error_code: Option<String>,
    #[serde(skip_serializing_if = "Option::is_none")]
    message: Option<&'static str>,
}

#[derive(Serialize)]
struct CollectionDetailsResponse {
    ok: bool,
    #[serde(skip_serializing_if = "Option::is_none")]
    collection: Option<CollectionDetailsView>,
    #[serde(skip_serializing_if = "Option::is_none")]
    error_code: Option<String>,
    #[serde(skip_serializing_if = "Option::is_none")]
    message: Option<&'static str>,
}

#[derive(Serialize)]
struct CollectionViewResponse {
    ok: bool,
    #[serde(skip_serializing_if = "Option::is_none")]
    collection: Option<CollectionView>,
    #[serde(skip_serializing_if = "Option::is_none")]
    error_code: Option<String>,
    #[serde(skip_serializing_if = "Option::is_none")]
    message: Option<&'static str>,
}

#[derive(Deserialize)]
struct CreateFolderPayload {
    name: String,
}

#[derive(Deserialize)]
struct RenameFolderPayload {
    folder_id: String,
    name: String,
}

#[derive(Deserialize)]
struct MoveItemsToFolderPayload {
    #[serde(default, deserialize_with = "null_as_default_vec")]
    item_ids: Vec<String>,
    #[serde(default)]
    folder_id: Option<String>,
}

#[derive(Deserialize)]
struct UpdateItemCollectionsPayload {
    item_id: String,
    #[serde(default, deserialize_with = "null_as_default_vec")]
    collection_ids: Vec<String>,
}

#[derive(Deserialize)]
struct ShareItemsPayload {
    #[serde(default, deserialize_with = "null_as_default_vec")]
    item_ids: Vec<String>,
    organization_id: String,
    #[serde(default, deserialize_with = "null_as_default_vec")]
    collection_ids: Vec<String>,
}

#[derive(Deserialize)]
struct CloneItemsToPersonalPayload {
    #[serde(default, deserialize_with = "null_as_default_vec")]
    item_ids: Vec<String>,
    #[serde(default)]
    folder_id: Option<String>,
    #[serde(default)]
    trash_originals: bool,
}

#[derive(Deserialize)]
struct CreateCollectionPayload {
    organization_id: String,
    name: String,
    #[serde(default, deserialize_with = "null_as_default_vec")]
    users: Vec<CollectionAccessUser>,
}

#[derive(Deserialize)]
struct UpdateCollectionPayload {
    organization_id: String,
    collection_id: String,
    name: String,
    #[serde(default, deserialize_with = "null_as_default_vec")]
    users: Vec<CollectionAccessUser>,
}

fn directory_error_json(code: &str, message: &'static str) -> *mut c_char {
    json_c_string(&DirectoryResponse {
        ok: false,
        folders: Vec::new(),
        organizations: Vec::new(),
        collections: Vec::new(),
        error_code: Some(code.to_owned()),
        message: Some(message),
    })
}

fn folder_error_json(code: &str, message: &'static str) -> *mut c_char {
    json_c_string(&FolderResponse {
        ok: false,
        folder: None,
        error_code: Some(code.to_owned()),
        message: Some(message),
    })
}

fn affected_error_json(code: &str, message: &'static str) -> *mut c_char {
    json_c_string(&AffectedCountResponse {
        ok: false,
        affected_count: 0,
        error_code: Some(code.to_owned()),
        message: Some(message),
    })
}

fn org_users_error_json(code: &str, message: &'static str) -> *mut c_char {
    json_c_string(&OrgUsersResponse {
        ok: false,
        users: Vec::new(),
        error_code: Some(code.to_owned()),
        message: Some(message),
    })
}

fn collection_details_error_json(code: &str, message: &'static str) -> *mut c_char {
    json_c_string(&CollectionDetailsResponse {
        ok: false,
        collection: None,
        error_code: Some(code.to_owned()),
        message: Some(message),
    })
}

fn collection_view_error_json(code: &str, message: &'static str) -> *mut c_char {
    json_c_string(&CollectionViewResponse {
        ok: false,
        collection: None,
        error_code: Some(code.to_owned()),
        message: Some(message),
    })
}

/// Returns all personal folders, organizations, and shared collections in the unlocked vault:
/// `{"ok":true,"folders":[...],"organizations":[...],"collections":[...]}`.
///
/// Caller must free the returned JSON string via [`km_string_free`].
///
/// # Safety
/// `handle` must be a valid [`KmCore`] pointer returned by [`km_core_new`].
#[unsafe(no_mangle)]
pub unsafe extern "C" fn km_core_get_directory_json(handle: *mut KmCore) -> *mut c_char {
    catch_unwind(AssertUnwindSafe(|| {
        if handle.is_null() {
            return directory_error_json("KM-INVALID-INPUT", "core handle is null");
        }
        let handle = unsafe { &*handle };
        match handle.core.directory_snapshot() {
            Ok(snapshot) => json_c_string(&DirectoryResponse {
                ok: true,
                folders: snapshot.folders,
                organizations: snapshot.organizations,
                collections: snapshot.collections,
                error_code: None,
                message: None,
            }),
            Err(error) => {
                let (code, msg) = redact_error(&error, None);
                directory_error_json(&code, msg)
            }
        }
    }))
    .unwrap_or_else(|_| directory_error_json("KM-PANIC", "internal panic"))
}

/// Creates a personal folder from `{"name":"..."}` and returns `{"ok":true,"folder":{"id":"...","name":"..."}}`.
///
/// Caller must free the returned JSON string via [`km_string_free`].
///
/// # Safety
/// `handle` must be a valid [`KmCore`] pointer; `payload_json` must be a valid UTF-8 C string.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn km_core_create_folder_json(
    handle: *mut KmCore,
    payload_json: *const c_char,
) -> *mut c_char {
    catch_unwind(AssertUnwindSafe(|| {
        if handle.is_null() {
            return folder_error_json("KM-INVALID-INPUT", "core handle is null");
        }
        let raw = match unsafe { read_c_str(payload_json) } {
            Ok(v) => v,
            Err((code, msg)) => return folder_error_json(code, msg),
        };
        let payload: CreateFolderPayload = match serde_json::from_str(&raw) {
            Ok(p) => p,
            Err(_) => return folder_error_json("KM-INVALID-INPUT", "invalid folder JSON payload"),
        };
        let handle = unsafe { &*handle };
        let Some(runtime) = handle.runtime.as_ref() else {
            return folder_error_json("KM-INTERNAL", "runtime is not active");
        };
        match runtime
            .block_on(handle.core.create_folder_returning_id(&payload.name))
        {
            Ok(folder) => json_c_string(&FolderResponse {
                ok: true,
                folder: Some(folder),
                error_code: None,
                message: None,
            }),
            Err(error) => {
                let (code, msg) = redact_error(&error, None);
                folder_error_json(&code, msg)
            }
        }
    }))
    .unwrap_or_else(|_| folder_error_json("KM-PANIC", "internal panic"))
}

/// Renames a personal folder from `{"folder_id":"...","name":"..."}`.
///
/// Caller must free the returned JSON string via [`km_string_free`].
///
/// # Safety
/// `handle` must be a valid [`KmCore`] pointer; `payload_json` must be a valid UTF-8 C string.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn km_core_rename_folder_json(
    handle: *mut KmCore,
    payload_json: *const c_char,
) -> *mut c_char {
    catch_unwind(AssertUnwindSafe(|| {
        if handle.is_null() {
            return error_action_json("KM-INVALID-INPUT", "core handle is null");
        }
        let raw = match unsafe { read_c_str(payload_json) } {
            Ok(v) => v,
            Err((code, msg)) => return error_action_json(code, msg),
        };
        let payload: RenameFolderPayload = match serde_json::from_str(&raw) {
            Ok(p) => p,
            Err(_) => return error_action_json("KM-INVALID-INPUT", "invalid folder JSON payload"),
        };
        let handle = unsafe { &*handle };
        let Some(runtime) = handle.runtime.as_ref() else {
            return error_action_json("KM-INTERNAL", "runtime is not active");
        };
        match runtime
            .block_on(handle.core.rename_folder_by_id(&payload.folder_id, &payload.name))
        {
            Ok(()) => status_action_json(handle.core.status()),
            Err(error) => error_to_action_json(&error, None),
        }
    }))
    .unwrap_or_else(|_| error_action_json("KM-PANIC", "internal panic"))
}

/// Deletes a personal folder by `folder_id` (items inside become unfiled).
///
/// Caller must free the returned JSON string via [`km_string_free`].
///
/// # Safety
/// `handle` must be a valid [`KmCore`] pointer; `folder_id` must be a valid UTF-8 C string.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn km_core_delete_folder_json(
    handle: *mut KmCore,
    folder_id: *const c_char,
) -> *mut c_char {
    catch_unwind(AssertUnwindSafe(|| {
        if handle.is_null() {
            return error_action_json("KM-INVALID-INPUT", "core handle is null");
        }
        let id = match unsafe { read_c_str(folder_id) } {
            Ok(v) if !v.trim().is_empty() => v,
            Ok(_) => return error_action_json("KM-INVALID-INPUT", "folder_id cannot be empty"),
            Err((code, msg)) => return error_action_json(code, msg),
        };
        let handle = unsafe { &*handle };
        let Some(runtime) = handle.runtime.as_ref() else {
            return error_action_json("KM-INTERNAL", "runtime is not active");
        };
        match runtime.block_on(handle.core.delete_folder_by_id(&id)) {
            Ok(()) => status_action_json(handle.core.status()),
            Err(error) => error_to_action_json(&error, None),
        }
    }))
    .unwrap_or_else(|_| error_action_json("KM-PANIC", "internal panic"))
}

/// Moves one or more items into a personal folder (or unfiled when `folder_id` is null):
/// input `{"item_ids":[...],"folder_id":"..."|null}`, output `{"ok":true,"affected_count":N}`.
///
/// Caller must free the returned JSON string via [`km_string_free`].
///
/// # Safety
/// `handle` must be a valid [`KmCore`] pointer; `payload_json` must be a valid UTF-8 C string.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn km_core_move_items_to_folder_json(
    handle: *mut KmCore,
    payload_json: *const c_char,
) -> *mut c_char {
    catch_unwind(AssertUnwindSafe(|| {
        if handle.is_null() {
            return affected_error_json("KM-INVALID-INPUT", "core handle is null");
        }
        let raw = match unsafe { read_c_str(payload_json) } {
            Ok(v) => v,
            Err((code, msg)) => return affected_error_json(code, msg),
        };
        let payload: MoveItemsToFolderPayload = match serde_json::from_str(&raw) {
            Ok(p) => p,
            Err(_) => {
                return affected_error_json("KM-INVALID-INPUT", "invalid move-folder JSON payload");
            }
        };
        let handle = unsafe { &*handle };
        let Some(runtime) = handle.runtime.as_ref() else {
            return affected_error_json("KM-INTERNAL", "runtime is not active");
        };
        match runtime.block_on(
            handle
                .core
                .move_items_to_folder(&payload.item_ids, payload.folder_id.as_deref()),
        ) {
            Ok(affected_count) => json_c_string(&AffectedCountResponse {
                ok: true,
                affected_count,
                error_code: None,
                message: None,
            }),
            Err(error) => {
                let (code, msg) = redact_error(&error, None);
                affected_error_json(&code, msg)
            }
        }
    }))
    .unwrap_or_else(|_| affected_error_json("KM-PANIC", "internal panic"))
}

/// Updates the collections assigned to an organization-owned item from
/// `{"item_id":"...","collection_ids":[...]}`.
///
/// Caller must free the returned JSON string via [`km_string_free`].
///
/// # Safety
/// `handle` must be a valid [`KmCore`] pointer; `payload_json` must be a valid UTF-8 C string.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn km_core_update_item_collections_json(
    handle: *mut KmCore,
    payload_json: *const c_char,
) -> *mut c_char {
    catch_unwind(AssertUnwindSafe(|| {
        if handle.is_null() {
            return error_action_json("KM-INVALID-INPUT", "core handle is null");
        }
        let raw = match unsafe { read_c_str(payload_json) } {
            Ok(v) => v,
            Err((code, msg)) => return error_action_json(code, msg),
        };
        let payload: UpdateItemCollectionsPayload = match serde_json::from_str(&raw) {
            Ok(p) => p,
            Err(_) => {
                return error_action_json("KM-INVALID-INPUT", "invalid collections JSON payload");
            }
        };
        let handle = unsafe { &*handle };
        let Some(runtime) = handle.runtime.as_ref() else {
            return error_action_json("KM-INTERNAL", "runtime is not active");
        };
        match runtime.block_on(
            handle
                .core
                .update_item_collections(&payload.item_id, &payload.collection_ids),
        ) {
            Ok(()) => item_action_json(payload.item_id.trim().to_owned(), handle.core.status()),
            Err(error) => error_to_action_json(&error, None),
        }
    }))
    .unwrap_or_else(|_| error_action_json("KM-PANIC", "internal panic"))
}

/// Shares one or more personal items into an organization by re-encrypting under the organization
/// key: input `{"item_ids":[...],"organization_id":"...","collection_ids":[...]}`, output
/// `{"ok":true,"affected_count":N}`.
///
/// Caller must free the returned JSON string via [`km_string_free`].
///
/// # Safety
/// `handle` must be a valid [`KmCore`] pointer; `payload_json` must be a valid UTF-8 C string.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn km_core_share_items_json(
    handle: *mut KmCore,
    payload_json: *const c_char,
) -> *mut c_char {
    catch_unwind(AssertUnwindSafe(|| {
        if handle.is_null() {
            return affected_error_json("KM-INVALID-INPUT", "core handle is null");
        }
        let raw = match unsafe { read_c_str(payload_json) } {
            Ok(v) => v,
            Err((code, msg)) => return affected_error_json(code, msg),
        };
        let payload: ShareItemsPayload = match serde_json::from_str(&raw) {
            Ok(p) => p,
            Err(_) => return affected_error_json("KM-INVALID-INPUT", "invalid share JSON payload"),
        };
        let handle = unsafe { &*handle };
        let Some(runtime) = handle.runtime.as_ref() else {
            return affected_error_json("KM-INTERNAL", "runtime is not active");
        };
        match runtime.block_on(handle.core.share_items_to_organization(
            &payload.item_ids,
            &payload.organization_id,
            &payload.collection_ids,
        )) {
            Ok(affected_count) => json_c_string(&AffectedCountResponse {
                ok: true,
                affected_count,
                error_code: None,
                message: None,
            }),
            Err(error) => {
                let (code, msg) = redact_error(&error, None);
                affected_error_json(&code, msg)
            }
        }
    }))
    .unwrap_or_else(|_| affected_error_json("KM-PANIC", "internal panic"))
}

/// Clones one or more items into the user's personal vault (optionally trashing editable
/// originals): input `{"item_ids":[...],"folder_id":"..."|null,"trash_originals":bool}`, output
/// `{"ok":true,"affected_count":N}`.
///
/// Refuses to clone items whose password is hidden (`can_view_password == false`).
/// Caller must free the returned JSON string via [`km_string_free`].
///
/// # Safety
/// `handle` must be a valid [`KmCore`] pointer; `payload_json` must be a valid UTF-8 C string.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn km_core_clone_items_to_personal_json(
    handle: *mut KmCore,
    payload_json: *const c_char,
) -> *mut c_char {
    catch_unwind(AssertUnwindSafe(|| {
        if handle.is_null() {
            return affected_error_json("KM-INVALID-INPUT", "core handle is null");
        }
        let raw = match unsafe { read_c_str(payload_json) } {
            Ok(v) => v,
            Err((code, msg)) => return affected_error_json(code, msg),
        };
        let payload: CloneItemsToPersonalPayload = match serde_json::from_str(&raw) {
            Ok(p) => p,
            Err(_) => return affected_error_json("KM-INVALID-INPUT", "invalid clone JSON payload"),
        };
        let handle = unsafe { &*handle };
        let Some(runtime) = handle.runtime.as_ref() else {
            return affected_error_json("KM-INTERNAL", "runtime is not active");
        };
        match runtime.block_on(handle.core.clone_items_to_personal(
            &payload.item_ids,
            payload.folder_id.as_deref(),
            payload.trash_originals,
        )) {
            Ok(affected_count) => json_c_string(&AffectedCountResponse {
                ok: true,
                affected_count,
                error_code: None,
                message: None,
            }),
            Err(error) => {
                let (code, msg) = redact_error(&error, None);
                affected_error_json(&code, msg)
            }
        }
    }))
    .unwrap_or_else(|_| affected_error_json("KM-PANIC", "internal panic"))
}

/// Lists all members of an organization: `{"ok":true,"users":[...]}`.
///
/// Caller must free the returned JSON string via [`km_string_free`].
///
/// # Safety
/// `handle` must be a valid [`KmCore`] pointer; `organization_id` must be a valid UTF-8 C string.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn km_core_list_org_users_json(
    handle: *mut KmCore,
    organization_id: *const c_char,
) -> *mut c_char {
    catch_unwind(AssertUnwindSafe(|| {
        if handle.is_null() {
            return org_users_error_json("KM-INVALID-INPUT", "core handle is null");
        }
        let org_id = match unsafe { read_c_str(organization_id) } {
            Ok(v) if !v.trim().is_empty() => v,
            Ok(_) => {
                return org_users_error_json("KM-INVALID-INPUT", "organization_id cannot be empty");
            }
            Err((code, msg)) => return org_users_error_json(code, msg),
        };
        let handle = unsafe { &*handle };
        let Some(runtime) = handle.runtime.as_ref() else {
            return org_users_error_json("KM-INTERNAL", "runtime is not active");
        };
        match runtime.block_on(handle.core.list_organization_users(&org_id)) {
            Ok(users) => json_c_string(&OrgUsersResponse {
                ok: true,
                users,
                error_code: None,
                message: None,
            }),
            Err(error) => {
                let (code, msg) = redact_error(&error, None);
                org_users_error_json(&code, msg)
            }
        }
    }))
    .unwrap_or_else(|_| org_users_error_json("KM-PANIC", "internal panic"))
}

/// Fetches details and user access assignments for an organization collection:
/// `{"ok":true,"collection":{"id":"...","organization_id":"...","name":"...","external_id":...,"users":[...]}}`.
///
/// Caller must free the returned JSON string via [`km_string_free`].
///
/// # Safety
/// `handle` must be a valid [`KmCore`] pointer; `organization_id` and `collection_id` must be
/// valid UTF-8 C strings.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn km_core_get_collection_details_json(
    handle: *mut KmCore,
    organization_id: *const c_char,
    collection_id: *const c_char,
) -> *mut c_char {
    catch_unwind(AssertUnwindSafe(|| {
        if handle.is_null() {
            return collection_details_error_json("KM-INVALID-INPUT", "core handle is null");
        }
        let org_id = match unsafe { read_c_str(organization_id) } {
            Ok(v) if !v.trim().is_empty() => v,
            Ok(_) => {
                return collection_details_error_json(
                    "KM-INVALID-INPUT",
                    "organization_id cannot be empty",
                );
            }
            Err((code, msg)) => return collection_details_error_json(code, msg),
        };
        let col_id = match unsafe { read_c_str(collection_id) } {
            Ok(v) if !v.trim().is_empty() => v,
            Ok(_) => {
                return collection_details_error_json(
                    "KM-INVALID-INPUT",
                    "collection_id cannot be empty",
                );
            }
            Err((code, msg)) => return collection_details_error_json(code, msg),
        };
        let handle = unsafe { &*handle };
        let Some(runtime) = handle.runtime.as_ref() else {
            return collection_details_error_json("KM-INTERNAL", "runtime is not active");
        };
        match runtime.block_on(handle.core.get_collection_details(&org_id, &col_id)) {
            Ok(collection) => json_c_string(&CollectionDetailsResponse {
                ok: true,
                collection: Some(collection),
                error_code: None,
                message: None,
            }),
            Err(error) => {
                let (code, msg) = redact_error(&error, None);
                collection_details_error_json(&code, msg)
            }
        }
    }))
    .unwrap_or_else(|_| collection_details_error_json("KM-PANIC", "internal panic"))
}

/// Creates a shared collection in an organization from
/// `{"organization_id":"...","name":"...","users":[...]}` and returns
/// `{"ok":true,"collection":{...}}`.
///
/// Caller must free the returned JSON string via [`km_string_free`].
///
/// # Safety
/// `handle` must be a valid [`KmCore`] pointer; `payload_json` must be a valid UTF-8 C string.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn km_core_create_collection_json(
    handle: *mut KmCore,
    payload_json: *const c_char,
) -> *mut c_char {
    catch_unwind(AssertUnwindSafe(|| {
        if handle.is_null() {
            return collection_view_error_json("KM-INVALID-INPUT", "core handle is null");
        }
        let raw = match unsafe { read_c_str(payload_json) } {
            Ok(v) => v,
            Err((code, msg)) => return collection_view_error_json(code, msg),
        };
        let payload: CreateCollectionPayload = match serde_json::from_str(&raw) {
            Ok(p) => p,
            Err(_) => {
                return collection_view_error_json(
                    "KM-INVALID-INPUT",
                    "invalid collection JSON payload",
                );
            }
        };
        let handle = unsafe { &*handle };
        let Some(runtime) = handle.runtime.as_ref() else {
            return collection_view_error_json("KM-INTERNAL", "runtime is not active");
        };
        match runtime.block_on(handle.core.create_organization_collection(
            &payload.organization_id,
            &payload.name,
            &payload.users,
        )) {
            Ok(collection) => json_c_string(&CollectionViewResponse {
                ok: true,
                collection: Some(collection),
                error_code: None,
                message: None,
            }),
            Err(error) => {
                let (code, msg) = redact_error(&error, None);
                collection_view_error_json(&code, msg)
            }
        }
    }))
    .unwrap_or_else(|_| collection_view_error_json("KM-PANIC", "internal panic"))
}

/// Updates a shared collection's name and user access assignments from
/// `{"organization_id":"...","collection_id":"...","name":"...","users":[...]}`.
///
/// Caller must free the returned JSON string via [`km_string_free`].
///
/// # Safety
/// `handle` must be a valid [`KmCore`] pointer; `payload_json` must be a valid UTF-8 C string.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn km_core_update_collection_json(
    handle: *mut KmCore,
    payload_json: *const c_char,
) -> *mut c_char {
    catch_unwind(AssertUnwindSafe(|| {
        if handle.is_null() {
            return error_action_json("KM-INVALID-INPUT", "core handle is null");
        }
        let raw = match unsafe { read_c_str(payload_json) } {
            Ok(v) => v,
            Err((code, msg)) => return error_action_json(code, msg),
        };
        let payload: UpdateCollectionPayload = match serde_json::from_str(&raw) {
            Ok(p) => p,
            Err(_) => {
                return error_action_json("KM-INVALID-INPUT", "invalid collection JSON payload");
            }
        };
        let handle = unsafe { &*handle };
        let Some(runtime) = handle.runtime.as_ref() else {
            return error_action_json("KM-INTERNAL", "runtime is not active");
        };
        match runtime.block_on(handle.core.update_organization_collection(
            &payload.organization_id,
            &payload.collection_id,
            &payload.name,
            &payload.users,
        )) {
            Ok(()) => status_action_json(handle.core.status()),
            Err(error) => error_to_action_json(&error, None),
        }
    }))
    .unwrap_or_else(|_| error_action_json("KM-PANIC", "internal panic"))
}

/// Permanently deletes a shared collection from an organization.
///
/// Caller must free the returned JSON string via [`km_string_free`].
///
/// # Safety
/// `handle` must be a valid [`KmCore`] pointer; `organization_id` and `collection_id` must be
/// valid UTF-8 C strings.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn km_core_delete_collection_json(
    handle: *mut KmCore,
    organization_id: *const c_char,
    collection_id: *const c_char,
) -> *mut c_char {
    catch_unwind(AssertUnwindSafe(|| {
        if handle.is_null() {
            return error_action_json("KM-INVALID-INPUT", "core handle is null");
        }
        let org_id = match unsafe { read_c_str(organization_id) } {
            Ok(v) if !v.trim().is_empty() => v,
            Ok(_) => {
                return error_action_json("KM-INVALID-INPUT", "organization_id cannot be empty");
            }
            Err((code, msg)) => return error_action_json(code, msg),
        };
        let col_id = match unsafe { read_c_str(collection_id) } {
            Ok(v) if !v.trim().is_empty() => v,
            Ok(_) => return error_action_json("KM-INVALID-INPUT", "collection_id cannot be empty"),
            Err((code, msg)) => return error_action_json(code, msg),
        };
        let handle = unsafe { &*handle };
        let Some(runtime) = handle.runtime.as_ref() else {
            return error_action_json("KM-INTERNAL", "runtime is not active");
        };
        match runtime.block_on(handle.core.delete_organization_collection(&org_id, &col_id)) {
            Ok(()) => status_action_json(handle.core.status()),
            Err(error) => error_to_action_json(&error, None),
        }
    }))
    .unwrap_or_else(|_| error_action_json("KM-PANIC", "internal panic"))
}
