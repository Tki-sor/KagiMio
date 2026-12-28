# KagiMio Core — Copyright, License, and Modification Notice

This directory (`core/`) is part of **KagiMio** and is licensed under the
**GNU General Public License v3.0 or later (`GPL-3.0-or-later`)**.
See the full license text in [`../LICENSE`](../LICENSE).

## Upstream Attribution

The crates `kagimio-crypto`, `kagimio-core`, and `kagimio-testkit` are derived from:

- **NativeWarden** (`https://github.com/hronro/nativewarden`), commit
  `ee1caa21dc209413f63575536a36502d038e190a` (v0.1.4),
  Copyright (C) 2026 the NativeWarden contributors, licensed under GNU GPL-3.0-or-later.
- Local Simplified Chinese compatibility patch `NativeWarden-zh-CN.patch`
  (sourced from `NativeWarden-zh-CN-source.zip`,
  SHA-256 `E2826DF2483ED958ADC54D40ED6836C877CB1174BA0DAE1483B0B51C0C083840`).

No `bitwarden-*` crates, no `nativewarden/icons/` brand assets, and none of
`nw-agent`, `nw-ffi`, `cli`, or `core/reference` are included in KagiMio.

## Prominent Notice of Modifications (GPLv3 §5(a))

**Modified by KagiMio contributors on 2026-12-25:**

1. **Workspace & Package Isolation**:
   - Renamed ported crates to `kagimio-crypto`, `kagimio-core`, and `kagimio-testkit`
     within an independent workspace (`core/Cargo.toml`) under `GPL-3.0-or-later`.
   - Removed `nw-agent`, `nw-ffi`, `cli`, `reference` (`bitwarden-crypto`), and
     the `against_bitwarden` subprocess test.
2. **Protocol Compatibility Refinement**:
   - Retained generic Bitwarden compatibility improvements: `/accounts/prelogin/password`
     with `404`/`405`-only fallback to `/accounts/prelogin`, nested `KdfSettings` and
     explicit `password_salt` persistence with downgrade rejection, nested
     `UserDecryptionOptions.MasterPasswordUnlock.MasterKeyEncryptedUserKey` envelope
     parsing, dedicated `invalid_client_version` / `version_header_missing` handling,
     and redacted rejection codes (prefixed `KM-`).
   - Removed the non-generic US web vault Argon2id manual confirmation override
     (`WEB_ARGON` / `confirmed_argon` / `submit_login_with_confirmation`) from
     default login flows, retaining offline regression tests for legacy prelogin
     parsing and malformed parameter rejection.
3. **Storage, Identity, and Cryptographic Domain Separation**:
   - Changed data directory override environment variable to `KAGIMIO_DATA_DIR` and
     default profile directory / named pipe / browser host / User-Agent / device name /
     multipart boundary identifiers from `nativewarden` to `kagimio` / `KagiMio`
     (keeping protocol-required `CLIENT_ID = "desktop"`).
   - Separated local HKDF/HMAC domain constants in `kagimio-crypto/src/local.rs` to
     `b"kagimio local key"`, `b"kagimio tag\0"`, and `b"kagimio device unlock"`,
     updating deterministic vector tests accordingly.
4. **Secure-by-Default Network & Auto-Type Hardening**:
   - Changed `Settings::default()` in `kagimio-core/src/store.rs` so
     `website_icons = false`, `update_checks = false`, and `autotype = false` by default.
   - Added strictly redacted item listing (`Core::list_redacted`) and single-shot
     zeroizing login secret extraction (`Core::take_login_secret`).
5. **New Minimal Dynamic C ABI (`kagimio-ffi` / `kagimio_core.dll`)**:
   - Added `crates/kagimio-ffi` (`crate-type = ["cdylib", "rlib"]`, lib `kagimio_core`)
     and `include/kagimio_core.h` for Avalonia C# P/Invoke integration.
   - Wrapped every FFI entry point in `std::panic::catch_unwind`, zeroized every
     heap-allocated C string in `km_string_free`, required an explicit isolated
     `data_dir` in `km_core_new`, and ensured zero background `push::follow`,
     `keep_house`, website icon fetching, or update checks.
