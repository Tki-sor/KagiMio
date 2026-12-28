//! Logging in, logging out, and refreshing OAuth access tokens.

use serde::{Deserialize, Serialize};
use zeroize::Zeroizing;

use super::{Core, SETTINGS_KEY, Status, Unlocked, derive};
use crate::{
    api::{Api, Authorized, Call, ServerUrls},
    crypto::KeyRing,
    error::{Error, Result},
    model::TwoFactorAnswer,
    store::{self, Account, unix_now},
};

/// Credentials and options collected from the user to log in.
#[derive(Clone, Serialize, Deserialize)]
pub struct LoginRequest {
    /// Server base URL entered by the user.
    pub server: String,
    /// Account email address.
    pub email: String,
    /// Master password (zeroized on drop).
    pub password: Zeroizing<String>,
    /// Explicit opt-in to allow logging in over plain HTTP to a non-localhost server.
    #[serde(default)]
    pub allow_unencrypted: bool,
    /// Two-step login code submitted on a retry after [`Error::TwoFactorRequired`].
    pub two_factor: Option<TwoFactorAnswer>,
    /// Emailed new-device verification code submitted after [`Error::DeviceVerificationRequired`].
    pub device_verification_code: Option<String>,
    /// Optional caller-supplied KDF parameters overriding the server's prelogin reply.
    /// When `None`, the server's advertised prelogin KDF is used unmodified.
    #[serde(default)]
    pub kdf_override: Option<crate::crypto::KdfParams>,
}

/// Public key derivation parameters returned by a server's prelogin endpoint.
#[derive(Clone, Debug, PartialEq, Eq, Serialize, Deserialize)]
pub struct PreloginSummary {
    /// Key derivation algorithm and parameters advertised by the server.
    pub kdf: crate::crypto::KdfParams,
    /// Whether the server responded via the newer nested `KdfSettings` prelogin route.
    pub nested: bool,
}

/// Official Bitwarden Argon2id defaults tried in order when prelogin returns only an unverified
/// flat legacy PBKDF2 600,000 payload and the initial PBKDF2 login is rejected with
/// [`Error::InvalidCredentials`].
const BITWARDEN_ARGON2ID_DEFAULTS: [crate::crypto::KdfParams; 2] = [
    // Bitwarden 2026 Web Vault default.
    crate::crypto::KdfParams::Argon2id {
        iterations: 6,
        memory_mib: 32,
        parallelism: 4,
    },
    // Bitwarden 2023-2025 official default.
    crate::crypto::KdfParams::Argon2id {
        iterations: 3,
        memory_mib: 64,
        parallelism: 4,
    },
];

/// Aborts an unused speculative key derivation handle on drop.
struct SpeculativeKey(Option<tokio::task::JoinHandle<Result<crate::crypto::MasterKey>>>);

impl SpeculativeKey {
    fn take(&mut self) -> Option<tokio::task::JoinHandle<Result<crate::crypto::MasterKey>>> {
        self.0.take()
    }

    fn abort(&mut self) {
        if let Some(handle) = self.0.take() {
            handle.abort();
        }
    }
}

impl Drop for SpeculativeKey {
    fn drop(&mut self) {
        self.abort();
    }
}

impl Core {
    /// Fetches only public sign-in parameters from the server's prelogin endpoint.
    /// No password, token, session, or sync request is sent.
    pub async fn prelogin_params(&self, server: &str, email: &str) -> Result<PreloginSummary> {
        let urls = ServerUrls::from_base(server)?;
        if urls.is_unencrypted() {
            return Err(Error::InvalidInput(
                "plain HTTP is not allowed to check login parameters; use HTTPS".into(),
            ));
        }
        let email = normalize_email(email)?;
        let _network = self.network.lock().await;
        let params = self.api(urls)?.prelogin(&email).await?;
        Ok(PreloginSummary {
            kdf: params.kdf,
            nested: params.nested,
        })
    }

