//! Pure offline integration tests for `kagimio-ffi` (`kagimio_core`).
//!
//! Never contacts any real server and uses only isolated temporary directories and synthetic
//! fictional credentials.

use std::{
    ffi::{CStr, CString, c_char},
    ptr,
};

use core_lib::{ItemKind, NewItem, Paths, UriInput, testing};
use kagimio_core::{
    km_core_free, km_core_list_items_json, km_core_lock, km_core_lock_if_idle,
    km_core_login_password, km_core_new, km_core_state_json, km_core_take_login_secret,
    km_core_unlock_master, km_core_version, km_string_free,
};
use serde_json::Value;

unsafe fn take_json(ptr: *mut c_char) -> Value {
    assert!(!ptr.is_null(), "FFI JSON pointer must not be null");
    let text = unsafe { CStr::from_ptr(ptr) }
        .to_str()
        .expect("FFI JSON must be valid UTF-8")
        .to_owned();
    unsafe { km_string_free(ptr) };
    serde_json::from_str(&text).unwrap_or_else(|e| panic!("invalid JSON {text:?}: {e}"))
}

unsafe fn take_opt_string(ptr: *mut c_char) -> Option<String> {
    if ptr.is_null() {
        return None;
    }
    let text = unsafe { CStr::from_ptr(ptr) }
        .to_str()
        .expect("FFI string must be valid UTF-8")
        .to_owned();
    unsafe { km_string_free(ptr) };
    Some(text)
}

#[test]
fn ffi_rejects_null_and_empty_data_dir_and_exposes_version() {
    let version = unsafe { CStr::from_ptr(km_core_version()) }
        .to_str()
        .unwrap();
    assert!(!version.is_empty());

    let mut err: *mut c_char = ptr::null_mut();
    let handle = unsafe { km_core_new(ptr::null(), &mut err) };
    assert!(handle.is_null());
    let msg = unsafe { take_opt_string(err) }.expect("expected error message for null data_dir");
    assert!(msg.starts_with("KM-INVALID-INPUT:"), "{msg}");

    let empty = CString::new("   ").unwrap();
    let mut err: *mut c_char = ptr::null_mut();
    let handle = unsafe { km_core_new(empty.as_ptr(), &mut err) };
    assert!(handle.is_null());
    let msg = unsafe { take_opt_string(err) }.expect("expected error message for empty data_dir");
    assert!(msg.starts_with("KM-INVALID-INPUT:"), "{msg}");

    // Freeing null pointers is a safe no-op.
    unsafe {
        km_string_free(ptr::null_mut());
        km_core_free(ptr::null_mut());
    }
}

