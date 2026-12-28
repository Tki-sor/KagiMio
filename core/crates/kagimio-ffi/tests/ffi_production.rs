//! Comprehensive integration tests for KagiMio's production C ABI (`kagimio_core`).
//!
//! Uses ONLY isolated temporary directories, synthetic fictional credentials, and an in-process
//! loopback HTTP mock Bitwarden/Vaultwarden server (`127.0.0.1:0`). Never contacts any real
//! server or user profile directory.

use std::{
    collections::HashMap,
    ffi::{CStr, CString, c_char},
    ptr,
    sync::{
        Arc, Mutex,
        atomic::{AtomicUsize, Ordering},
    },
};

use core_lib::{ItemKind, NewItem, Paths, UriInput, testing};
use data_encoding::BASE64;
use kagimio_core::{
    km_core_clone_items_to_personal_json, km_core_create_collection_json,
    km_core_create_folder_json, km_core_create_item_json, km_core_delete_collection_json,
    km_core_delete_folder_json, km_core_delete_item, km_core_device_unlock_handle,
    km_core_disable_device_unlock, km_core_enable_device_unlock, km_core_free,
    km_core_get_collection_details_json, km_core_get_directory_json, km_core_get_item_detail_json,
    km_core_has_device_unlock, km_core_list_org_users_json, km_core_list_vault_items_json,
    km_core_lock, km_core_lock_if_idle, km_core_login_password, km_core_login_password_ex,
    km_core_logout, km_core_move_items_to_folder_json, km_core_new, km_core_prelogin_info_json,
    km_core_rename_folder_json, km_core_request_email_code, km_core_request_email_code_ex,
    km_core_restore_item, km_core_set_auto_lock_minutes, km_core_set_favorite,
    km_core_share_items_json, km_core_state_json, km_core_sync_readonly,
    km_core_take_login_secret, km_core_trash_item, km_core_unlock_master,
    km_core_unlock_with_device, km_core_update_collection_json,
    km_core_update_item_collections_json, km_core_update_item_json, km_string_free,
};
use kagimio_crypto::{Kdf, MasterKey, PrivateKey, SymmetricKey};
use serde_json::{Value, json};
use tokio::{
    io::{AsyncReadExt, AsyncWriteExt},
    net::{TcpListener, TcpStream},
    sync::oneshot,
};

unsafe fn take_json(ptr: *mut c_char) -> Value {
    assert!(!ptr.is_null(), "FFI JSON pointer must not be null");
    let text = unsafe { take_raw_string(ptr) };
    serde_json::from_str(&text).unwrap_or_else(|e| panic!("invalid JSON {text:?}: {e}"))
}

unsafe fn take_raw_string(ptr: *mut c_char) -> String {
    assert!(!ptr.is_null(), "FFI string pointer must not be null");
    let text = unsafe { CStr::from_ptr(ptr) }
        .to_str()
        .expect("FFI string must be valid UTF-8")
        .to_owned();
    unsafe { km_string_free(ptr) };
    text
}

unsafe fn take_opt_string(ptr: *mut c_char) -> Option<String> {
    if ptr.is_null() {
        return None;
    }
    Some(unsafe { take_raw_string(ptr) })
}

#[derive(Clone)]
enum MockPreloginMode {
    LegacyPbkdf2 {
        iterations: u32,
    },
    FlatPasswordPrelogin200Pbkdf2 {
        iterations: u32,
    },
    FlatPasswordPrelogin200WithRicherLegacyArgon2id {
        iterations: u32,
        memory_mib: u32,
        parallelism: u32,
    },
    NestedPbkdf2 {
        iterations: u32,
    },
    NestedArgon2id {
        iterations: u32,
        memory_mib: u32,
        parallelism: u32,
    },
}

struct MockServerState {
    email: String,
    password_hash: String,
    user_id: String,
    protected_user_key: String,
    protected_private_key: String,
    access_token: String,
    prelogin_mode: MockPreloginMode,
    required_two_factor_email_code: Option<String>,
    email_codes_sent: AtomicUsize,
    prelogin_password_requests: AtomicUsize,
    prelogin_legacy_requests: AtomicUsize,
    token_requests: AtomicUsize,
    organizations: Vec<Value>,
    folders: Mutex<Vec<Value>>,
    collections: Mutex<Vec<Value>>,
    collection_users: Mutex<HashMap<String, Vec<Value>>>,
    org_users: Mutex<HashMap<String, Vec<Value>>>,
    ciphers: Mutex<Vec<Value>>,
    next_cipher_seq: AtomicUsize,
    next_folder_seq: AtomicUsize,
    next_collection_seq: AtomicUsize,
}

struct MockServer {
    base_url: String,
    state: Arc<MockServerState>,
    shutdown: Option<oneshot::Sender<()>>,
    thread: Option<std::thread::JoinHandle<()>>,
}

impl Drop for MockServer {
    fn drop(&mut self) {
        if let Some(tx) = self.shutdown.take() {
            let _ = tx.send(());
        }
        if let Some(handle) = self.thread.take() {
            let _ = handle.join();
        }
    }
}

impl MockServer {
    fn start(email: &str, password: &str, two_factor_email_code: Option<&str>) -> Self {
        Self::start_with_kdf(
            email,
            password,
            two_factor_email_code,
            Kdf::Pbkdf2 {
                iterations: 600_000,
            },
            MockPreloginMode::LegacyPbkdf2 {
                iterations: 600_000,
            },
        )
    }

    fn start_with_kdf(
        email: &str,
        password: &str,
        two_factor_email_code: Option<&str>,
        account_kdf: Kdf,
        prelogin_mode: MockPreloginMode,
    ) -> Self {
        let master_key = MasterKey::derive(password, email, &account_kdf).unwrap();
        let password_hash = master_key.server_hash(password);
        let user_key = SymmetricKey::generate().unwrap();
        let protected_user_key = master_key.wrap_user_key(&user_key).unwrap();
        let private_key = PrivateKey::generate().unwrap();
        let public_key = private_key.public_key();
        let protected_private_key = user_key.wrap_private_key(&private_key).unwrap();

        // Create one synthetic shared organization + shared login cipher so `shared: true` is tested.
        let org_id = "11111111-1111-4111-8111-111111111111";
        let org_key = SymmetricKey::generate().unwrap();
        let wrapped_org_key = public_key.wrap_key(&org_key).unwrap();
        let shared_cipher = json!({
            "id": "22222222-2222-4222-8222-222222222222",
            "organizationId": org_id,
            "folderId": null,
            "type": 1,
            "name": org_key.encrypt(b"Family Shared WiFi").unwrap(),
            "notes": org_key.encrypt(b"SHARED-SECRET-NOTE-NEVER-LEAK").unwrap(),
            "favorite": false,
            "reprompt": 0,
            "collectionIds": [],
            "deletedDate": null,
            "creationDate": "2026-01-01T00:00:00.000Z",
            "revisionDate": "2026-01-02T00:00:00.000Z",
            "login": {
                "username": org_key.encrypt(b"family-router").unwrap(),
                "password": org_key.encrypt(b"Shared-WiFi-Secret-4422!").unwrap(),
                "totp": null,
                "uris": []
            },
            "fields": []
        });

        let state = Arc::new(MockServerState {
            email: email.to_owned(),
            password_hash,
            user_id: "33333333-3333-4333-8333-333333333333".to_owned(),
            protected_user_key,
            protected_private_key,
            access_token: "mock-access-token-kagimio".to_owned(),
            prelogin_mode,
            required_two_factor_email_code: two_factor_email_code.map(str::to_owned),
            email_codes_sent: AtomicUsize::new(0),
            prelogin_password_requests: AtomicUsize::new(0),
            prelogin_legacy_requests: AtomicUsize::new(0),
            token_requests: AtomicUsize::new(0),
            organizations: vec![json!({
                "id": org_id,
                "name": "Fictional Family",
                "key": wrapped_org_key
            })],
            folders: Mutex::new(Vec::new()),
            collections: Mutex::new(Vec::new()),
            collection_users: Mutex::new(HashMap::new()),
            org_users: Mutex::new(HashMap::from([(
                org_id.to_owned(),
                vec![
                    json!({
                        "id": "org-user-owner",
                        "userId": "33333333-3333-4333-8333-333333333333",
                        "name": "Owner Alice",
                        "email": email,
                        "type": 0,
                        "status": 2
                    }),
                    json!({
                        "id": "org-user-bob",
                        "userId": "44444444-4444-4444-8444-444444444444",
                        "name": "Member Bob",
                        "email": "bob@example.invalid",
                        "type": 2,
                        "status": 2
                    }),
                ],
            )])),
            ciphers: Mutex::new(vec![shared_cipher]),
            next_cipher_seq: AtomicUsize::new(1),
            next_folder_seq: AtomicUsize::new(1),
            next_collection_seq: AtomicUsize::new(1),
        });

        let (addr_tx, addr_rx) = oneshot::channel();
        let (shutdown_tx, mut shutdown_rx) = oneshot::channel();
        let server_state = Arc::clone(&state);

        let thread = std::thread::spawn(move || {
            let rt = tokio::runtime::Builder::new_current_thread()
                .enable_all()
                .build()
                .unwrap();
            rt.block_on(async move {
                let listener = TcpListener::bind("127.0.0.1:0").await.unwrap();
                let addr = listener.local_addr().unwrap();
                let _ = addr_tx.send(addr);
                loop {
                    tokio::select! {
                        _ = &mut shutdown_rx => break,
                        accepted = listener.accept() => {
                            let Ok((stream, _)) = accepted else { break };
                            let st = Arc::clone(&server_state);
                            tokio::spawn(async move {
                                handle_connection(stream, st).await;
                            });
                        }
                    }
                }
            });
        });

        let addr = addr_rx.blocking_recv().unwrap();
        Self {
            base_url: format!("http://{addr}"),
            state,
            shutdown: Some(shutdown_tx),
            thread: Some(thread),
        }
    }
}

async fn handle_connection(mut stream: TcpStream, state: Arc<MockServerState>) {
    let mut buf = Vec::new();
    let mut chunk = [0u8; 4096];
    let header_end = loop {
        let Ok(n) = stream.read(&mut chunk).await else {
            return;
        };
        if n == 0 {
            return;
        }
        buf.extend_from_slice(&chunk[..n]);
        if let Some(pos) = buf.windows(4).position(|w| w == b"\r\n\r\n") {
            break pos + 4;
        }
    };
    let head = String::from_utf8_lossy(&buf[..header_end]).into_owned();
    let mut lines = head.lines();
    let request_line = lines.next().unwrap_or_default();
    let mut parts = request_line.split_whitespace();
    let method = parts.next().unwrap_or_default();
    let path = parts.next().unwrap_or_default();

    let mut content_length = 0usize;
    let mut auth_header: Option<String> = None;
    for line in lines {
        if let Some((k, v)) = line.split_once(':') {
            if k.eq_ignore_ascii_case("content-length") {
                content_length = v.trim().parse().unwrap_or(0);
            } else if k.eq_ignore_ascii_case("authorization") {
                auth_header = Some(v.trim().to_owned());
            }
        }
    }
    while buf.len() < header_end + content_length {
        let Ok(n) = stream.read(&mut chunk).await else {
            return;
        };
        if n == 0 {
            break;
        }
        buf.extend_from_slice(&chunk[..n]);
    }
    let body = &buf[header_end..(header_end + content_length).min(buf.len())];

    let (status, resp_body) = route_request(method, path, auth_header.as_deref(), body, &state);
    let reason = match status {
        200 => "OK",
        400 => "Bad Request",
        401 => "Unauthorized",
        404 => "Not Found",
        _ => "Error",
    };
    let response = format!(
        "HTTP/1.1 {status} {reason}\r\nContent-Type: application/json\r\nContent-Length: {}\r\nConnection: close\r\n\r\n{}",
        resp_body.len(),
        resp_body
    );
    let _ = stream.write_all(response.as_bytes()).await;
}

fn parse_form(body: &[u8]) -> HashMap<String, String> {
    let text = String::from_utf8_lossy(body);
    let mut map = HashMap::new();
    for pair in text.split('&') {
        if let Some((k, v)) = pair.split_once('=') {
            map.insert(percent_decode(k), percent_decode(v));
        }
    }
    map
}