    /// Fetch only public sign-in parameters. No password, token, session or sync request.
    pub(crate) async fn login_parameters(&self, server: &str, email: &str) -> Result<String> {
        let params = self.prelogin_params(server, email).await?;
        Ok(match params.kdf {
            crate::crypto::KdfParams::Pbkdf2 { iterations } => {
                format!("PBKDF2 SHA-256  ·  {iterations}")
            }
            crate::crypto::KdfParams::Argon2id {
                iterations,
                memory_mib,
                parallelism,
            } => format!("Argon2id  ·  {iterations} / {memory_mib} MiB / {parallelism}"),
        })
    }

    /// Authenticates with the server, downloads the vault, and leaves it unlocked.
    ///
    /// Returns [`Error::TwoFactorRequired`] or [`Error::DeviceVerificationRequired`] when the
    /// server requires a verification code; the client collects the code and retries.
    /// Logging in replaces any previously logged-in account on this machine.
    pub async fn login(&self, request: LoginRequest) -> Result<Status> {
        self.login_with_report(request, &mut None).await
    }

    /// Authenticates with the server and populates `report` with a redacted diagnostic code
    /// (`KM-...`) if the server rejects the credentials. The report is never persisted and never
    /// contains raw OAuth response text, emails, salts, or passwords.
    pub async fn login_with_report(
        &self,
        request: LoginRequest,
        report: &mut Option<String>,
    ) -> Result<Status> {
        self.login_with_diagnostics(request, report, &mut None)
            .await
    }