#[test]
fn ffi_full_offline_lifecycle_redaction_and_isolation() {
    let temp = tempfile::tempdir().unwrap();
    let data_dir = temp.path().join("kagimio-isolated-profile");
    let paths = Paths::in_dir(&data_dir);

    // 1. Seed a fictional offline account and two synthetic logins into the isolated profile.
    let master_password = testing::account_on_disk(testing::CLASSIC, &paths);
    let synthetic_user = "fictional.alpha@example.invalid";
    let synthetic_pass = "KagiMio-Fixture-Secret-9981!";
    let synthetic_totp_secret = "GEZDGNBVGY3TQOJQGEZDGNBVGY3TQOJQ";
    let synthetic_note = "TOP-SECRET-SYNTHETIC-NOTE-DO-NOT-LEAK";

    let added_ids = testing::items_on_disk(
        testing::CLASSIC,
        &paths,
        &[
            NewItem {
                favorite: true,
                reprompt: false,
                notes: Some(synthetic_note.into()),
                username: Some(synthetic_user.into()),
                password: Some(synthetic_pass.into()),
                totp: Some(synthetic_totp_secret.into()),
                uris: vec![UriInput::from(
                    "https://login.Portal.Example.Invalid/auth?next=/home",
                )],
                ..NewItem::named(ItemKind::Login, "KagiMio Fixture Portal")
            },
            NewItem {
                favorite: false,
                reprompt: true,
                notes: Some("ANOTHER-PRIVATE-NOTE".into()),
                username: Some("beta.user@example.invalid".into()),
                password: Some("Beta-Secret-7742!".into()),
                totp: None,
                uris: vec![UriInput::from("https://beta.example.invalid/signin")],
                ..NewItem::named(ItemKind::Login, "Other Fictional Account")
            },
        ],
    );
    let portal_id = &added_ids[0];

    // 2. Open core via FFI in the isolated directory.
    let c_dir = CString::new(data_dir.to_str().unwrap()).unwrap();
    let mut err: *mut c_char = ptr::null_mut();
    let core = unsafe { km_core_new(c_dir.as_ptr(), &mut err) };
    assert!(!core.is_null(), "km_core_new failed: {:?}", unsafe {
        take_opt_string(err)
    });
    assert!(err.is_null());

    // 3. Initial state must be `locked`, with email/server present and item_count == 0.
    let state = unsafe { take_json(km_core_state_json(core)) };
    assert_eq!(state["ok"], true);
    assert_eq!(state["state"], "locked");
    assert!(state["email"].as_str().is_some());
    assert!(state["server_url"].as_str().is_some());
    assert_eq!(state["item_count"], 0);
    assert_eq!(state["version"], env!("CARGO_PKG_VERSION"));

    // 4. While locked, list_items_json and take_login_secret must both be rejected.
    let locked_list = unsafe { take_json(km_core_list_items_json(core, ptr::null())) };
    assert_eq!(locked_list["ok"], false);
    assert_eq!(locked_list["error_code"], "KM-LOCKED");
    assert_eq!(locked_list["items"].as_array().unwrap().len(), 0);

    let c_portal_id = CString::new(portal_id.as_str()).unwrap();
    let mut out_u: *mut c_char = ptr::null_mut();
    let mut out_p: *mut c_char = ptr::null_mut();
    let mut out_t: *mut c_char = ptr::null_mut();
    let mut out_e: *mut c_char = ptr::null_mut();
    let rc = unsafe {
        km_core_take_login_secret(
            core,
            c_portal_id.as_ptr(),
            &mut out_u,
            &mut out_p,
            &mut out_t,
            &mut out_e,
        )
    };
    assert_eq!(rc, 0);
    assert!(out_u.is_null());
    assert!(out_p.is_null());
    assert!(out_t.is_null());
    let locked_err = unsafe { take_opt_string(out_e) }.unwrap();
    assert!(locked_err.starts_with("KM-LOCKED:"), "{locked_err}");

    // 5. Wrong master password must be rejected without unlocking.
    let wrong_pw = CString::new("definitely-wrong-master-password").unwrap();
    let wrong_res = unsafe { take_json(km_core_unlock_master(core, wrong_pw.as_ptr())) };
    assert_eq!(wrong_res["ok"], false);
    assert_eq!(wrong_res["error_code"], "KM-WRONG-PASSWORD");
    let still_locked = unsafe { take_json(km_core_state_json(core)) };
    assert_eq!(still_locked["state"], "locked");

    // 6. Correct master password unlocks offline.
    let good_pw = CString::new(master_password).unwrap();
    let unlock_res = unsafe { take_json(km_core_unlock_master(core, good_pw.as_ptr())) };
    assert_eq!(unlock_res["ok"], true, "{unlock_res}");
    assert_eq!(unlock_res["state"], "unlocked");
    assert!(unlock_res["item_count"].as_u64().unwrap() >= 2);

    // 7. list_items_json returns redacted items and supports keyword search, with ZERO secrets.
    let all_ptr = unsafe { km_core_list_items_json(core, ptr::null()) };
    let all_raw = unsafe { CStr::from_ptr(all_ptr) }
        .to_str()
        .unwrap()
        .to_owned();
    unsafe { km_string_free(all_ptr) };

    assert!(
        !all_raw.contains(synthetic_pass),
        "password plaintext leaked into list_items_json!"
    );
    assert!(
        !all_raw.contains("Beta-Secret-7742!"),
        "second password plaintext leaked into list_items_json!"
    );
    assert!(
        !all_raw.contains(synthetic_totp_secret),
        "TOTP secret leaked into list_items_json!"
    );
    assert!(
        !all_raw.contains(synthetic_note),
        "private note leaked into list_items_json!"
    );

    let all_json: Value = serde_json::from_str(&all_raw).unwrap();
    assert_eq!(all_json["ok"], true);
    let items = all_json["items"].as_array().unwrap();
    let portal = items
        .iter()
        .find(|item| item["id"] == portal_id.as_str())
        .expect("portal item should appear in redacted list");
    assert_eq!(portal["name"], "KagiMio Fixture Portal");
    assert_eq!(portal["username"], synthetic_user);
    assert_eq!(
        portal["uri_hosts"],
        serde_json::json!(["login.portal.example.invalid"])
    );
    assert_eq!(portal["favorite"], true);
    assert_eq!(portal["has_totp"], true);
    assert_eq!(portal["reprompt"], false);
    assert_eq!(portal["item_type"], "login");
    // Ensure only allow-listed keys exist on every redacted item.
    let allowed_keys = [
        "id",
        "name",
        "username",
        "uri_hosts",
        "folder_id",
        "favorite",
        "has_totp",
        "reprompt",
        "item_type",
    ];
    for item in items {
        for key in item.as_object().unwrap().keys() {
            assert!(
                allowed_keys.contains(&key.as_str()),
                "unexpected key {key} in redacted item"
            );
        }
    }

    // Keyword search by hostname / name filters accurately.
    let q_portal = CString::new("portal.example.invalid").unwrap();
    let filtered = unsafe { take_json(km_core_list_items_json(core, q_portal.as_ptr())) };
    assert_eq!(filtered["ok"], true);
    assert_eq!(filtered["items"].as_array().unwrap().len(), 1);
    assert_eq!(filtered["items"][0]["id"], portal_id.as_str());

    // 8. Single-shot secret extraction while unlocked returns username, password, and live TOTP code.
    let rc = unsafe {
        km_core_take_login_secret(
            core,
            c_portal_id.as_ptr(),
            &mut out_u,
            &mut out_p,
            &mut out_t,
            &mut out_e,
        )
    };
    assert_eq!(rc, 1, "expected success, err={:?}", unsafe {
        take_opt_string(out_e)
    });
    assert!(out_e.is_null());
    let u = unsafe { take_opt_string(out_u) }.unwrap();
    let p = unsafe { take_opt_string(out_p) }.unwrap();
    let t = unsafe { take_opt_string(out_t) }.unwrap();
    assert_eq!(u, synthetic_user);
    assert_eq!(p, synthetic_pass);
    assert_eq!(t.len(), 6, "TOTP code should be 6 digits, got {t:?}");
    assert!(t.chars().all(|c| c.is_ascii_digit()));
    assert_ne!(t, synthetic_totp_secret, "must return computed code, not raw seed");

    // 9. Pure offline idle check does not lock immediately while fresh.
    assert_eq!(unsafe { km_core_lock_if_idle(core) }, 0);

    // 10. Explicit lock wipes keys; subsequent take_login_secret MUST fail with NULL outputs.
    assert_eq!(unsafe { km_core_lock(core) }, 1);
    let after_lock = unsafe { take_json(km_core_state_json(core)) };
    assert_eq!(after_lock["state"], "locked");

    let rc = unsafe {
        km_core_take_login_secret(
            core,
            c_portal_id.as_ptr(),
            &mut out_u,
            &mut out_p,
            &mut out_t,
            &mut out_e,
        )
    };
    assert_eq!(rc, 0);
    assert!(out_u.is_null());
    assert!(out_p.is_null());
    assert!(out_t.is_null());
    let after_lock_err = unsafe { take_opt_string(out_e) }.unwrap();
    assert!(after_lock_err.starts_with("KM-LOCKED:"), "{after_lock_err}");

    // 11. Login over plain HTTP to remote documentation IP fails immediately offline with redacted error.
    let bad_url = CString::new("http://192.0.2.10").unwrap();
    let bad_email = CString::new("secret-user@example.invalid").unwrap();
    let bad_pw = CString::new("SuperSecretLoginPassword123!").unwrap();
    let login_res = unsafe {
        take_json(km_core_login_password(
            core,
            bad_url.as_ptr(),
            bad_email.as_ptr(),
            bad_pw.as_ptr(),
            ptr::null(),
        ))
    };
    assert_eq!(login_res["ok"], false);
    assert_eq!(login_res["error_code"], "KM-INSECURE-URL");
    let login_str = login_res.to_string();
    assert!(!login_str.contains("SuperSecretLoginPassword123!"));
    assert!(!login_str.contains("secret-user@example.invalid"));

    // 12. Clean shutdown and storage isolation verification.
    unsafe { km_core_free(core) };

    assert!(data_dir.join("account.json").exists());
    assert!(data_dir.join("vault.json").exists());
    assert!(data_dir.join("device-id").exists());
    // Ensure only the requested isolated subdirectory was created under temp.
    let top_entries: Vec<String> = std::fs::read_dir(temp.path())
        .unwrap()
        .map(|e| e.unwrap().file_name().to_string_lossy().into_owned())
        .collect();
    assert_eq!(top_entries, vec!["kagimio-isolated-profile"]);
    assert!(
        !top_entries
            .iter()
            .any(|name| name.to_ascii_lowercase().contains("nativewarden"))
    );
}