fn percent_decode(input: &str) -> String {
    let bytes = input.as_bytes();
    let mut out = Vec::with_capacity(bytes.len());
    let mut i = 0;
    while i < bytes.len() {
        match bytes[i] {
            b'+' => {
                out.push(b' ');
                i += 1;
            }
            b'%' if i + 2 < bytes.len() => {
                if let Ok(hex) = std::str::from_utf8(&bytes[i + 1..i + 3])
                    && let Ok(val) = u8::from_str_radix(hex, 16)
                {
                    out.push(val);
                    i += 3;
                    continue;
                }
                out.push(b'%');
                i += 1;
            }
            b => {
                out.push(b);
                i += 1;
            }
        }
    }
    String::from_utf8_lossy(&out).into_owned()
}

fn check_auth(auth: Option<&str>, state: &MockServerState) -> bool {
    auth == Some(format!("Bearer {}", state.access_token).as_str())
}

fn route_request(
    method: &str,
    path: &str,
    auth: Option<&str>,
    body: &[u8],
    state: &MockServerState,
) -> (u16, String) {
    if method == "POST" && path == "/identity/accounts/prelogin/password" {
        state
            .prelogin_password_requests
            .fetch_add(1, Ordering::SeqCst);
        return match state.prelogin_mode {
            MockPreloginMode::LegacyPbkdf2 { .. } => {
                (404, r#"{"message":"not found"}"#.to_owned())
            }
            MockPreloginMode::FlatPasswordPrelogin200Pbkdf2 { iterations } => (
                200,
                json!({
                    "kdf": 0,
                    "kdfIterations": iterations,
                    "kdfMemory": null,
                    "kdfParallelism": null
                })
                .to_string(),
            ),
            MockPreloginMode::FlatPasswordPrelogin200WithRicherLegacyArgon2id { .. } => (
                200,
                json!({
                    "kdf": 0,
                    "kdfIterations": 600_000,
                    "kdfMemory": null,
                    "kdfParallelism": null
                })
                .to_string(),
            ),
            MockPreloginMode::NestedPbkdf2 { iterations } => (
                200,
                json!({
                    "KdfSettings": {
                        "KdfType": 0,
                        "Iterations": iterations
                    }
                })
                .to_string(),
            ),
            MockPreloginMode::NestedArgon2id {
                iterations,
                memory_mib,
                parallelism,
            } => (
                200,
                json!({
                    "KdfSettings": {
                        "KdfType": 1,
                        "Iterations": iterations,
                        "Memory": memory_mib,
                        "Parallelism": parallelism
                    }
                })
                .to_string(),
            ),
        };
    }
    if method == "POST" && path == "/identity/accounts/prelogin" {
        state
            .prelogin_legacy_requests
            .fetch_add(1, Ordering::SeqCst);
        return match state.prelogin_mode {
            MockPreloginMode::LegacyPbkdf2 { iterations }
            | MockPreloginMode::FlatPasswordPrelogin200Pbkdf2 { iterations }
            | MockPreloginMode::NestedPbkdf2 { iterations } => (
                200,
                json!({ "kdf": 0, "kdfIterations": iterations }).to_string(),
            ),
            MockPreloginMode::FlatPasswordPrelogin200WithRicherLegacyArgon2id {
                iterations,
                memory_mib,
                parallelism,
            }
            | MockPreloginMode::NestedArgon2id {
                iterations,
                memory_mib,
                parallelism,
            } => (
                200,
                json!({
                    "kdf": 1,
                    "kdfIterations": iterations,
                    "kdfMemory": memory_mib,
                    "kdfParallelism": parallelism
                })
                .to_string(),
            ),
        };
    }
    if method == "POST" && path == "/api/two-factor/send-email-login" {
        let req: Value = serde_json::from_slice(body).unwrap_or(Value::Null);
        let ok = req["email"].as_str() == Some(state.email.as_str())
            && req["masterPasswordHash"].as_str() == Some(state.password_hash.as_str());
        if !ok {
            return (
                400,
                json!({ "message": "invalid credentials" }).to_string(),
            );
        }
        state.email_codes_sent.fetch_add(1, Ordering::SeqCst);
        return (200, "{}".to_owned());
    }
    if method == "POST" && path == "/identity/connect/token" {
        state.token_requests.fetch_add(1, Ordering::SeqCst);
        let form = parse_form(body);
        if form.get("username").map(String::as_str) != Some(state.email.as_str())
            || form.get("password").map(String::as_str) != Some(state.password_hash.as_str())
        {
            return (
                400,
                json!({
                    "error": "invalid_grant",
                    "error_description": "invalid_username_or_password",
                    "ErrorModel": {
                        "Message": "Username or password is incorrect. Try again."
                    }
                })
                .to_string(),
            );
        }
        if let Some(expected_code) = state.required_two_factor_email_code.as_deref() {
            match (
                form.get("twoFactorProvider").map(String::as_str),
                form.get("twoFactorToken").map(String::as_str),
            ) {
                (None, None) => {
                    return (
                        400,
                        json!({
                            "error": "invalid_grant",
                            "error_description": "Two factor required.",
                            "TwoFactorProviders2": { "0": null, "1": null }
                        })
                        .to_string(),
                    );
                }
                (Some("1"), Some(code)) if code == expected_code => {}
                _ => {
                    return (
                        400,
                        json!({
                            "error": "invalid_grant",
                            "error_description": "Two factor token is invalid."
                        })
                        .to_string(),
                    );
                }
            }
        }
        return (
            200,
            json!({
                "access_token": state.access_token,
                "refresh_token": "mock-refresh-token",
                "expires_in": 3600,
                "token_type": "Bearer",
                "Key": state.protected_user_key,
                "PrivateKey": state.protected_private_key,
                "Kdf": 0,
                "KdfIterations": 600_000
            })
            .to_string(),
        );
    }

    if !check_auth(auth, state) {
        return (401, r#"{"message":"unauthorized"}"#.to_owned());
    }

    if method == "GET" && path == "/api/config" {
        return (200, json!({ "version": "2026.2.0" }).to_string());
    }
    if method == "GET" && path == "/api/sync" {
        let ciphers = state.ciphers.lock().unwrap().clone();
        let folders = state.folders.lock().unwrap().clone();
        let collections = state.collections.lock().unwrap().clone();
        return (
            200,
            json!({
                "profile": {
                    "id": state.user_id,
                    "key": state.protected_user_key,
                    "privateKey": state.protected_private_key,
                    "organizations": state.organizations
                },
                "folders": folders,
                "ciphers": ciphers,
                "collections": collections,
                "sends": []
            })
            .to_string(),
        );
    }
    if method == "POST" && path == "/api/folders" {
        let mut folder: Value = serde_json::from_slice(body).unwrap();
        let seq = state.next_folder_seq.fetch_add(1, Ordering::SeqCst);
        let id = format!("f0000000-0000-4000-8000-{seq:012}");
        folder["id"] = json!(id);
        state.folders.lock().unwrap().push(folder.clone());
        return (200, folder.to_string());
    }
    if let Some(fid) = path.strip_prefix("/api/folders/") {
        if method == "PUT" {
            let req: Value = serde_json::from_slice(body).unwrap();
            let mut folders = state.folders.lock().unwrap();
            if let Some(slot) = folders.iter_mut().find(|f| f["id"].as_str() == Some(fid)) {
                slot["name"] = req["name"].clone();
                return (200, slot.to_string());
            }
            return (404, r#"{"message":"not found"}"#.to_owned());
        }
        if method == "DELETE" {
            let mut folders = state.folders.lock().unwrap();
            let before = folders.len();
            folders.retain(|f| f["id"].as_str() != Some(fid));
            if folders.len() < before {
                drop(folders);
                let mut ciphers = state.ciphers.lock().unwrap();
                for c in ciphers.iter_mut() {
                    if c["folderId"].as_str() == Some(fid) {
                        c["folderId"] = Value::Null;
                    }
                }
                return (200, "{}".to_owned());
            }
            return (404, r#"{"message":"not found"}"#.to_owned());
        }
    }
    if method == "POST" && path == "/api/ciphers/create" {
        let req: Value = serde_json::from_slice(body).unwrap();
        let mut cipher = req["cipher"].clone();
        let seq = state.next_cipher_seq.fetch_add(1, Ordering::SeqCst);
        let id = format!("90000000-0000-4000-8000-{seq:012}");
        cipher["id"] = json!(id);
        cipher["collectionIds"] = req["collectionIds"].clone();
        cipher["creationDate"] = json!("2026-05-01T10:00:00.000Z");
        cipher["revisionDate"] = json!("2026-05-01T10:00:00.000Z");
        cipher["deletedDate"] = Value::Null;
        cipher["edit"] = json!(true);
        state.ciphers.lock().unwrap().push(cipher.clone());
        return (200, cipher.to_string());
    }
    if method == "PUT" && path == "/api/ciphers/move" {
        let req: Value = serde_json::from_slice(body).unwrap();
        let ids: Vec<String> = req["ids"]
            .as_array()
            .cloned()
            .unwrap_or_default()
            .into_iter()
            .filter_map(|v| v.as_str().map(str::to_owned))
            .collect();
        let folder_id = req["folderId"].clone();
        let mut ciphers = state.ciphers.lock().unwrap();
        for c in ciphers.iter_mut() {
            if let Some(cid) = c["id"].as_str()
                && ids.iter().any(|id| id == cid)
            {
                c["folderId"] = folder_id.clone();
            }
        }
        return (200, "{}".to_owned());
    }
    if method == "POST" && path == "/api/ciphers" {
        let mut cipher: Value = serde_json::from_slice(body).unwrap();
        let seq = state.next_cipher_seq.fetch_add(1, Ordering::SeqCst);
        let id = format!("90000000-0000-4000-8000-{seq:012}");
        cipher["id"] = json!(id);
        cipher["creationDate"] = json!("2026-05-01T10:00:00.000Z");
        cipher["revisionDate"] = json!("2026-05-01T10:00:00.000Z");
        cipher["deletedDate"] = Value::Null;
        cipher["edit"] = json!(true);
        state.ciphers.lock().unwrap().push(cipher.clone());
        return (200, cipher.to_string());
    }

    if let Some(rest) = path.strip_prefix("/api/organizations/") {
        let parts: Vec<&str> = rest.split('/').collect();
        if parts.len() == 2 && parts[1] == "users" && method == "GET" {
            let org_id = parts[0];
            let users = state
                .org_users
                .lock()
                .unwrap()
                .get(org_id)
                .cloned()
                .unwrap_or_default();
            return (200, json!({ "data": users }).to_string());
        }
        if parts.len() == 2 && parts[1] == "collections" && method == "POST" {
            let org_id = parts[0];
            let req: Value = serde_json::from_slice(body).unwrap();
            let seq = state.next_collection_seq.fetch_add(1, Ordering::SeqCst);
            let col_id = format!("c0000000-0000-4000-8000-{seq:012}");
            let col = json!({
                "id": col_id,
                "organizationId": org_id,
                "name": req["name"],
                "externalId": req["externalId"],
                "readOnly": false,
                "hidePasswords": false,
                "manage": true
            });
            state.collections.lock().unwrap().push(col.clone());
            let users = req["users"].as_array().cloned().unwrap_or_default();
            state
                .collection_users
                .lock()
                .unwrap()
                .insert(col_id, users);
            return (200, col.to_string());
        }
        if parts.len() == 4 && parts[1] == "collections" && parts[3] == "details" && method == "GET"
        {
            let col_id = parts[2];
            let cols = state.collections.lock().unwrap();
            if let Some(col) = cols.iter().find(|c| c["id"].as_str() == Some(col_id)) {
                let users = state
                    .collection_users
                    .lock()
                    .unwrap()
                    .get(col_id)
                    .cloned()
                    .unwrap_or_default();
                let mut detail = col.clone();
                detail["users"] = json!(users);
                detail["groups"] = json!([]);
                return (200, detail.to_string());
            }
            return (404, r#"{"message":"not found"}"#.to_owned());
        }
        if parts.len() == 3 && parts[1] == "collections" {
            let col_id = parts[2];
            if method == "PUT" {
                let req: Value = serde_json::from_slice(body).unwrap();
                let mut cols = state.collections.lock().unwrap();
                if let Some(slot) = cols.iter_mut().find(|c| c["id"].as_str() == Some(col_id)) {
                    slot["name"] = req["name"].clone();
                    slot["externalId"] = req["externalId"].clone();
                    let users = req["users"].as_array().cloned().unwrap_or_default();
                    state
                        .collection_users
                        .lock()
                        .unwrap()
                        .insert(col_id.to_owned(), users);
                    return (200, slot.to_string());
                }
                return (404, r#"{"message":"not found"}"#.to_owned());
            }
            if method == "DELETE" {
                let mut cols = state.collections.lock().unwrap();
                let before = cols.len();
                cols.retain(|c| c["id"].as_str() != Some(col_id));
                state.collection_users.lock().unwrap().remove(col_id);
                if cols.len() < before {
                    return (200, "{}".to_owned());
                }
                return (404, r#"{"message":"not found"}"#.to_owned());
            }
        }
    }

    if let Some(rest) = path.strip_prefix("/api/ciphers/") {
        if let Some(id) = rest.strip_suffix("/share")
            && method == "PUT"
        {
            let req: Value = serde_json::from_slice(body).unwrap();
            let mut cipher = req["cipher"].clone();
            let mut ciphers = state.ciphers.lock().unwrap();
            if let Some(slot) = ciphers.iter_mut().find(|c| c["id"].as_str() == Some(id)) {
                cipher["id"] = json!(id);
                cipher["collectionIds"] = req["collectionIds"].clone();
                cipher["creationDate"] = slot["creationDate"].clone();
                cipher["revisionDate"] = json!("2026-05-04T09:00:00.000Z");
                cipher["deletedDate"] = slot["deletedDate"].clone();
                cipher["edit"] = json!(true);
                *slot = cipher.clone();
                return (200, cipher.to_string());
            }
            return (404, r#"{"message":"not found"}"#.to_owned());
        }
        if let Some(id) = rest.strip_suffix("/collections")
            && method == "PUT"
        {
            let req: Value = serde_json::from_slice(body).unwrap();
            let mut ciphers = state.ciphers.lock().unwrap();
            if let Some(slot) = ciphers.iter_mut().find(|c| c["id"].as_str() == Some(id)) {
                slot["collectionIds"] = req["collectionIds"].clone();
                slot["revisionDate"] = json!("2026-05-04T10:00:00.000Z");
                return (200, slot.to_string());
            }
            return (404, r#"{"message":"not found"}"#.to_owned());
        }
        if let Some(id) = rest.strip_suffix("/delete")
            && method == "PUT"
        {
            let mut ciphers = state.ciphers.lock().unwrap();
            if let Some(item) = ciphers.iter_mut().find(|c| c["id"].as_str() == Some(id)) {
                item["deletedDate"] = json!("2026-05-02T12:00:00.000Z");
                item["revisionDate"] = json!("2026-05-02T12:00:00.000Z");
                return (200, "{}".to_owned());
            }
            return (404, r#"{"message":"not found"}"#.to_owned());
        }
        if let Some(id) = rest.strip_suffix("/restore")
            && method == "PUT"
        {
            let mut ciphers = state.ciphers.lock().unwrap();
            if let Some(item) = ciphers.iter_mut().find(|c| c["id"].as_str() == Some(id)) {
                item["deletedDate"] = Value::Null;
                item["revisionDate"] = json!("2026-05-02T12:30:00.000Z");
                return (200, "{}".to_owned());
            }
            return (404, r#"{"message":"not found"}"#.to_owned());
        }
        let id = rest;
        if method == "GET" {
            let ciphers = state.ciphers.lock().unwrap();
            if let Some(item) = ciphers.iter().find(|c| c["id"].as_str() == Some(id)) {
                return (200, item.to_string());
            }
            return (404, r#"{"message":"not found"}"#.to_owned());
        }
        if method == "PUT" {
            let mut updated: Value = serde_json::from_slice(body).unwrap();
            let mut ciphers = state.ciphers.lock().unwrap();
            if let Some(slot) = ciphers.iter_mut().find(|c| c["id"].as_str() == Some(id)) {
                updated["id"] = json!(id);
                updated["creationDate"] = slot["creationDate"].clone();
                updated["revisionDate"] = json!("2026-05-03T08:00:00.000Z");
                updated["deletedDate"] = slot["deletedDate"].clone();
                updated["edit"] = json!(true);
                *slot = updated.clone();
                return (200, updated.to_string());
            }
            return (404, r#"{"message":"not found"}"#.to_owned());
        }
        if method == "DELETE" {
            let mut ciphers = state.ciphers.lock().unwrap();
            let before = ciphers.len();
            ciphers.retain(|c| c["id"].as_str() != Some(id));
            if ciphers.len() < before {
                return (200, "{}".to_owned());
            }
            return (404, r#"{"message":"not found"}"#.to_owned());
        }
    }

    (404, r#"{"message":"unknown route"}"#.to_owned())
}

#[test]
fn ffi_login_2fa_email_code_sync_listing_detail_and_full_crud() {
    let email = "fictional.tester@example.invalid";
    let password = "KagiMio-Mock-Master-Password-991!";
    let server = MockServer::start(email, password, Some("654321"));

    let temp = tempfile::tempdir().unwrap();
    let data_dir = temp.path().join("kagimio-mock-server-profile");
    let c_dir = CString::new(data_dir.to_str().unwrap()).unwrap();
    let mut err: *mut c_char = ptr::null_mut();
    let core = unsafe { km_core_new(c_dir.as_ptr(), &mut err) };
    assert!(!core.is_null(), "km_core_new failed: {:?}", unsafe {
        take_opt_string(err)
    });

    let c_url = CString::new(server.base_url.as_str()).unwrap();
    let c_email = CString::new(email).unwrap();
    let c_pw = CString::new(password).unwrap();

    // 1. Login without 2FA returns KM-TWO-FACTOR-REQUIRED with provider list.
    let res = unsafe {
        take_json(km_core_login_password(
            core,
            c_url.as_ptr(),
            c_email.as_ptr(),
            c_pw.as_ptr(),
            ptr::null(),
        ))
    };
    assert_eq!(res["ok"], false);
    assert_eq!(res["error_code"], "KM-TWO-FACTOR-REQUIRED");
    let providers = res["two_factor_providers"].as_array().unwrap();
    assert!(providers.contains(&json!("authenticator")));
    assert!(providers.contains(&json!("email")));

    // 2. request_email_code refuses remote plain HTTP, then succeeds against local mock server.
    let remote_http = CString::new("http://192.0.2.55").unwrap();
    let bad_email_req = unsafe {
        take_json(km_core_request_email_code(
            core,
            remote_http.as_ptr(),
            c_email.as_ptr(),
            c_pw.as_ptr(),
        ))
    };
    assert_eq!(bad_email_req["ok"], false);
    assert_eq!(bad_email_req["error_code"], "KM-INSECURE-URL");

    let email_req = unsafe {
        take_json(km_core_request_email_code(
            core,
            c_url.as_ptr(),
            c_email.as_ptr(),
            c_pw.as_ptr(),
        ))
    };
    assert_eq!(email_req["ok"], true, "{email_req}");
    assert_eq!(server.state.email_codes_sent.load(Ordering::SeqCst), 1);

    // 3. Wrong 2FA code is rejected; valid email 2FA code logs in and syncs.
    let wrong_2fa = CString::new("email:000000").unwrap();
    let bad_2fa = unsafe {
        take_json(km_core_login_password(
            core,
            c_url.as_ptr(),
            c_email.as_ptr(),
            c_pw.as_ptr(),
            wrong_2fa.as_ptr(),
        ))
    };
    assert_eq!(bad_2fa["ok"], false);
    assert_eq!(bad_2fa["error_code"], "KM-INVALID-CODE");

    let good_2fa = CString::new("email:654321").unwrap();
    let login_ok = unsafe {
        take_json(km_core_login_password(
            core,
            c_url.as_ptr(),
            c_email.as_ptr(),
            c_pw.as_ptr(),
            good_2fa.as_ptr(),
        ))
    };
    assert_eq!(login_ok["ok"], true, "{login_ok}");
    assert_eq!(login_ok["state"], "unlocked");
    assert_eq!(login_ok["item_count"], 1);

    // 4. Readonly sync succeeds.
    let sync_ok = unsafe { take_json(km_core_sync_readonly(core)) };
    assert_eq!(sync_ok["ok"], true, "{sync_ok}");
    assert_eq!(sync_ok["state"], "unlocked");

    // 5. Create login, card, and secure_note via km_core_create_item_json.
    let login_payload = CString::new(
        json!({
            "item_type": "login",
            "name": "Example Cloud Portal",
            "username": "alice.cloud@example.invalid",
            "password": "Login-Secret-Value-8831!",
            "totp": "GEZDGNBVGY3TQOJQGEZDGNBVGY3TQOJQ",
            "uris": [
                { "uri": "https://auth.cloud.example.invalid/login", "match_mode": "host" },
                { "uri": "^https://.*\\.cloud\\.example\\.invalid/", "match_mode": "regex" }
            ],
            "notes": "LOGIN-PRIVATE-NOTE-DO-NOT-LEAK",
            "favorite": true
        })
        .to_string(),
    )
    .unwrap();
    let created_login =
        unsafe { take_json(km_core_create_item_json(core, login_payload.as_ptr())) };
    assert_eq!(created_login["ok"], true, "{created_login}");
    let login_id = created_login["item_id"].as_str().unwrap().to_owned();

    let card_payload = CString::new(
        json!({
            "item_type": "card",
            "name": "Fictional Travel Card",
            "notes": "CARD-PRIVATE-NOTE-DO-NOT-LEAK",
            "favorite": false,
            "card": {
                "cardholder_name": "Alice Fictional",
                "number": "4111222233334444",
                "exp_month": "11",
                "exp_year": "2030",
                "code": "987",
                "brand": "Visa"
            }
        })
        .to_string(),
    )
    .unwrap();
    let created_card = unsafe { take_json(km_core_create_item_json(core, card_payload.as_ptr())) };
    assert_eq!(created_card["ok"], true, "{created_card}");
    let card_id = created_card["item_id"].as_str().unwrap().to_owned();

    let note_payload = CString::new(
        json!({
            "item_type": "secure_note",
            "name": "Recovery Codes",
            "notes": "SECURE-NOTE-BODY-DO-NOT-LEAK-7741",
            "favorite": false
        })
        .to_string(),
    )
    .unwrap();
    let created_note = unsafe { take_json(km_core_create_item_json(core, note_payload.as_ptr())) };
    assert_eq!(created_note["ok"], true, "{created_note}");
    let note_id = created_note["item_id"].as_str().unwrap().to_owned();
    assert_eq!(created_note["item_count"], 4);

    // 6. list_vault_items_json redaction & schema verification.
    let list_raw = unsafe { take_raw_string(km_core_list_vault_items_json(core, ptr::null(), 0)) };
    for forbidden in [
        "Login-Secret-Value-8831!",
        "GEZDGNBVGY3TQOJQGEZDGNBVGY3TQOJQ",
        "LOGIN-PRIVATE-NOTE-DO-NOT-LEAK",
        "4111222233334444",
        "987",
        "CARD-PRIVATE-NOTE-DO-NOT-LEAK",
        "SECURE-NOTE-BODY-DO-NOT-LEAK-7741",
        "Shared-WiFi-Secret-4422!",
        "SHARED-SECRET-NOTE-NEVER-LEAK",
    ] {
        assert!(
            !list_raw.contains(forbidden),
            "secret {forbidden:?} leaked into list_vault_items_json!"
        );
    }
    let list_json: Value = serde_json::from_str(&list_raw).unwrap();
    assert_eq!(list_json["ok"], true);
    let items = list_json["items"].as_array().unwrap();
    assert_eq!(items.len(), 4);

    let allowed_keys = [
        "id",
        "name",
        "username",
        "uri_hosts",
        "folder_id",
        "folder_name",
        "organization_id",
        "organization_name",
        "collection_ids",
        "can_edit",
        "can_view_password",
        "favorite",
        "has_totp",
        "reprompt",
        "item_type",
        "trashed",
        "shared",
        "revision_date",
        "creation_date",
    ];
    for item in items {
        for key in item.as_object().unwrap().keys() {
            assert!(
                allowed_keys.contains(&key.as_str()),
                "unexpected key {key} in vault item summary"
            );
        }
    }
    let shared_summary = items
        .iter()
        .find(|it| it["name"] == "Family Shared WiFi")
        .unwrap();
    assert_eq!(shared_summary["shared"], true);
    assert_eq!(shared_summary["trashed"], false);

    let login_summary = items.iter().find(|it| it["id"] == login_id).unwrap();
    assert_eq!(login_summary["shared"], false);
    assert_eq!(login_summary["has_totp"], true);
    assert_eq!(login_summary["favorite"], true);
    assert!(login_summary["revision_date"].as_str().is_some());
    assert!(login_summary["creation_date"].as_str().is_some());

    // 7. get_item_detail_json: rejected while locked, returns full decrypted fields while unlocked.
    assert_eq!(unsafe { km_core_lock(core) }, 1);
    let c_login_id = CString::new(login_id.as_str()).unwrap();
    let locked_detail =
        unsafe { take_json(km_core_get_item_detail_json(core, c_login_id.as_ptr())) };
    assert_eq!(locked_detail["ok"], false);
    assert_eq!(locked_detail["error_code"], "KM-LOCKED");

    let unlock_ok = unsafe { take_json(km_core_unlock_master(core, c_pw.as_ptr())) };
    assert_eq!(unlock_ok["ok"], true);

    let login_detail =
        unsafe { take_json(km_core_get_item_detail_json(core, c_login_id.as_ptr())) };
    assert_eq!(login_detail["ok"], true, "{login_detail}");
    let l = &login_detail["item"];
    assert_eq!(l["id"], login_id);
    assert_eq!(l["item_type"], "login");
    assert_eq!(l["username"], "alice.cloud@example.invalid");
    assert_eq!(l["password"], "Login-Secret-Value-8831!");
    assert_eq!(l["totp_uri"], "GEZDGNBVGY3TQOJQGEZDGNBVGY3TQOJQ");
    assert_eq!(l["totp_code"].as_str().unwrap().len(), 6);
    assert_eq!(l["totp_period"], 30);
    let rem = l["totp_remaining"].as_u64().unwrap();
    assert!((1..=30).contains(&rem), "unexpected totp_remaining={rem}");
    assert_eq!(l["notes"], "LOGIN-PRIVATE-NOTE-DO-NOT-LEAK");
    assert_eq!(l["uris"].as_array().unwrap().len(), 2);
    assert_eq!(l["uris"][0]["match_mode"], "host");
    assert_eq!(l["uris"][1]["match_mode"], "regex");

    let c_card_id = CString::new(card_id.as_str()).unwrap();
    let card_detail = unsafe { take_json(km_core_get_item_detail_json(core, c_card_id.as_ptr())) };
    assert_eq!(card_detail["ok"], true, "{card_detail}");
    assert_eq!(card_detail["item"]["item_type"], "card");
    assert_eq!(
        card_detail["item"]["card"]["cardholder_name"],
        "Alice Fictional"
    );
    assert_eq!(card_detail["item"]["card"]["number"], "4111222233334444");
    assert_eq!(card_detail["item"]["card"]["exp_month"], "11");
    assert_eq!(card_detail["item"]["card"]["exp_year"], "2030");
    assert_eq!(card_detail["item"]["card"]["code"], "987");
    assert_eq!(card_detail["item"]["card"]["brand"], "Visa");

    let c_note_id = CString::new(note_id.as_str()).unwrap();
    let note_detail = unsafe { take_json(km_core_get_item_detail_json(core, c_note_id.as_ptr())) };
    assert_eq!(note_detail["ok"], true, "{note_detail}");
    assert_eq!(note_detail["item"]["item_type"], "secure_note");
    assert_eq!(
        note_detail["item"]["notes"],
        "SECURE-NOTE-BODY-DO-NOT-LEAK-7741"
    );
    assert!(note_detail["item"]["card"].is_null());

    // 8. Update login & card via km_core_update_item_json.
    let login_patch = CString::new(
        json!({
            "name": "Example Cloud Portal v2",
            "password": "Rotated-Secret-Password-2211!",
            "totp": null,
            "uris": [
                { "uri": "https://exact.example.invalid/signin", "match_mode": "exact" },
                { "uri": "https://ref.example.invalid", "match_mode": "never" }
            ],
            "notes": "Updated notes"
        })
        .to_string(),
    )
    .unwrap();
    let updated_login = unsafe {
        take_json(km_core_update_item_json(
            core,
            c_login_id.as_ptr(),
            login_patch.as_ptr(),
        ))
    };
    assert_eq!(updated_login["ok"], true, "{updated_login}");
    assert_eq!(updated_login["item_id"], login_id);

    let login_after = unsafe { take_json(km_core_get_item_detail_json(core, c_login_id.as_ptr())) };
    assert_eq!(login_after["item"]["name"], "Example Cloud Portal v2");
    assert_eq!(
        login_after["item"]["password"],
        "Rotated-Secret-Password-2211!"
    );
    assert!(login_after["item"]["totp_uri"].is_null());
    assert!(login_after["item"]["totp_code"].is_null());
    assert_eq!(login_after["item"]["uris"][0]["match_mode"], "exact");
    assert_eq!(login_after["item"]["uris"][1]["match_mode"], "never");
    assert_eq!(login_after["item"]["notes"], "Updated notes");

    let card_patch = CString::new(
        json!({
            "card": {
                "exp_year": "2032",
                "code": "654"
            }
        })
        .to_string(),
    )
    .unwrap();
    let updated_card = unsafe {
        take_json(km_core_update_item_json(
            core,
            c_card_id.as_ptr(),
            card_patch.as_ptr(),
        ))
    };
    assert_eq!(updated_card["ok"], true, "{updated_card}");
    let card_after = unsafe { take_json(km_core_get_item_detail_json(core, c_card_id.as_ptr())) };
    assert_eq!(card_after["item"]["card"]["number"], "4111222233334444");
    assert_eq!(card_after["item"]["card"]["exp_year"], "2032");
    assert_eq!(card_after["item"]["card"]["code"], "654");

    // 9. Favorite toggle via km_core_set_favorite.
    let fav_on = unsafe { take_json(km_core_set_favorite(core, c_card_id.as_ptr(), 1)) };
    assert_eq!(fav_on["ok"], true, "{fav_on}");
    let list_fav = unsafe { take_json(km_core_list_vault_items_json(core, ptr::null(), 0)) };
    let card_row = list_fav["items"]
        .as_array()
        .unwrap()
        .iter()
        .find(|it| it["id"] == card_id)
        .unwrap();
    assert_eq!(card_row["favorite"], true);

    let fav_off = unsafe { take_json(km_core_set_favorite(core, c_card_id.as_ptr(), 0)) };
    assert_eq!(fav_off["ok"], true, "{fav_off}");

    // 10. Trash, list with include_trashed, restore, trash again, permanent delete.
    let trashed = unsafe { take_json(km_core_trash_item(core, c_login_id.as_ptr())) };
    assert_eq!(trashed["ok"], true, "{trashed}");
    assert_eq!(trashed["item_count"], 3);

    let active_only = unsafe { take_json(km_core_list_vault_items_json(core, ptr::null(), 0)) };
    assert!(
        !active_only["items"]
            .as_array()
            .unwrap()
            .iter()
            .any(|it| it["id"] == login_id)
    );
    let with_trash = unsafe { take_json(km_core_list_vault_items_json(core, ptr::null(), 1)) };
    let trashed_row = with_trash["items"]
        .as_array()
        .unwrap()
        .iter()
        .find(|it| it["id"] == login_id)
        .expect("trashed item must appear when include_trashed=1");
    assert_eq!(trashed_row["trashed"], true);

    // Trashed items remain inspectable on demand via get_item_detail_json.
    let trashed_detail =
        unsafe { take_json(km_core_get_item_detail_json(core, c_login_id.as_ptr())) };
    assert_eq!(trashed_detail["ok"], true);
    assert_eq!(trashed_detail["item"]["trashed"], true);

    let restored = unsafe { take_json(km_core_restore_item(core, c_login_id.as_ptr())) };
    assert_eq!(restored["ok"], true, "{restored}");
    assert_eq!(restored["item_count"], 4);

    // Trash again and permanently delete from Recycle Bin.
    assert_eq!(
        unsafe { take_json(km_core_trash_item(core, c_login_id.as_ptr())) }["ok"],
        true
    );
    let deleted_from_trash = unsafe { take_json(km_core_delete_item(core, c_login_id.as_ptr())) };
    assert_eq!(deleted_from_trash["ok"], true, "{deleted_from_trash}");
    let after_delete = unsafe { take_json(km_core_list_vault_items_json(core, ptr::null(), 1)) };
    assert!(
        !after_delete["items"]
            .as_array()
            .unwrap()
            .iter()
            .any(|it| it["id"] == login_id)
    );

    // Permanently delete an active item directly as well.
    let deleted_active = unsafe { take_json(km_core_delete_item(core, c_note_id.as_ptr())) };
    assert_eq!(deleted_active["ok"], true, "{deleted_active}");
    assert_eq!(deleted_active["item_count"], 2);

    unsafe { km_core_free(core) };
}

#[test]
fn ffi_device_unlock_full_lifecycle() {
    let temp = tempfile::tempdir().unwrap();
    let data_dir = temp.path().join("kagimio-device-unlock-profile");
    let paths = Paths::in_dir(&data_dir);
    let master_password = testing::account_on_disk(testing::CLASSIC, &paths);
    let _ = testing::items_on_disk(
        testing::CLASSIC,
        &paths,
        &[NewItem {
            username: Some("hello.user@example.invalid".into()),
            password: Some("Device-Unlock-Fixture-Secret!".into()),
            uris: vec![UriInput::from("https://hello.example.invalid")],
            ..NewItem::named(ItemKind::Login, "Device Unlock Login")
        }],
    );

    let c_dir = CString::new(data_dir.to_str().unwrap()).unwrap();
    let mut err: *mut c_char = ptr::null_mut();
    let core = unsafe { km_core_new(c_dir.as_ptr(), &mut err) };
    assert!(!core.is_null());

    let secret_bytes = [0x42u8; 32];
    let wrong_secret_bytes = [0x99u8; 32];
    let handle_bytes = b"kagimio-winhello-key-handle-v1";
    let c_secret_b64 = CString::new(BASE64.encode(&secret_bytes)).unwrap();
    let c_wrong_secret_b64 = CString::new(BASE64.encode(&wrong_secret_bytes)).unwrap();
    let c_short_secret_b64 = CString::new(BASE64.encode(&[1u8; 16])).unwrap();
    let c_handle_b64 = CString::new(BASE64.encode(handle_bytes)).unwrap();
    let c_good_pw = CString::new(master_password.as_str()).unwrap();
    let c_bad_pw = CString::new("wrong-master-password").unwrap();

    // Not enrolled yet.
    assert_eq!(unsafe { km_core_has_device_unlock(core) }, 0);
    let no_handle = unsafe { take_json(km_core_device_unlock_handle(core)) };
    assert_eq!(no_handle["ok"], false);
    assert_eq!(no_handle["error_code"], "KM-DEVICE-UNLOCK-NOT-CONFIGURED");

    // Enabling while locked must fail.
    let locked_enable = unsafe {
        take_json(km_core_enable_device_unlock(
            core,
            c_secret_b64.as_ptr(),
            c_handle_b64.as_ptr(),
            c_good_pw.as_ptr(),
        ))
    };
    assert_eq!(locked_enable["ok"], false);
    assert_eq!(locked_enable["error_code"], "KM-LOCKED");

    // Unlock with master password.
    assert_eq!(
        unsafe { take_json(km_core_unlock_master(core, c_good_pw.as_ptr())) }["ok"],
        true
    );

    // Wrong master password rejected during enrollment.
    let bad_pw_enable = unsafe {
        take_json(km_core_enable_device_unlock(
            core,
            c_secret_b64.as_ptr(),
            c_handle_b64.as_ptr(),
            c_bad_pw.as_ptr(),
        ))
    };
    assert_eq!(bad_pw_enable["ok"], false);
    assert_eq!(bad_pw_enable["error_code"], "KM-WRONG-PASSWORD");
    assert_eq!(unsafe { km_core_has_device_unlock(core) }, 0);

    // Short (<32 bytes) secret rejected.
    let short_enable = unsafe {
        take_json(km_core_enable_device_unlock(
            core,
            c_short_secret_b64.as_ptr(),
            c_handle_b64.as_ptr(),
            c_good_pw.as_ptr(),
        ))
    };
    assert_eq!(short_enable["ok"], false);
    assert_eq!(short_enable["error_code"], "KM-INVALID-INPUT");

    // Valid enrollment succeeds.
    let enabled = unsafe {
        take_json(km_core_enable_device_unlock(
            core,
            c_secret_b64.as_ptr(),
            c_handle_b64.as_ptr(),
            c_good_pw.as_ptr(),
        ))
    };
    assert_eq!(enabled["ok"], true, "{enabled}");
    assert_eq!(unsafe { km_core_has_device_unlock(core) }, 1);

    let got_handle = unsafe { take_json(km_core_device_unlock_handle(core)) };
    assert_eq!(got_handle["ok"], true, "{got_handle}");
    assert_eq!(got_handle["handle_b64"], BASE64.encode(handle_bytes));

    // Lock, reject wrong secret, then unlock with valid device secret.
    assert_eq!(unsafe { km_core_lock(core) }, 1);
    assert_eq!(unsafe { km_core_has_device_unlock(core) }, 1);

    let wrong_unlock =
        unsafe { take_json(km_core_unlock_with_device(core, c_wrong_secret_b64.as_ptr())) };
    assert_eq!(wrong_unlock["ok"], false);
    assert_eq!(wrong_unlock["error_code"], "KM-DEVICE-UNLOCK-INVALID");
    assert_eq!(
        unsafe { take_json(km_core_state_json(core)) }["state"],
        "locked"
    );

    let good_unlock = unsafe { take_json(km_core_unlock_with_device(core, c_secret_b64.as_ptr())) };
    assert_eq!(good_unlock["ok"], true, "{good_unlock}");
    assert_eq!(good_unlock["state"], "unlocked");

    // Restart persistence: free and reopen on the same isolated directory.
    unsafe { km_core_free(core) };
    let core2 = unsafe { km_core_new(c_dir.as_ptr(), &mut err) };
    assert!(!core2.is_null());
    assert_eq!(unsafe { km_core_has_device_unlock(core2) }, 1);
    let persisted_handle = unsafe { take_json(km_core_device_unlock_handle(core2)) };
    assert_eq!(persisted_handle["handle_b64"], BASE64.encode(handle_bytes));

    // Disabling while locked must fail.
    let locked_disable = unsafe { take_json(km_core_disable_device_unlock(core2)) };
    assert_eq!(locked_disable["ok"], false);
    assert_eq!(locked_disable["error_code"], "KM-LOCKED");

    // Unlock via device secret after restart, then disable device unlock.
    assert_eq!(
        unsafe { take_json(km_core_unlock_with_device(core2, c_secret_b64.as_ptr())) }["ok"],
        true
    );
    let disabled = unsafe { take_json(km_core_disable_device_unlock(core2)) };
    assert_eq!(disabled["ok"], true, "{disabled}");
    assert_eq!(unsafe { km_core_has_device_unlock(core2) }, 0);

    assert_eq!(unsafe { km_core_lock(core2) }, 1);
    let after_disable =
        unsafe { take_json(km_core_unlock_with_device(core2, c_secret_b64.as_ptr())) };
    assert_eq!(after_disable["ok"], false);
    assert_eq!(
        after_disable["error_code"],
        "KM-DEVICE-UNLOCK-NOT-CONFIGURED"
    );

    unsafe { km_core_free(core2) };
}

#[test]
fn ffi_auto_lock_restart_offline_unlock_and_logout() {
    let temp = tempfile::tempdir().unwrap();
    let data_dir = temp.path().join("kagimio-autolock-logout-profile");
    let paths = Paths::in_dir(&data_dir);
    let master_password = testing::account_on_disk(testing::CLASSIC, &paths);

    let c_dir = CString::new(data_dir.to_str().unwrap()).unwrap();
    let c_pw = CString::new(master_password.as_str()).unwrap();
    let mut err: *mut c_char = ptr::null_mut();
    let core = unsafe { km_core_new(c_dir.as_ptr(), &mut err) };
    assert!(!core.is_null());

    // Setting auto-lock while locked is rejected (requires unlocked key to MAC-sign settings).
    let locked_set = unsafe { take_json(km_core_set_auto_lock_minutes(core, 15)) };
    assert_eq!(locked_set["ok"], false);
    assert_eq!(locked_set["error_code"], "KM-LOCKED");

    // Unlock offline, configure 15 minutes, then 0 (never).
    assert_eq!(
        unsafe { take_json(km_core_unlock_master(core, c_pw.as_ptr())) }["ok"],
        true
    );
    let set_15 = unsafe { take_json(km_core_set_auto_lock_minutes(core, 15)) };
    assert_eq!(set_15["ok"], true, "{set_15}");
    assert_eq!(set_15["auto_lock_minutes"], 15);
    assert!(data_dir.join("settings.json").exists());
    assert_eq!(unsafe { km_core_lock_if_idle(core) }, 0);

    let set_never = unsafe { take_json(km_core_set_auto_lock_minutes(core, 0)) };
    assert_eq!(set_never["ok"], true, "{set_never}");
    assert_eq!(set_never["auto_lock_minutes"], 0);
    assert_eq!(unsafe { km_core_lock_if_idle(core) }, 0);

    // Restart offline unlock on the same isolated directory.
    unsafe { km_core_free(core) };
    let core2 = unsafe { km_core_new(c_dir.as_ptr(), &mut err) };
    assert!(!core2.is_null());
    let reopened_state = unsafe { take_json(km_core_state_json(core2)) };
    assert_eq!(reopened_state["state"], "locked");

    let unlocked_again = unsafe { take_json(km_core_unlock_master(core2, c_pw.as_ptr())) };
    assert_eq!(unlocked_again["ok"], true, "{unlocked_again}");
    assert_eq!(unlocked_again["state"], "unlocked");
    assert_eq!(unsafe { km_core_lock_if_idle(core2) }, 0);

    // Logout clears keys and removes account/vault/settings files.
    let logged_out = unsafe { take_json(km_core_logout(core2)) };
    assert_eq!(logged_out["ok"], true, "{logged_out}");
    assert_eq!(logged_out["state"], "logged_out");
    assert!(logged_out.get("email").is_none());
    assert!(logged_out.get("server_url").is_none());
    assert_eq!(logged_out["item_count"], 0);

    assert!(!data_dir.join("account.json").exists());
    assert!(!data_dir.join("vault.json").exists());
    assert!(!data_dir.join("settings.json").exists());

    let list_after_logout =
        unsafe { take_json(km_core_list_vault_items_json(core2, ptr::null(), 1)) };
    assert_eq!(list_after_logout["ok"], false);
    assert_eq!(list_after_logout["error_code"], "KM-NOT-LOGGED-IN");

    unsafe { km_core_free(core2) };
}

#[test]
fn ffi_auto_argon2id_32_6_4_recovery_offline_restart_and_prelogin_info() {
    let email = "argon2.auto32@example.invalid";
    let password = "Argon2-Auto32-Master-Password-771!";
    // Server prelogin returns flat HTTP 200 PBKDF2 600000 (matching live Bitwarden Cloud 2026.11.4),
    // while the account actually uses Bitwarden's 2026 Argon2id default (32 MiB / 6 / 4).
    let server = MockServer::start_with_kdf(
        email,
        password,
        None,
        Kdf::Argon2id {
            iterations: 6,
            memory_mib: 32,
            parallelism: 4,
        },
        MockPreloginMode::FlatPasswordPrelogin200Pbkdf2 {
            iterations: 600_000,
        },
    );

    let temp = tempfile::tempdir().unwrap();
    let data_dir = temp.path().join("kagimio-argon2-auto32-profile");
    let c_dir = CString::new(data_dir.to_str().unwrap()).unwrap();
    let mut err: *mut c_char = ptr::null_mut();
    let core = unsafe { km_core_new(c_dir.as_ptr(), &mut err) };
    assert!(!core.is_null(), "km_core_new failed: {:?}", unsafe {
        take_opt_string(err)
    });

    let c_url = CString::new(server.base_url.as_str()).unwrap();
    let c_email = CString::new(email).unwrap();
    let c_pw = CString::new(password).unwrap();

    // 1. Read-only prelogin inspection queries /prelogin/password and checks /prelogin once,
    //    returning the server's flat legacy PBKDF2 600,000 without sending any password.
    let prelogin =
        unsafe { take_json(km_core_prelogin_info_json(core, c_url.as_ptr(), c_email.as_ptr())) };
    assert_eq!(prelogin["ok"], true, "{prelogin}");
    assert_eq!(prelogin["algorithm"], "pbkdf2");
    assert_eq!(prelogin["iterations"], 600_000);
    assert!(prelogin.get("memory_mib").is_none());
    assert!(prelogin.get("parallelism").is_none());
    assert_eq!(prelogin["nested"], false);

    // Remote plain HTTP is rejected on prelogin inspection too.
    let remote_http = CString::new("http://192.0.2.55").unwrap();
    let bad_prelogin = unsafe {
        take_json(km_core_prelogin_info_json(
            core,
            remote_http.as_ptr(),
            c_email.as_ptr(),
        ))
    };
    assert_eq!(bad_prelogin["ok"], false);
    assert_eq!(bad_prelogin["error_code"], "KM-INSECURE-URL");

    // 2. Auto login (kdf_json = NULL) automatically recovers using Bitwarden's Argon2id 32/6/4
    //    default on the very first call, returning matched_kdf and unlocking the vault!
    let login_ok = unsafe {
        take_json(km_core_login_password(
            core,
            c_url.as_ptr(),
            c_email.as_ptr(),
            c_pw.as_ptr(),
            ptr::null(),
        ))
    };
    assert_eq!(login_ok["ok"], true, "{login_ok}");
    assert_eq!(login_ok["state"], "unlocked");
    assert_eq!(login_ok["item_count"], 1);
    assert_eq!(
        login_ok["matched_kdf"],
        json!({
            "algorithm": "argon2id",
            "iterations": 6,
            "memory_mib": 32,
            "parallelism": 4
        })
    );

    // 3. km_core_state_json reports the exact persisted Argon2id 32/6/4 KDF parameters.
    let state = unsafe { take_json(km_core_state_json(core)) };
    assert_eq!(state["ok"], true, "{state}");
    assert_eq!(state["state"], "unlocked");
    assert_eq!(state["kdf_algorithm"], "argon2id");
    assert_eq!(state["kdf_iterations"], 6);
    assert_eq!(state["kdf_memory_mib"], 32);
    assert_eq!(state["kdf_parallelism"], 4);

    // 4. Restart KmCore on the same temp dir and verify offline master-password unlock succeeds
    //    using the saved Argon2id 32/6/4 parameters (even though token response carried PBKDF2!).
    unsafe { km_core_free(core) };
    let core2 = unsafe { km_core_new(c_dir.as_ptr(), &mut err) };
    assert!(!core2.is_null(), "km_core_new reopen failed");

    let locked_state = unsafe { take_json(km_core_state_json(core2)) };
    assert_eq!(locked_state["state"], "locked");
    assert_eq!(locked_state["kdf_algorithm"], "argon2id");
    assert_eq!(locked_state["kdf_iterations"], 6);
    assert_eq!(locked_state["kdf_memory_mib"], 32);
    assert_eq!(locked_state["kdf_parallelism"], 4);

    let offline_unlock = unsafe { take_json(km_core_unlock_master(core2, c_pw.as_ptr())) };
    assert_eq!(offline_unlock["ok"], true, "{offline_unlock}");
    assert_eq!(offline_unlock["state"], "unlocked");
    assert_eq!(offline_unlock["item_count"], 1);

    // After logout, kdf_* fields are omitted from state JSON.
    let logged_out = unsafe { take_json(km_core_logout(core2)) };
    assert_eq!(logged_out["ok"], true);
    let logged_out_state = unsafe { take_json(km_core_state_json(core2)) };
    assert_eq!(logged_out_state["state"], "logged_out");
    assert!(logged_out_state.get("kdf_algorithm").is_none());
    assert!(logged_out_state.get("kdf_iterations").is_none());
    assert!(logged_out_state.get("kdf_memory_mib").is_none());
    assert!(logged_out_state.get("kdf_parallelism").is_none());

    unsafe { km_core_free(core2) };
}

#[test]
fn ffi_auto_argon2id_64_3_4_recovery_returns_matched_kdf_on_2fa() {
    let email = "argon2.auto64.2fa@example.invalid";
    let password = "Argon2-Auto64-2FA-Master-Password-772!";
    // Flat legacy PBKDF2 600,000 prelogin + account actually on Bitwarden's 2023-2025
    // Argon2id default (64 MiB / 3 / 4) with 2FA enabled.
    let server = MockServer::start_with_kdf(
        email,
        password,
        Some("654321"),
        Kdf::Argon2id {
            iterations: 3,
            memory_mib: 64,
            parallelism: 4,
        },
        MockPreloginMode::LegacyPbkdf2 {
            iterations: 600_000,
        },
    );

    let temp = tempfile::tempdir().unwrap();
    let data_dir = temp.path().join("kagimio-argon2-auto64-2fa-profile");
    let c_dir = CString::new(data_dir.to_str().unwrap()).unwrap();
    let mut err: *mut c_char = ptr::null_mut();
    let core = unsafe { km_core_new(c_dir.as_ptr(), &mut err) };
    assert!(!core.is_null());

    let c_url = CString::new(server.base_url.as_str()).unwrap();
    let c_email = CString::new(email).unwrap();
    let c_pw = CString::new(password).unwrap();

    // 1. Auto login recovers Argon2id 64/3/4 and returns KM-TWO-FACTOR-REQUIRED WITH matched_kdf.
    let challenge = unsafe {
        take_json(km_core_login_password(
            core,
            c_url.as_ptr(),
            c_email.as_ptr(),
            c_pw.as_ptr(),
            ptr::null(),
        ))
    };
    assert_eq!(challenge["ok"], false, "{challenge}");
    assert_eq!(challenge["error_code"], "KM-TWO-FACTOR-REQUIRED");
    assert_eq!(
        challenge["matched_kdf"],
        json!({
            "algorithm": "argon2id",
            "iterations": 3,
            "memory_mib": 64,
            "parallelism": 4
        })
    );

    // 2. Caller locks in matched_kdf for email code request and 2FA submission.
    let c_matched_kdf = CString::new(challenge["matched_kdf"].to_string()).unwrap();
    let email_req = unsafe {
        take_json(km_core_request_email_code_ex(
            core,
            c_url.as_ptr(),
            c_email.as_ptr(),
            c_pw.as_ptr(),
            c_matched_kdf.as_ptr(),
        ))
    };
    assert_eq!(email_req["ok"], true, "{email_req}");
    assert_eq!(server.state.email_codes_sent.load(Ordering::SeqCst), 1);

    let c_code = CString::new("email:654321").unwrap();
    let login_ok = unsafe {
        take_json(km_core_login_password_ex(
            core,
            c_url.as_ptr(),
            c_email.as_ptr(),
            c_pw.as_ptr(),
            c_code.as_ptr(),
            c_matched_kdf.as_ptr(),
        ))
    };
    assert_eq!(login_ok["ok"], true, "{login_ok}");
    assert_eq!(login_ok["state"], "unlocked");
    assert_eq!(
        login_ok["matched_kdf"],
        json!({
            "algorithm": "argon2id",
            "iterations": 3,
            "memory_mib": 64,
            "parallelism": 4
        })
    );

    unsafe { km_core_free(core) };
    let core2 = unsafe { km_core_new(c_dir.as_ptr(), &mut err) };
    assert!(!core2.is_null());
    let unlocked = unsafe { take_json(km_core_unlock_master(core2, c_pw.as_ptr())) };
    assert_eq!(unlocked["ok"], true, "{unlocked}");
    unsafe { km_core_free(core2) };
}

#[test]
fn ffi_custom_non_default_argon2id_returns_lfp_and_explicit_override_succeeds() {
    let email = "argon2.custom128@example.invalid";
    let password = "Argon2-Custom128-Master-Password-773!";
    // Flat legacy PBKDF2 600,000 prelogin + account on custom non-default Argon2id (128 MiB / 5 / 4).
    let server = MockServer::start_with_kdf(
        email,
        password,
        None,
        Kdf::Argon2id {
            iterations: 5,
            memory_mib: 128,
            parallelism: 4,
        },
        MockPreloginMode::LegacyPbkdf2 {
            iterations: 600_000,
        },
    );

    let temp = tempfile::tempdir().unwrap();
    let data_dir = temp.path().join("kagimio-argon2-custom128-profile");
    let c_dir = CString::new(data_dir.to_str().unwrap()).unwrap();
    let mut err: *mut c_char = ptr::null_mut();
    let core = unsafe { km_core_new(c_dir.as_ptr(), &mut err) };
    assert!(!core.is_null());

    let c_url = CString::new(server.base_url.as_str()).unwrap();
    let c_email = CString::new(email).unwrap();
    let c_pw = CString::new(password).unwrap();

    // 1. Auto login tries PBKDF2 600k + official Argon2id defaults, all fail -> returns original KM-400-R-LFP.
    let auto_fail = unsafe {
        take_json(km_core_login_password(
            core,
            c_url.as_ptr(),
            c_email.as_ptr(),
            c_pw.as_ptr(),
            ptr::null(),
        ))
    };
    assert_eq!(auto_fail["ok"], false, "{auto_fail}");
    assert_eq!(auto_fail["error_code"], "KM-400-R-LFP");
    assert!(auto_fail.get("matched_kdf").is_none());

    let c_auto_json = CString::new(r#"{"algorithm":"auto"}"#).unwrap();
    let auto_ex_fail = unsafe {
        take_json(km_core_login_password_ex(
            core,
            c_url.as_ptr(),
            c_email.as_ptr(),
            c_pw.as_ptr(),
            ptr::null(),
            c_auto_json.as_ptr(),
        ))
    };
    assert_eq!(auto_ex_fail["ok"], false, "{auto_ex_fail}");
    assert_eq!(auto_ex_fail["error_code"], "KM-400-R-LFP");

    // 2. Wrong password with explicit Argon2id override reports manual diagnostic shape 'M'.
    let c_custom_json = CString::new(
        r#"{"algorithm":"argon2id","iterations":5,"memory_mib":128,"parallelism":4}"#,
    )
    .unwrap();
    let c_wrong_pw = CString::new("Wrong-Argon2-Password!").unwrap();
    let manual_wrong = unsafe {
        take_json(km_core_login_password_ex(
            core,
            c_url.as_ptr(),
            c_email.as_ptr(),
            c_wrong_pw.as_ptr(),
            ptr::null(),
            c_custom_json.as_ptr(),
        ))
    };
    assert_eq!(manual_wrong["ok"], false, "{manual_wrong}");
    assert_eq!(manual_wrong["error_code"], "KM-400-R-MFA");

    // 3. Explicit custom Argon2id override succeeds and persists for offline restart unlock.
    let login_ok = unsafe {
        take_json(km_core_login_password_ex(
            core,
            c_url.as_ptr(),
            c_email.as_ptr(),
            c_pw.as_ptr(),
            ptr::null(),
            c_custom_json.as_ptr(),
        ))
    };
    assert_eq!(login_ok["ok"], true, "{login_ok}");
    assert_eq!(login_ok["state"], "unlocked");
    assert_eq!(
        login_ok["matched_kdf"],
        json!({
            "algorithm": "argon2id",
            "iterations": 5,
            "memory_mib": 128,
            "parallelism": 4
        })
    );

    unsafe { km_core_free(core) };
    let core2 = unsafe { km_core_new(c_dir.as_ptr(), &mut err) };
    assert!(!core2.is_null());
    let unlocked = unsafe { take_json(km_core_unlock_master(core2, c_pw.as_ptr())) };
    assert_eq!(unlocked["ok"], true, "{unlocked}");
    unsafe { km_core_free(core2) };
}

#[test]
fn ffi_flat_prelogin_password_upgrades_from_legacy_prelogin_argon2id() {
    let email = "argon2.legacy.richer@example.invalid";
    let password = "Argon2-RicherLegacy-Master-Password-774!";
    // `/accounts/prelogin/password` returns HTTP 200 flat PBKDF2 600,000, while
    // `/accounts/prelogin` returns custom Argon2id 128 MiB / 5 / 4.
    let server = MockServer::start_with_kdf(
        email,
        password,
        None,
        Kdf::Argon2id {
            iterations: 5,
            memory_mib: 128,
            parallelism: 4,
        },
        MockPreloginMode::FlatPasswordPrelogin200WithRicherLegacyArgon2id {
            iterations: 5,
            memory_mib: 128,
            parallelism: 4,
        },
    );

    let temp = tempfile::tempdir().unwrap();
    let data_dir = temp.path().join("kagimio-richer-legacy-prelogin-profile");
    let c_dir = CString::new(data_dir.to_str().unwrap()).unwrap();
    let mut err: *mut c_char = ptr::null_mut();
    let core = unsafe { km_core_new(c_dir.as_ptr(), &mut err) };
    assert!(!core.is_null());

    let c_url = CString::new(server.base_url.as_str()).unwrap();
    let c_email = CString::new(email).unwrap();
    let c_pw = CString::new(password).unwrap();

    // 1. Prelogin inspection automatically picks `/accounts/prelogin`'s Argon2id 128/5/4.
    let prelogin =
        unsafe { take_json(km_core_prelogin_info_json(core, c_url.as_ptr(), c_email.as_ptr())) };
    assert_eq!(prelogin["ok"], true, "{prelogin}");
    assert_eq!(prelogin["algorithm"], "argon2id");
    assert_eq!(prelogin["iterations"], 5);
    assert_eq!(prelogin["memory_mib"], 128);
    assert_eq!(prelogin["parallelism"], 4);

    // 2. Auto login succeeds on the VERY FIRST token request (no Argon2id fallback probing needed).
    let login_ok = unsafe {
        take_json(km_core_login_password(
            core,
            c_url.as_ptr(),
            c_email.as_ptr(),
            c_pw.as_ptr(),
            ptr::null(),
        ))
    };
    assert_eq!(login_ok["ok"], true, "{login_ok}");
    assert_eq!(login_ok["state"], "unlocked");
    assert_eq!(server.state.token_requests.load(Ordering::SeqCst), 1);
    assert_eq!(
        login_ok["matched_kdf"],
        json!({
            "algorithm": "argon2id",
            "iterations": 5,
            "memory_mib": 128,
            "parallelism": 4
        })
    );

    // 3. Offline restart unlock succeeds using saved Argon2id 128/5/4.
    unsafe { km_core_free(core) };
    let core2 = unsafe { km_core_new(c_dir.as_ptr(), &mut err) };
    assert!(!core2.is_null());
    let unlocked = unsafe { take_json(km_core_unlock_master(core2, c_pw.as_ptr())) };
    assert_eq!(unlocked["ok"], true, "{unlocked}");
    unsafe { km_core_free(core2) };
}

#[test]
fn ffi_no_fallback_probing_for_override_nested_or_pbkdf2_accounts() {
    // A. Explicit kdf_override NEVER triggers fallback probing even when account is Argon2id 32/6/4.
    {
        let email = "noprobe.override@example.invalid";
        let password = "NoProbe-Override-Password-775!";
        let server = MockServer::start_with_kdf(
            email,
            password,
            None,
            Kdf::Argon2id {
                iterations: 6,
                memory_mib: 32,
                parallelism: 4,
            },
            MockPreloginMode::LegacyPbkdf2 {
                iterations: 600_000,
            },
        );
        let temp = tempfile::tempdir().unwrap();
        let data_dir = temp.path().join("noprobe-override");
        let c_dir = CString::new(data_dir.to_str().unwrap()).unwrap();
        let mut err: *mut c_char = ptr::null_mut();
        let core = unsafe { km_core_new(c_dir.as_ptr(), &mut err) };
        assert!(!core.is_null());

        let c_url = CString::new(server.base_url.as_str()).unwrap();
        let c_email = CString::new(email).unwrap();
        let c_pw = CString::new(password).unwrap();
        let c_pbkdf2 = CString::new(r#"{"algorithm":"pbkdf2","iterations":600000}"#).unwrap();

        let res = unsafe {
            take_json(km_core_login_password_ex(
                core,
                c_url.as_ptr(),
                c_email.as_ptr(),
                c_pw.as_ptr(),
                ptr::null(),
                c_pbkdf2.as_ptr(),
            ))
        };
        assert_eq!(res["ok"], false, "{res}");
        assert_eq!(res["error_code"], "KM-400-R-MFP");
        assert_eq!(server.state.token_requests.load(Ordering::SeqCst), 1);
        unsafe { km_core_free(core) };
    }

    // B. Nested KdfSettings (even PBKDF2 600k) NEVER triggers fallback probing or legacy prelogin.
    {
        let email = "noprobe.nested@example.invalid";
        let password = "NoProbe-Nested-Password-776!";
        let server = MockServer::start_with_kdf(
            email,
            password,
            None,
            Kdf::Argon2id {
                iterations: 6,
                memory_mib: 32,
                parallelism: 4,
            },
            MockPreloginMode::NestedPbkdf2 {
                iterations: 600_000,
            },
        );
        let temp = tempfile::tempdir().unwrap();
        let data_dir = temp.path().join("noprobe-nested");
        let c_dir = CString::new(data_dir.to_str().unwrap()).unwrap();
        let mut err: *mut c_char = ptr::null_mut();
        let core = unsafe { km_core_new(c_dir.as_ptr(), &mut err) };
        assert!(!core.is_null());

        let c_url = CString::new(server.base_url.as_str()).unwrap();
        let c_email = CString::new(email).unwrap();
        let c_pw = CString::new(password).unwrap();

        let res = unsafe {
            take_json(km_core_login_password(
                core,
                c_url.as_ptr(),
                c_email.as_ptr(),
                c_pw.as_ptr(),
                ptr::null(),
            ))
        };
        assert_eq!(res["ok"], false, "{res}");
        assert_eq!(res["error_code"], "KM-400-R-NFP");
        assert_eq!(server.state.prelogin_legacy_requests.load(Ordering::SeqCst), 0);
        assert_eq!(server.state.token_requests.load(Ordering::SeqCst), 1);
        unsafe { km_core_free(core) };
    }

    // C. Standard PBKDF2 600,000 account succeeds on the very first token request without extra calls.
    {
        let email = "pbkdf2.direct@example.invalid";
        let password = "Pbkdf2-Direct-Password-777!";
        let server = MockServer::start_with_kdf(
            email,
            password,
            None,
            Kdf::Pbkdf2 {
                iterations: 600_000,
            },
            MockPreloginMode::LegacyPbkdf2 {
                iterations: 600_000,
            },
        );
        let temp = tempfile::tempdir().unwrap();
        let data_dir = temp.path().join("pbkdf2-direct");
        let c_dir = CString::new(data_dir.to_str().unwrap()).unwrap();
        let mut err: *mut c_char = ptr::null_mut();
        let core = unsafe { km_core_new(c_dir.as_ptr(), &mut err) };
        assert!(!core.is_null());

        let c_url = CString::new(server.base_url.as_str()).unwrap();
        let c_email = CString::new(email).unwrap();
        let c_pw = CString::new(password).unwrap();

        let res = unsafe {
            take_json(km_core_login_password(
                core,
                c_url.as_ptr(),
                c_email.as_ptr(),
                c_pw.as_ptr(),
                ptr::null(),
            ))
        };
        assert_eq!(res["ok"], true, "{res}");
        assert_eq!(res["state"], "unlocked");
        assert_eq!(server.state.token_requests.load(Ordering::SeqCst), 1);
        assert_eq!(
            res["matched_kdf"],
            json!({
                "algorithm": "pbkdf2",
                "iterations": 600_000
            })
        );
        unsafe { km_core_free(core) };
    }
}

#[test]
fn ffi_kdf_override_pbkdf2_explicit_and_nested_prelogin_info() {
    let email = "pbkdf2.explicit@example.invalid";
    let password = "Pbkdf2-Explicit-Master-Password-882!";
    // Server prelogin advertises nested Argon2id, while account actually uses PBKDF2 600000.
    let server = MockServer::start_with_kdf(
        email,
        password,
        None,
        Kdf::Pbkdf2 {
            iterations: 600_000,
        },
        MockPreloginMode::NestedArgon2id {
            iterations: 6,
            memory_mib: 32,
            parallelism: 4,
        },
    );

    let temp = tempfile::tempdir().unwrap();
    let data_dir = temp.path().join("kagimio-pbkdf2-override-profile");
    let c_dir = CString::new(data_dir.to_str().unwrap()).unwrap();
    let mut err: *mut c_char = ptr::null_mut();
    let core = unsafe { km_core_new(c_dir.as_ptr(), &mut err) };
    assert!(!core.is_null());

    let c_url = CString::new(server.base_url.as_str()).unwrap();
    let c_email = CString::new(email).unwrap();
    let c_pw = CString::new(password).unwrap();

    // Prelogin inspection reports nested Argon2id params without password.
    let prelogin =
        unsafe { take_json(km_core_prelogin_info_json(core, c_url.as_ptr(), c_email.as_ptr())) };
    assert_eq!(prelogin["ok"], true, "{prelogin}");
    assert_eq!(prelogin["algorithm"], "argon2id");
    assert_eq!(prelogin["iterations"], 6);
    assert_eq!(prelogin["memory_mib"], 32);
    assert_eq!(prelogin["parallelism"], 4);
    assert_eq!(prelogin["nested"], true);

    // Explicit PBKDF2 override succeeds and saves PBKDF2 in state.
    let c_pbkdf2_json =
        CString::new(r#"{"algorithm":"pbkdf2","iterations":600000}"#).unwrap();
    let login_ok = unsafe {
        take_json(km_core_login_password_ex(
            core,
            c_url.as_ptr(),
            c_email.as_ptr(),
            c_pw.as_ptr(),
            ptr::null(),
            c_pbkdf2_json.as_ptr(),
        ))
    };
    assert_eq!(login_ok["ok"], true, "{login_ok}");
    assert_eq!(login_ok["state"], "unlocked");

    let state = unsafe { take_json(km_core_state_json(core)) };
    assert_eq!(state["kdf_algorithm"], "pbkdf2");
    assert_eq!(state["kdf_iterations"], 600_000);
    assert!(state.get("kdf_memory_mib").is_none());
    assert!(state.get("kdf_parallelism").is_none());

    // Offline restart unlock uses the saved PBKDF2 parameters.
    unsafe { km_core_free(core) };
    let core2 = unsafe { km_core_new(c_dir.as_ptr(), &mut err) };
    assert!(!core2.is_null());
    let unlocked = unsafe { take_json(km_core_unlock_master(core2, c_pw.as_ptr())) };
    assert_eq!(unlocked["ok"], true, "{unlocked}");
    unsafe { km_core_free(core2) };
}

#[test]
fn ffi_kdf_override_rejects_out_of_bounds_and_malformed_params() {
    let temp = tempfile::tempdir().unwrap();
    let data_dir = temp.path().join("kagimio-invalid-kdf-profile");
    let c_dir = CString::new(data_dir.to_str().unwrap()).unwrap();
    let mut err: *mut c_char = ptr::null_mut();
    let core = unsafe { km_core_new(c_dir.as_ptr(), &mut err) };
    assert!(!core.is_null());

    let c_url = CString::new("http://127.0.0.1:9").unwrap();
    let c_email = CString::new("bounds.tester@example.invalid").unwrap();
    let secret_pw = "DoNotLeakThisMasterPassword-999!";
    let c_pw = CString::new(secret_pw).unwrap();

    let invalid_cases = [
        // Argon2id below/above bounds
        r#"{"algorithm":"argon2id","iterations":6,"memory_mib":4,"parallelism":4}"#,
        r#"{"algorithm":"argon2id","iterations":6,"memory_mib":2048,"parallelism":4}"#,
        r#"{"algorithm":"argon2id","iterations":1,"memory_mib":32,"parallelism":4}"#,
        r#"{"algorithm":"argon2id","iterations":101,"memory_mib":32,"parallelism":4}"#,
        r#"{"algorithm":"argon2id","iterations":6,"memory_mib":32,"parallelism":0}"#,
        r#"{"algorithm":"argon2id","iterations":6,"memory_mib":32,"parallelism":17}"#,
        // PBKDF2 below/above bounds
        r#"{"algorithm":"pbkdf2","iterations":100}"#,
        r#"{"algorithm":"pbkdf2","iterations":100000001}"#,
        // Missing fields / unknown algorithm / malformed JSON
        r#"{"algorithm":"argon2id","iterations":6}"#,
        r#"{"algorithm":"pbkdf2"}"#,
        r#"{"algorithm":"scrypt","iterations":600000}"#,
        r#"not valid json"#,
    ];

    for case in invalid_cases {
        let c_kdf = CString::new(case).unwrap();
        let login_res = unsafe {
            take_json(km_core_login_password_ex(
                core,
                c_url.as_ptr(),
                c_email.as_ptr(),
                c_pw.as_ptr(),
                ptr::null(),
                c_kdf.as_ptr(),
            ))
        };
        assert_eq!(login_res["ok"], false, "case={case} res={login_res}");
        assert_eq!(
            login_res["error_code"], "KM-INVALID-KDF",
            "case={case} res={login_res}"
        );
        assert!(!login_res.to_string().contains(secret_pw));

        let email_res = unsafe {
            take_json(km_core_request_email_code_ex(
                core,
                c_url.as_ptr(),
                c_email.as_ptr(),
                c_pw.as_ptr(),
                c_kdf.as_ptr(),
            ))
        };
        assert_eq!(email_res["ok"], false, "case={case} res={email_res}");
        assert_eq!(
            email_res["error_code"], "KM-INVALID-KDF",
            "case={case} res={email_res}"
        );
        assert!(!email_res.to_string().contains(secret_pw));
    }

    unsafe { km_core_free(core) };
}

#[test]
fn ffi_folders_organizations_collections_transfers_and_hidden_password_redline() {
    let email = "org.tester@example.invalid";
    let password = "KagiMio-Org-Test-Password-888!";
    let server = MockServer::start(email, password, None);
    let org_id = "11111111-1111-4111-8111-111111111111";

    let temp = tempfile::tempdir().unwrap();
    let data_dir = temp.path().join("kagimio-org-profile");
    let c_dir = CString::new(data_dir.to_str().unwrap()).unwrap();
    let mut err: *mut c_char = ptr::null_mut();
    let core = unsafe { km_core_new(c_dir.as_ptr(), &mut err) };
    assert!(!core.is_null());

    let c_url = CString::new(server.base_url.as_str()).unwrap();
    let c_email = CString::new(email).unwrap();
    let c_pw = CString::new(password).unwrap();

    let login = unsafe {
        take_json(km_core_login_password(
            core,
            c_url.as_ptr(),
            c_email.as_ptr(),
            c_pw.as_ptr(),
            ptr::null(),
        ))
    };
    assert_eq!(login["ok"], true, "{login}");

    // 1. Directory snapshot lists the organization with owner permissions.
    let dir0 = unsafe { take_json(km_core_get_directory_json(core)) };
    assert_eq!(dir0["ok"], true, "{dir0}");
    assert_eq!(dir0["organizations"].as_array().unwrap().len(), 1);
    assert_eq!(dir0["organizations"][0]["id"], org_id);
    assert_eq!(dir0["organizations"][0]["role"], "owner");
    assert_eq!(dir0["organizations"][0]["can_create_collections"], true);
    assert_eq!(dir0["organizations"][0]["can_manage_all_collections"], true);

    // 2. Folder CRUD (create, rename, delete).
    let f_create_payload = CString::new(r#"{"name":"Work"}"#).unwrap();
    let f_created = unsafe { take_json(km_core_create_folder_json(core, f_create_payload.as_ptr())) };
    assert_eq!(f_created["ok"], true, "{f_created}");
    let folder_id = f_created["folder"]["id"].as_str().unwrap().to_owned();
    assert_eq!(f_created["folder"]["name"], "Work");

    let f_rename_payload =
        CString::new(json!({"folder_id": folder_id, "name": "Work Renamed"}).to_string()).unwrap();
    let f_renamed = unsafe { take_json(km_core_rename_folder_json(core, f_rename_payload.as_ptr())) };
    assert_eq!(f_renamed["ok"], true, "{f_renamed}");

    // 3. List org users + create/get/update shared collections.
    let c_org = CString::new(org_id).unwrap();
    let org_users = unsafe { take_json(km_core_list_org_users_json(core, c_org.as_ptr())) };
    assert_eq!(org_users["ok"], true, "{org_users}");
    assert_eq!(org_users["users"].as_array().unwrap().len(), 2);

    let col_create_payload = CString::new(
        json!({
            "organization_id": org_id,
            "name": "Shared Vault",
            "users": [
                { "id": "org-user-owner", "read_only": false, "hide_passwords": false, "manage": true },
                { "id": "org-user-bob", "read_only": true, "hide_passwords": true, "manage": false }
            ]
        })
        .to_string(),
    )
    .unwrap();
    let col_created =
        unsafe { take_json(km_core_create_collection_json(core, col_create_payload.as_ptr())) };
    assert_eq!(col_created["ok"], true, "{col_created}");
    let col_id = col_created["collection"]["id"].as_str().unwrap().to_owned();
    assert_eq!(col_created["collection"]["name"], "Shared Vault");
    assert_eq!(col_created["collection"]["organization_id"], org_id);

    let c_col = CString::new(col_id.as_str()).unwrap();
    let col_details = unsafe {
        take_json(km_core_get_collection_details_json(
            core,
            c_org.as_ptr(),
            c_col.as_ptr(),
        ))
    };
    assert_eq!(col_details["ok"], true, "{col_details}");
    assert_eq!(col_details["collection"]["name"], "Shared Vault");
    assert_eq!(col_details["collection"]["users"].as_array().unwrap().len(), 2);

    let col_update_payload = CString::new(
        json!({
            "organization_id": org_id,
            "collection_id": col_id,
            "name": "Family Shared",
            "users": [
                { "id": "org-user-owner", "read_only": false, "hide_passwords": false, "manage": true }
            ]
        })
        .to_string(),
    )
    .unwrap();
    let col_updated =
        unsafe { take_json(km_core_update_collection_json(core, col_update_payload.as_ptr())) };
    assert_eq!(col_updated["ok"], true, "{col_updated}");

    // Create a second collection so we can test updating item collections.
    let col2_payload = CString::new(
        json!({
            "organization_id": org_id,
            "name": "Engineering",
            "users": []
        })
        .to_string(),
    )
    .unwrap();
    let col2_created =
        unsafe { take_json(km_core_create_collection_json(core, col2_payload.as_ptr())) };
    assert_eq!(col2_created["ok"], true, "{col2_created}");
    let col2_id = col2_created["collection"]["id"].as_str().unwrap().to_owned();

    // 4. Create personal item directly in folder_id, then share it to org + collection.
    let create_personal = CString::new(
        json!({
            "item_type": "login",
            "name": "Personal Cloud",
            "username": "alice",
            "password": "Personal-Password-123!",
            "folder_id": folder_id
        })
        .to_string(),
    )
    .unwrap();
    let created_personal =
        unsafe { take_json(km_core_create_item_json(core, create_personal.as_ptr())) };
    assert_eq!(created_personal["ok"], true, "{created_personal}");
    let personal_id = created_personal["item_id"].as_str().unwrap().to_owned();

    let share_payload = CString::new(
        json!({
            "item_ids": [personal_id],
            "organization_id": org_id,
            "collection_ids": [col_id]
        })
        .to_string(),
    )
    .unwrap();
    let shared = unsafe { take_json(km_core_share_items_json(core, share_payload.as_ptr())) };
    assert_eq!(shared["ok"], true, "{shared}");
    assert_eq!(shared["affected_count"], 1);

    // Verify the shared item is now org-owned, keeps its folder, and decrypts cleanly.
    let c_personal_id = CString::new(personal_id.as_str()).unwrap();
    let detail_after_share =
        unsafe { take_json(km_core_get_item_detail_json(core, c_personal_id.as_ptr())) };
    assert_eq!(detail_after_share["ok"], true, "{detail_after_share}");
    assert_eq!(detail_after_share["item"]["organization_id"], org_id);
    assert_eq!(detail_after_share["item"]["folder_id"], folder_id);
    assert_eq!(detail_after_share["item"]["folder_name"], "Work Renamed");
    assert_eq!(detail_after_share["item"]["password"], "Personal-Password-123!");
    assert_eq!(detail_after_share["item"]["collection_ids"], json!([col_id]));

    // 5. Update item collections directly, then create a new item directly in org.
    let update_cols = CString::new(
        json!({
            "item_id": personal_id,
            "collection_ids": [col_id, col2_id]
        })
        .to_string(),
    )
    .unwrap();
    let updated_cols =
        unsafe { take_json(km_core_update_item_collections_json(core, update_cols.as_ptr())) };
    assert_eq!(updated_cols["ok"], true, "{updated_cols}");

    let create_org_item = CString::new(
        json!({
            "item_type": "login",
            "name": "Org Direct Login",
            "username": "ops",
            "password": "Org-Direct-Password-456!",
            "organization_id": org_id,
            "collection_ids": [col2_id]
        })
        .to_string(),
    )
    .unwrap();
    let created_org =
        unsafe { take_json(km_core_create_item_json(core, create_org_item.as_ptr())) };
    assert_eq!(created_org["ok"], true, "{created_org}");
    let org_item_id = created_org["item_id"].as_str().unwrap().to_owned();

    // 6. Batch move items to folder, then clear folder via update_item_json (set_folder: true, folder_id: null).
    let move_payload = CString::new(
        json!({
            "item_ids": [org_item_id],
            "folder_id": folder_id
        })
        .to_string(),
    )
    .unwrap();
    let moved =
        unsafe { take_json(km_core_move_items_to_folder_json(core, move_payload.as_ptr())) };
    assert_eq!(moved["ok"], true, "{moved}");
    assert_eq!(moved["affected_count"], 1);

    let c_org_item_id = CString::new(org_item_id.as_str()).unwrap();
    let patch_clear_folder = CString::new(
        json!({
            "set_folder": true,
            "folder_id": null,
            "collection_ids": [col_id]
        })
        .to_string(),
    )
    .unwrap();
    let patched = unsafe {
        take_json(km_core_update_item_json(
            core,
            c_org_item_id.as_ptr(),
            patch_clear_folder.as_ptr(),
        ))
    };
    assert_eq!(patched["ok"], true, "{patched}");
    let org_detail =
        unsafe { take_json(km_core_get_item_detail_json(core, c_org_item_id.as_ptr())) };
    assert!(org_detail["item"]["folder_id"].is_null());
    assert_eq!(org_detail["item"]["collection_ids"], json!([col_id]));

    // 7. Clone shared item to personal vault and trash the original.
    let clone_payload = CString::new(
        json!({
            "item_ids": [org_item_id],
            "folder_id": folder_id,
            "trash_originals": true
        })
        .to_string(),
    )
    .unwrap();
    let cloned =
        unsafe { take_json(km_core_clone_items_to_personal_json(core, clone_payload.as_ptr())) };
    assert_eq!(cloned["ok"], true, "{cloned}");
    assert_eq!(cloned["affected_count"], 1);

    let all_items = unsafe { take_json(km_core_list_vault_items_json(core, ptr::null(), 1)) };
    let items_arr = all_items["items"].as_array().unwrap();
    let cloned_item = items_arr
        .iter()
        .find(|i| i["name"] == "Org Direct Login" && i["shared"] == false)
        .expect("cloned personal copy must exist");
    assert_eq!(cloned_item["folder_id"], folder_id);
    let orig_item = items_arr
        .iter()
        .find(|i| i["id"] == org_item_id)
        .expect("original item must still exist in trash");
    assert_eq!(orig_item["trashed"], true);

    // 8. SECURITY REDLINE: mark the initial shared cipher as viewPassword=false, edit=false on server,
    // sync, and verify passwords/TOTP are NEVER returned by detail or take_login_secret, and clone is refused!
    {
        let mut ciphers = server.state.ciphers.lock().unwrap();
        let wifi = ciphers
            .iter_mut()
            .find(|c| c["id"] == "22222222-2222-4222-8222-222222222222")
            .unwrap();
        wifi["viewPassword"] = json!(false);
        wifi["edit"] = json!(false);
    }
    let synced = unsafe { take_json(km_core_sync_readonly(core)) };
    assert_eq!(synced["ok"], true, "{synced}");

    let c_wifi = CString::new("22222222-2222-4222-8222-222222222222").unwrap();
    let wifi_detail = unsafe { take_json(km_core_get_item_detail_json(core, c_wifi.as_ptr())) };
    assert_eq!(wifi_detail["ok"], true, "{wifi_detail}");
    assert_eq!(wifi_detail["item"]["can_edit"], false);
    assert_eq!(wifi_detail["item"]["can_view_password"], false);
    assert_eq!(wifi_detail["item"]["username"], "family-router");
    assert!(wifi_detail["item"]["password"].is_null());
    assert!(wifi_detail["item"]["totp_uri"].is_null());
    assert!(wifi_detail["item"]["totp_code"].is_null());

    let mut out_user: *mut c_char = ptr::null_mut();
    let mut out_pass: *mut c_char = ptr::null_mut();
    let mut out_totp: *mut c_char = ptr::null_mut();
    let mut out_err: *mut c_char = ptr::null_mut();
    let rc = unsafe {
        km_core_take_login_secret(
            core,
            c_wifi.as_ptr(),
            &mut out_user,
            &mut out_pass,
            &mut out_totp,
            &mut out_err,
        )
    };
    assert_eq!(rc, 1);
    assert_eq!(unsafe { take_opt_string(out_user) }.as_deref(), Some("family-router"));
    assert!(unsafe { take_opt_string(out_pass) }.is_none());
    assert!(unsafe { take_opt_string(out_totp) }.is_none());
    assert!(unsafe { take_opt_string(out_err) }.is_none());

    let hidden_clone = CString::new(
        json!({
            "item_ids": ["22222222-2222-4222-8222-222222222222"],
            "folder_id": null,
            "trash_originals": false
        })
        .to_string(),
    )
    .unwrap();
    let hidden_clone_res =
        unsafe { take_json(km_core_clone_items_to_personal_json(core, hidden_clone.as_ptr())) };
    assert_eq!(hidden_clone_res["ok"], false);
    assert_eq!(hidden_clone_res["error_code"], "KM-PERMISSION-DENIED");

    // 9. Delete collection and delete folder cleanly.
    let c_col2 = CString::new(col2_id.as_str()).unwrap();
    let del_col =
        unsafe { take_json(km_core_delete_collection_json(core, c_org.as_ptr(), c_col2.as_ptr())) };
    assert_eq!(del_col["ok"], true, "{del_col}");

    let c_fid = CString::new(folder_id.as_str()).unwrap();
    let del_folder = unsafe { take_json(km_core_delete_folder_json(core, c_fid.as_ptr())) };
    assert_eq!(del_folder["ok"], true, "{del_folder}");

    let dir_final = unsafe { take_json(km_core_get_directory_json(core)) };
    assert_eq!(dir_final["ok"], true);
    assert!(dir_final["folders"].as_array().unwrap().is_empty());
    assert_eq!(dir_final["collections"].as_array().unwrap().len(), 1);

    unsafe { km_core_free(core) };
}