    /// Authenticates with the server, populating `report` with a redacted diagnostic code
    /// (`KM-...`) on credential rejection and `matched_kdf` with the KDF parameters accepted by
    /// the server when login succeeds or advances to a two-step / new-device challenge.
    pub async fn login_with_diagnostics(
        &self,
        request: LoginRequest,
        report: &mut Option<String>,
        matched_kdf: &mut Option<crate::crypto::KdfParams>,
    ) -> Result<Status> {
        *report = None;
        *matched_kdf = None;
        let _network = self.network.lock().await;
        let urls = ServerUrls::from_base(&request.server)?;
        // Refuse plain HTTP for non-localhost servers unless explicitly confirmed, since
        // password hashes and auth tokens would travel unencrypted across the network.
        if urls.is_unencrypted() && !request.allow_unencrypted {
            return Err(Error::InvalidInput(
                "server URL uses plain HTTP, which would send credentials unencrypted; \
                 use https:// or explicitly allow unencrypted connections"
                    .into(),
            ));
        }
        if let Some(ref user_kdf) = request.kdf_override {
            user_kdf.check()?;
        }
        let email = normalize_email(&request.email)?;
        let api = self.api(urls.clone())?;

        let prelogin = api.prelogin(&email).await?;
        let manual_kdf = request.kdf_override.is_some();
        let is_flat_legacy_pbkdf2_600k = !manual_kdf
            && !prelogin.nested
            && matches!(
                prelogin.kdf,
                crate::crypto::KdfParams::Pbkdf2 {
                    iterations: 600_000,
                }
            );
        let cached_hint = if is_flat_legacy_pbkdf2_600k {
            store::load_kdf_hint(&self.paths, &urls.base, &email)
        } else {
            None
        };
        let mut used_hint = false;
        let mut kdf = if let Some(user_kdf) = request.kdf_override {
            user_kdf
        } else if let Some(ref hint) = cached_hint {
            if hint != &prelogin.kdf {
                used_hint = true;
            }
            hint.clone()
        } else {
            prelogin.kdf.clone()
        };

        // On cold flat legacy PBKDF2 600k logins without a cached hint, speculatively derive
        // the primary Argon2id default (32 MiB / 6 / 4) in parallel with PBKDF2 and the first
        // network roundtrip. Never issue parallel `/connect/token` requests.
        let mut speculative = SpeculativeKey(if is_flat_legacy_pbkdf2_600k && cached_hint.is_none() {
            let spec_password = Zeroizing::new(request.password.as_str().to_owned());
            let spec_salt = prelogin.salt.clone();
            let spec_kdf = BITWARDEN_ARGON2ID_DEFAULTS[0].clone();
            Some(tokio::task::spawn_blocking(move || {
                crate::crypto::MasterKey::derive(&spec_password, &spec_salt, &spec_kdf)
            }))
        } else {
            None
        });

        let mut auto_upgraded_kdf = false;
        let mut master_key = derive(&request.password, prelogin.salt.clone(), kdf.clone()).await?;
        let hash = master_key.server_hash(&request.password);
        let first_attempt = api
            .login(
                &email,
                &hash,
                request.two_factor.as_ref(),
                request.device_verification_code.as_deref(),
                report,
            )
            .await
            .inspect_err(|_| {
                if let Some(code) = report {
                    let method = match kdf {
                        crate::crypto::KdfParams::Pbkdf2 { .. } => 'P',
                        crate::crypto::KdfParams::Argon2id { .. } => 'A',
                    };
                    let shape = if manual_kdf {
                        'M'
                    } else if prelogin.nested {
                        'N'
                    } else {
                        'L'
                    };
                    code.push_str(&format!("-{shape}{}{method}", prelogin.salt_source));
                }
            });

        let token = match first_attempt {
            Ok(token) => {
                speculative.abort();
                token
            }
            Err(err @ (Error::TwoFactorRequired(_) | Error::DeviceVerificationRequired)) => {
                speculative.abort();
                let _ = store::save_kdf_hint(&self.paths, &urls.base, &email, &kdf);
                *matched_kdf = Some(kdf);
                return Err(err);
            }
            Err(Error::InvalidCredentials) if is_flat_legacy_pbkdf2_600k => {
                let mut candidates = Vec::with_capacity(BITWARDEN_ARGON2ID_DEFAULTS.len() + 1);
                if used_hint {
                    candidates.push(prelogin.kdf.clone());
                }
                for default in BITWARDEN_ARGON2ID_DEFAULTS {
                    if default != kdf && !candidates.contains(&default) {
                        candidates.push(default);
                    }
                }
                let mut recovered = None;
                for candidate in candidates {
                    let candidate_key = if candidate == BITWARDEN_ARGON2ID_DEFAULTS[0]
                        && let Some(handle) = speculative.take()
                    {
                        handle.await.map_err(|error| {
                            Error::Crypto(format!("key derivation failed: {error}"))
                        })??
                    } else {
                        derive(&request.password, prelogin.salt.clone(), candidate.clone()).await?
                    };
                    let candidate_hash = candidate_key.server_hash(&request.password);
                    let mut probe_report = None;
                    match api
                        .login(
                            &email,
                            &candidate_hash,
                            request.two_factor.as_ref(),
                            request.device_verification_code.as_deref(),
                            &mut probe_report,
                        )
                        .await
                    {
                        Ok(token) => {
                            *report = None;
                            kdf = candidate;
                            master_key = candidate_key;
                            auto_upgraded_kdf = true;
                            recovered = Some(token);
                            break;
                        }
                        Err(
                            err @ (Error::TwoFactorRequired(_)
                            | Error::DeviceVerificationRequired),
                        ) => {
                            *report = None;
                            let _ =
                                store::save_kdf_hint(&self.paths, &urls.base, &email, &candidate);
                            *matched_kdf = Some(candidate);
                            return Err(err);
                        }
                        Err(Error::InvalidCredentials) => continue,
                        Err(other) => {
                            *report = None;
                            return Err(other);
                        }
                    }
                }
                match recovered {
                    Some(token) => token,
                    None => return Err(Error::InvalidCredentials),
                }
            }
            Err(other) => {
                speculative.abort();
                return Err(other);
            }
        };

        let protected_user_key = token.protected_user_key.ok_or_else(|| {
            Error::Unsupported(
                "this account has no master-password key; accounts using only SSO or a key \
                 connector are not supported yet"
                    .into(),
            )
        })?;
        let keys =
            KeyRing::unlock(&master_key, &protected_user_key).map_err(|error| match error {
                // The server already accepted the password hash, so decryption failure is a
                // key/crypto error rather than a mistyped password.
                Error::WrongPassword => Error::Crypto(
                    "server accepted the password, but the user key failed to decrypt".into(),
                ),
                other => other,
            })?;
        // Keep the verified KDF settings which opened the authenticated key.
        let saved_kdf = if prelogin.nested || manual_kdf || auto_upgraded_kdf || used_hint {
            kdf
        } else {
            token.kdf.filter(|t| t == &kdf).unwrap_or(kdf)
        };
        let _ = store::save_kdf_hint(&self.paths, &urls.base, &email, &saved_kdf);
        *matched_kdf = Some(saved_kdf.clone());
        let account = Account {
            server: urls,
            password_salt: (prelogin.salt != email).then_some(prelogin.salt),
            email,
            kdf: saved_kdf,
            protected_user_key,
            protected_private_key: token.protected_private_key,
            refresh_token: token.refresh_token,
            access_token: token.access_token,
            access_token_expires_at: expiry(token.expires_in),
        };

        store::remove_account(&self.paths)?;
        store::save_account(&self.paths, &account)?;
        let settings_key = keys.local_key(SETTINGS_KEY)?;
        {
            let mut state = self.state();
            state.unlocked = Some(Unlocked::build(keys, None, None));
            state.vault = None;
            state.account = Some(account);
            state.used();
            // Reject any pre-existing settings file left on disk before login.
            self.check_settings(&mut state, &settings_key);
            // Clear any device-unlock material and SSH identities from a previous account.
            state.device_unlock = None;
            state.ssh.logged_out();
        }
        self.announce_change();
        self.sync_with(&api).await?;
        Ok(self.status())
    }

    /// Requests that the server send a two-step login code by email.
    /// Clients call this when the user selects email verification; the server verifies the
    /// master password hash before sending the email.
    pub async fn request_email_code(
        &self,
        server: &str,
        email: &str,
        password: &str,
    ) -> Result<()> {
        self.request_email_code_with_kdf(server, email, password, None)
            .await
    }

    /// Requests that the server send a two-step login code by email, optionally overriding
    /// the KDF parameters returned by the server's prelogin endpoint.
    pub async fn request_email_code_with_kdf(
        &self,
        server: &str,
        email: &str,
        password: &str,
        kdf_override: Option<crate::crypto::KdfParams>,
    ) -> Result<()> {
        if let Some(ref user_kdf) = kdf_override {
            user_kdf.check()?;
        }
        let _network = self.network.lock().await;
        let email = normalize_email(email)?;
        let urls = ServerUrls::from_base(server)?;
        let api = self.api(urls)?;
        let prelogin = api.prelogin(&email).await?;
        let kdf = kdf_override.unwrap_or(prelogin.kdf);
        let master_key = derive(password, prelogin.salt, kdf).await?;
        api.send_email_code(&email, &master_key.server_hash(password))
            .await
    }

    /// Logs out and removes all local account data, cached vault files, and settings.
    pub fn logout(&self) -> Result<()> {
        let mut state = self.state();
        state.unlocked = None;
        state.vault = None;
        state.account = None;
        state.device_unlock = None;
        state.code_offered = None;
        state.code_given = None;
        state.typed.clear();
        state.save_offered = None;
        state.ssh.logged_out();
        // Reset account-specific settings so the next account starts clean.
        state.settings_reset = false;
        drop(state);
        *self
            .settings_kept
            .lock()
            .unwrap_or_else(|poisoned| poisoned.into_inner()) = Default::default();
        *self
            .settings
            .lock()
            .unwrap_or_else(|poisoned| poisoned.into_inner()) = crate::Settings::default();
        self.announce_change();
        store::remove_settings(&self.paths)?;
        store::remove_account(&self.paths)
    }

    /// Returns a valid access token, refreshing it if expired or when `force_refresh` is true.
    pub(super) async fn access_token(&self, api: &Api, force_refresh: bool) -> Result<String> {
        let account = self.account()?;
        if !force_refresh && account.access_token_expires_at > unix_now() {
            return Ok(account.access_token);
        }
        let Some(refresh_token) = account.refresh_token else {
            return Err(self.end_session());
        };
        let token = match api.refresh(&refresh_token).await {
            Ok(token) => token,
            Err(Error::SessionExpired) => return Err(self.end_session()),
            Err(error) => return Err(error),
        };

        let mut state = self.state();
        let account = state.account.as_mut().ok_or(Error::NotLoggedIn)?;
        account.access_token = token.access_token.clone();
        account.access_token_expires_at = expiry(token.expires_in);
        if token.refresh_token.is_some() {
            account.refresh_token = token.refresh_token;
        }
        store::save_account(&self.paths, account)?;
        Ok(token.access_token)
    }

    /// Executes an authenticated API call, refreshing the access token once on HTTP 401.
    /// A second 401 ends the session and logs out.
    pub(super) async fn authorized(&self, api: &Api, call: Call<'_>) -> Result<serde_json::Value> {
        let token = self.access_token(api, false).await?;
        if let Authorized::Data(data) = api.call(&token, &call).await? {
            return Ok(data);
        }
        let token = self.access_token(api, true).await?;
        match api.call(&token, &call).await? {
            Authorized::Data(data) => Ok(data),
            Authorized::Unauthorized => Err(self.end_session()),
        }
    }

    /// Logs out and wipes local data when the server revokes our session (for example, after
    /// the user deauthorizes sessions on a lost device), matching official Bitwarden clients.
    fn end_session(&self) -> Error {
        let _ = self.logout();
        Error::SessionExpired
    }
}

fn normalize_email(email: &str) -> Result<String> {
    let email = email.trim().to_lowercase();
    if email.is_empty() {
        return Err(Error::InvalidInput("email address cannot be empty".into()));
    }
    Ok(email)
}

/// Computes the local token refresh deadline, 60 seconds before server-reported expiration.
fn expiry(expires_in: u64) -> u64 {
    // Saturate arithmetic because `expires_in` comes from untrusted server data.
    unix_now().saturating_add(expires_in.saturating_sub(60))
}

#[cfg(test)]
mod tests {
    use std::time::{Duration, Instant};

    use super::*;
    use crate::paths::Paths;

    #[test]
    fn legacy_and_nested_prelogin_never_silently_override_kdf_parameters() {
        // KagiMio does not apply hardcoded region-specific Argon2id overrides.
        // Verify that nested KdfSettings, legacy PBKDF2 replies, and malformed/conflicting
        // nested payloads behave strictly according to server-supplied parameters.
        use crate::api::PasswordPrelogin;
        use crate::crypto::KdfParams;

        let legacy = PasswordPrelogin::parse(
            r#"{"kdf":0,"kdfIterations":600000}"#,
            "fixture@example.invalid",
        )
        .unwrap();
        assert!(!legacy.nested);
        assert_eq!(legacy.salt_source, 'F');
        assert_eq!(
            legacy.kdf,
            KdfParams::Pbkdf2 {
                iterations: 600_000
            }
        );

        let nested = PasswordPrelogin::parse(
            r#"{"KdfSettings":{"KdfType":1,"Iterations":6,"Memory":32,"Parallelism":4},"Salt":"explicit-salt"}"#,
            "fixture@example.invalid",
        )
        .unwrap();
        assert!(nested.nested);
        assert_eq!(nested.salt_source, 'S');
        assert_eq!(nested.salt, "explicit-salt");
        assert_eq!(
            nested.kdf,
            KdfParams::Argon2id {
                iterations: 6,
                memory_mib: 32,
                parallelism: 4
            }
        );

        // Incomplete nested Argon2id parameters must be rejected rather than falling back to legacy fields.
        assert!(
            PasswordPrelogin::parse(
                r#"{"KdfSettings":{"KdfType":1,"Iterations":6},"Kdf":0,"KdfIterations":600000}"#,
                "fixture@example.invalid",
            )
            .is_err()
        );
    }

    #[tokio::test]
    async fn checking_login_parameters_cannot_send_email_to_plain_http() {
        let directory = tempfile::tempdir().unwrap();
        let core = Core::open(Paths::in_dir(directory.path())).unwrap();
        for (server, email) in [
            ("http://192.0.2.10", "user@example.invalid"),
            ("https://vault.example", " "),
        ] {
            assert!(matches!(
                core.login_parameters(server, email).await,
                Err(Error::InvalidInput(_))
            ));
        }
    }

    #[tokio::test]
    async fn a_login_over_plain_http_takes_saying_that_it_is_meant() {
        let directory = tempfile::tempdir().unwrap();
        let core = Core::open(Paths::in_dir(directory.path())).unwrap();
        let request = |server: &str, allow_unencrypted| LoginRequest {
            server: server.to_owned(),
            email: "someone@example.com".into(),
            password: "a password".to_owned().into(),
            allow_unencrypted,
            two_factor: None,
            device_verification_code: None,
            kdf_override: None,
        };

        // 192.0.2.0/24 is a reserved documentation range; rejection should happen immediately
        // before attempting any network connection.
        let asked = Instant::now();
        match core.login(request("http://192.0.2.10", false)).await {
            Err(Error::InvalidInput(why)) => assert!(why.contains("plain HTTP"), "{why}"),
            other => panic!("expected InvalidInput, got {:?}", other.map(|_| ())),
        }
        assert!(asked.elapsed() < Duration::from_secs(1));

        // Loopback HTTP stays local and is allowed without opt-in (here hitting unused port 9).
        for local in ["http://127.0.0.1:9", "http://localhost:9"] {
            let outcome = core.login(request(local, false)).await;
            assert!(matches!(outcome, Err(Error::Network(_))), "{local}");
        }
        assert!(
            !ServerUrls::from_base("http://[::1]:9")
                .unwrap()
                .is_unencrypted()
        );
    }

    async fn read_http_request(
        stream: &mut tokio::net::TcpStream,
    ) -> Option<(String, String, String)> {
        use tokio::io::AsyncReadExt;
        let mut buf = Vec::with_capacity(1024);
        let mut chunk = [0u8; 1024];
        let header_end = loop {
            let n = stream.read(&mut chunk).await.ok()?;
            if n == 0 {
                return None;
            }
            buf.extend_from_slice(&chunk[..n]);
            if let Some(pos) = buf.windows(4).position(|w| w == b"\r\n\r\n") {
                break pos + 4;
            }
        };
        let headers = String::from_utf8_lossy(&buf[..header_end]);
        let mut lines = headers.lines();
        let request_line = lines.next()?;
        let mut parts = request_line.split_whitespace();
        let method = parts.next()?.to_owned();
        let path = parts.next()?.to_owned();
        let content_length = lines
            .find_map(|line| {
                let (name, value) = line.split_once(':')?;
                name.eq_ignore_ascii_case("content-length")
                    .then(|| value.trim().parse::<usize>().ok())?
            })
            .unwrap_or(0);
        while buf.len() < header_end + content_length {
            let n = stream.read(&mut chunk).await.ok()?;
            if n == 0 {
                break;
            }
            buf.extend_from_slice(&chunk[..n]);
        }
        let body = String::from_utf8_lossy(&buf[header_end..header_end + content_length]).into_owned();
        Some((method, path, body))
    }

    fn percent_decode_form_value(body: &str, target_key: &str) -> Option<String> {
        for pair in body.split('&') {
            let (k, v) = pair.split_once('=')?;
            if k == target_key {
                let bytes = v.as_bytes();
                let mut out = Vec::with_capacity(bytes.len());
                let mut i = 0;
                while i < bytes.len() {
                    if bytes[i] == b'%' && i + 2 < bytes.len() {
                        let hex = std::str::from_utf8(&bytes[i + 1..i + 3]).ok()?;
                        out.push(u8::from_str_radix(hex, 16).ok()?);
                        i += 3;
                    } else if bytes[i] == b'+' {
                        out.push(b' ');
                        i += 1;
                    } else {
                        out.push(bytes[i]);
                        i += 1;
                    }
                }
                return String::from_utf8(out).ok();
            }
        }
        None
    }

    #[tokio::test]
    async fn kdf_hint_cache_speculative_login_and_http_pooling() {
        use std::sync::{Arc, Mutex as StdMutex, atomic::{AtomicUsize, Ordering}};
        use tokio::io::AsyncWriteExt;

        let email = "hint-test@example.invalid";
        let password = "correct horse battery staple";
        let argon32 = BITWARDEN_ARGON2ID_DEFAULTS[0].clone();

        let argon_master =
            kagimio_crypto::MasterKey::derive(
                password,
                email,
                &kagimio_crypto::Kdf::Argon2id {
                    iterations: 6,
                    memory_mib: 32,
                    parallelism: 4,
                },
            )
            .unwrap();
        let expected_hash = argon_master.server_hash(password);
        let user_key = kagimio_crypto::SymmetricKey::generate().unwrap();
        let wrapped_user_key = argon_master.wrap_user_key(&user_key).unwrap();

        let listener = tokio::net::TcpListener::bind("127.0.0.1:0").await.unwrap();
        let addr = listener.local_addr().unwrap();
        let server_url = format!("http://{addr}");

        let connections = Arc::new(AtomicUsize::new(0));
        let token_attempts: Arc<StdMutex<Vec<String>>> = Arc::new(StdMutex::new(Vec::new()));

        let conn_count = connections.clone();
        let attempts_log = token_attempts.clone();
        let server_task = tokio::spawn(async move {
            loop {
                let Ok((mut stream, _)) = listener.accept().await else {
                    break;
                };
                conn_count.fetch_add(1, Ordering::SeqCst);
                let attempts_log = attempts_log.clone();
                let expected_hash = expected_hash.clone();
                let wrapped_user_key = wrapped_user_key.clone();
                tokio::spawn(async move {
                    while let Some((method, path, body)) = read_http_request(&mut stream).await {
                        let (status, payload) = match (method.as_str(), path.as_str()) {
                            ("POST", "/identity/accounts/prelogin/password")
                            | ("POST", "/identity/accounts/prelogin") => (
                                "200 OK",
                                r#"{"kdf":0,"kdfIterations":600000}"#.to_owned(),
                            ),
                            ("POST", "/identity/connect/token") => {
                                let submitted = percent_decode_form_value(&body, "password")
                                    .unwrap_or_default();
                                attempts_log.lock().unwrap().push(submitted.clone());
                                if submitted == expected_hash {
                                    (
                                        "200 OK",
                                        serde_json::json!({
                                            "access_token": "tok-1",
                                            "refresh_token": "ref-1",
                                            "expires_in": 3600,
                                            "Key": wrapped_user_key,
                                        })
                                        .to_string(),
                                    )
                                } else {
                                    (
                                        "400 Bad Request",
                                        r#"{"error":"invalid_grant","error_description":"invalid_username_or_password","ErrorModel":{"Message":"Username or password is incorrect."}}"#.to_owned(),
                                    )
                                }
                            }
                            ("GET", "/api/sync") => (
                                "200 OK",
                                serde_json::json!({
                                    "profile": {
                                        "id": "00000000-0000-0000-0000-000000000001",
                                        "email": "hint-test@example.invalid",
                                        "key": wrapped_user_key,
                                        "organizations": []
                                    },
                                    "folders": [],
                                    "collections": [],
                                    "ciphers": [],
                                    "sends": [],
                                    "domains": null
                                })
                                .to_string(),
                            ),
                            _ => ("404 Not Found", r#"{"message":"not found"}"#.to_owned()),
                        };
                        let response = format!(
                            "HTTP/1.1 {status}\r\nContent-Type: application/json\r\nContent-Length: {}\r\nConnection: keep-alive\r\n\r\n{payload}",
                            payload.len()
                        );
                        if stream.write_all(response.as_bytes()).await.is_err() {
                            break;
                        }
                    }
                });
            }
        });

        let directory = tempfile::tempdir().unwrap();
        let paths = Paths::in_dir(directory.path());
        let core = Core::open(paths.clone()).unwrap();

        // 1. Cold login: flat legacy PBKDF2 600k prelogin + Argon2id 32/6/4 account.
        // Speculative parallel derivation runs Argon2id while PBKDF2 + token request run.
        let status = core
            .login(LoginRequest {
                server: server_url.clone(),
                email: email.to_owned(),
                password: password.to_owned().into(),
                allow_unencrypted: false,
                two_factor: None,
                device_verification_code: None,
                kdf_override: None,
            })
            .await
            .expect("cold login with flat legacy prelogin should auto-recover Argon2id 32/6/4");
        assert_eq!(status.state, crate::VaultState::Unlocked);
        assert_eq!(status.kdf, Some(argon32.clone()));

        // Verify cold login tried PBKDF2 first, then Argon2id 32/6/4.
        assert_eq!(token_attempts.lock().unwrap().len(), 2);

        // Verify HTTP client pooling reused a single TCP connection across prelogin -> login -> sync.
        assert_eq!(
            connections.load(Ordering::SeqCst),
            1,
            "expected HTTP keep-alive pool to reuse 1 TCP connection across prelogin, login, and sync"
        );

        // Verify kdf-hints.json stores NO plaintext email or password (only 64-char SHA-256 hex keys).
        let hints_path = paths.kdf_hints_file();
        let raw_hints = std::fs::read_to_string(&hints_path).unwrap();
        assert!(!raw_hints.contains(email));
        assert!(!raw_hints.contains(password));
        let parsed: serde_json::Map<String, serde_json::Value> =
            serde_json::from_str(&raw_hints).unwrap();
        assert_eq!(parsed.len(), 1);
        let key = parsed.keys().next().unwrap();
        assert_eq!(key.len(), 64);
        assert!(key.bytes().all(|b| b.is_ascii_hexdigit() && !b.is_ascii_uppercase()));
        assert_eq!(key, &store::kdf_hint_key(&server_url, email));

        // 2. Logout must NOT delete kdf-hints.json.
        core.logout().unwrap();
        assert!(hints_path.exists());

        // 3. Re-login after logout: must hit Argon2id 32/6/4 on the VERY FIRST token request.
        token_attempts.lock().unwrap().clear();
        let status = core
            .login(LoginRequest {
                server: server_url.clone(),
                email: email.to_owned(),
                password: password.to_owned().into(),
                allow_unencrypted: false,
                two_factor: None,
                device_verification_code: None,
                kdf_override: None,
            })
            .await
            .expect("re-login should succeed on first attempt using cached KDF hint");
        assert_eq!(status.state, crate::VaultState::Unlocked);
        assert_eq!(status.kdf, Some(argon32));
        assert_eq!(
            token_attempts.lock().unwrap().len(),
            1,
            "re-login must send only 1 token request (zero wasted PBKDF2 attempt)"
        );

        // Subsequent sync on the same Core should still reuse the pooled keep-alive connection.
        core.sync().await.unwrap();
        assert_eq!(
            connections.load(Ordering::SeqCst),
            1,
            "expected HTTP keep-alive pool to stay on 1 TCP connection across re-login and sync"
        );

        server_task.abort();
    }
}
