//! Reading vault items, folders, collections, and item attachments.

use std::{
    fs,
    io::{self, Write},
    path::{Path, PathBuf},
};

use serde::{Deserialize, Serialize};
use zeroize::Zeroizing;

use super::{Core, Unlocked, attachments};
use crate::{
    api::Call,
    error::{Error, Result},
    model::{
        self, Cipher, CollectionView, DirectorySnapshot, FieldSelector, FolderView, Item, ItemKind,
        ItemQuery, ItemSummary, OrganizationView, UriMatch,
    },
    store::{iso_timestamp, unix_now},
};

/// Strictly redacted item metadata safe to pass across FFI and to UI list views.
///
/// Never includes passwords, TOTP secrets, notes, card numbers, custom fields, or SSH keys.
#[derive(Clone, Debug, PartialEq, Eq, Serialize, Deserialize)]
pub struct RedactedItemSummary {
    /// Server-assigned item ID.
    pub id: String,
    /// Item display name.
    pub name: String,
    /// Login username, if present.
    pub username: Option<String>,
    /// Deduplicated lowercased hostnames extracted from the item's URIs.
    pub uri_hosts: Vec<String>,
    /// Owning folder ID, if assigned.
    pub folder_id: Option<String>,
    /// Whether the item is marked as a favorite.
    pub favorite: bool,
    /// Whether the login has a TOTP authenticator configured (never the secret itself).
    pub has_totp: bool,
    /// Whether the item requires master password reprompt.
    pub reprompt: bool,
    /// Kind of item (`login`, `secure_note`, `card`, `identity`, `ssh_key`, `other`).
    pub item_type: ItemKind,
}

/// Rich, strictly redacted item metadata safe to pass across FFI and to desktop UI list views
/// (including Recycle Bin and Family Sharing filters).
///
/// Never includes passwords, TOTP secrets, CVVs, card numbers, notes, custom fields, or SSH keys.
#[derive(Clone, Debug, PartialEq, Eq, Serialize, Deserialize)]
pub struct VaultItemSummary {
    /// Server-assigned item ID.
    pub id: String,
    /// Item display name.
    pub name: String,
    /// Login username, if present.
    pub username: Option<String>,
    /// Deduplicated lowercased hostnames extracted from the item's URIs.
    pub uri_hosts: Vec<String>,
    /// Owning folder ID, if assigned.
    pub folder_id: Option<String>,
    /// Owning folder display name, if assigned.
    pub folder_name: Option<String>,
    /// Owning organization ID, if shared.
    pub organization_id: Option<String>,
    /// Owning organization display name, if shared.
    pub organization_name: Option<String>,
    /// IDs of organization collections containing this item.
    pub collection_ids: Vec<String>,
    /// Whether the current user can edit this item.
    pub can_edit: bool,
    /// Whether the current user can view passwords and sensitive secrets on this item.
    pub can_view_password: bool,
    /// Whether the item is marked as a favorite.
    pub favorite: bool,
    /// Whether the login has a TOTP authenticator configured (never the secret itself).
    pub has_totp: bool,
    /// Whether the item requires master password reprompt.
    pub reprompt: bool,
    /// Kind of item (`login`, `secure_note`, `card`, `identity`, `ssh_key`, `other`).
    pub item_type: ItemKind,
    /// Whether the item is in the trash (Recycle Bin).
    pub trashed: bool,
    /// Whether the item is shared via an organization or family collection.
    pub shared: bool,
    /// Last modification ISO-8601 UTC timestamp, if reported by the server.
    pub revision_date: Option<String>,
    /// Creation ISO-8601 UTC timestamp, if reported by the server.
    pub creation_date: Option<String>,
}

/// A login URI paired with its match rule inside [`ItemDetail`].
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct ItemDetailUri {
    /// URI string.
    pub uri: String,
    /// URI matching mode.
    pub match_mode: UriMatch,
}

/// Decrypted payment card fields inside [`ItemDetail`].
///
/// Deliberately omits `Debug` and `Clone`; every field is zeroized on drop.
pub struct ItemDetailCard {
    /// Cardholder name, if present.
    pub cardholder_name: Option<Zeroizing<String>>,
    /// Primary account number (PAN), if present.
    pub number: Option<Zeroizing<String>>,
    /// Expiration month (`"1"`–`"12"`), if present.
    pub exp_month: Option<Zeroizing<String>>,
    /// Expiration year, if present.
    pub exp_year: Option<Zeroizing<String>>,
    /// Card security code (CVV/CVC), if present.
    pub code: Option<Zeroizing<String>>,
    /// Card brand (e.g., `"Visa"`), if present.
    pub brand: Option<Zeroizing<String>>,
}

/// Single-item decrypted detail extracted on demand from an unlocked vault.
///
/// Deliberately omits `Debug` and `Clone`; secret fields are zeroized on drop.
pub struct ItemDetail {
    /// Server-assigned item ID.
    pub id: String,
    /// Kind of item.
    pub item_type: ItemKind,
    /// Item display name.
    pub name: String,
    /// Whether the item is marked as a favorite.
    pub favorite: bool,
    /// Whether the item is in the trash.
    pub trashed: bool,
    /// Whether the item belongs to a shared organization/family collection.
    pub shared: bool,
    /// Owning personal folder ID, if assigned.
    pub folder_id: Option<String>,
    /// Owning personal folder name, if assigned.
    pub folder_name: Option<String>,
    /// Owning organization ID, if shared.
    pub organization_id: Option<String>,
    /// Owning organization display name, if shared.
    pub organization_name: Option<String>,
    /// IDs of organization collections containing this item.
    pub collection_ids: Vec<String>,
    /// Whether the current user can edit this item.
    pub can_edit: bool,
    /// Whether the current user can view passwords and sensitive secrets on this item.
    pub can_view_password: bool,
    /// Decrypted item notes (also the body of a secure note).
    pub notes: Option<Zeroizing<String>>,
    /// Login username, if present.
    pub username: Option<Zeroizing<String>>,
    /// Login password, if present.
    pub password: Option<Zeroizing<String>>,
    /// Raw stored TOTP secret or `otpauth://` URI, if present.
    pub totp_uri: Option<Zeroizing<String>>,
    /// Computed current TOTP verification code, if configured and valid.
    pub totp_code: Option<Zeroizing<String>>,
    /// TOTP step period in seconds (typically 30), if configured and valid.
    pub totp_period: Option<u64>,
    /// Seconds remaining until the current TOTP code expires, if configured and valid.
    pub totp_remaining: Option<u64>,
    /// Associated login URIs with their match rules.
    pub uris: Vec<ItemDetailUri>,
    /// Payment card fields (present for card items).
    pub card: Option<ItemDetailCard>,
    /// Last modification ISO-8601 UTC timestamp, if reported by the server.
    pub revision_date: Option<String>,
    /// Creation ISO-8601 UTC timestamp, if reported by the server.
    pub creation_date: Option<String>,
}

/// Single-shot login credentials extracted from an unlocked vault.
///
/// Deliberately omits `Debug`, `Clone`, and `Serialize`; every field is zeroized on drop.
pub struct LoginSecret {
    /// Login username, if present.
    pub username: Option<Zeroizing<String>>,
    /// Login password, if present.
    pub password: Option<Zeroizing<String>>,
    /// Computed current TOTP code (never the raw TOTP seed), if configured and valid.
    pub totp_code: Option<Zeroizing<String>>,
}

/// Location and size of a downloaded attachment.
#[derive(Clone, Debug, PartialEq, Eq, Serialize, Deserialize)]
pub struct SavedAttachment {
    /// Original attachment filename in the vault.
    pub file_name: String,
    /// Destination path written on disk.
    pub path: String,
    /// Number of decrypted bytes written.
    pub bytes: u64,
}

impl Core {
    /// Returns the account's collections sorted by name without resetting the auto-lock timer.
    pub fn peek_collections(&self) -> Result<Vec<CollectionView>> {
        let state = self.state();
        let mut collections: Vec<CollectionView> = state
            .unlocked()?
            .directory
            .collections
            .values()
            .cloned()
            .collect();
        collections.sort_by_cached_key(|collection| {
            (
                collection.name.to_lowercase(),
                collection.name.clone(),
                collection.id.clone(),
            )
        });
        Ok(collections)
    }

    /// Returns summaries of all readable items without resetting the auto-lock timer.
    /// Used when redrawing the UI in response to background changes.
    pub fn peek_list(&self) -> Result<Vec<ItemSummary>> {
        Ok(self.state().unlocked()?.summaries.clone())
    }

    /// Returns the decrypted item with `id` without resetting the auto-lock timer.
    pub fn peek_item(&self, id: &str) -> Result<Item> {
        self.with_cipher(id, |cipher, unlocked| {
            cipher.item(&unlocked.keys, &unlocked.directory)
        })
    }

    /// Returns the account's folder names in alphabetical order without resetting the auto-lock
    /// timer.
    pub fn peek_folders(&self) -> Result<Vec<String>> {
        let state = self.state();
        let mut names: Vec<String> = state
            .unlocked()?
            .directory
            .folders
            .values()
            .cloned()
            .collect();
        names.sort_by(|a, b| a.to_lowercase().cmp(&b.to_lowercase()).then(a.cmp(b)));
        names.dedup();
        Ok(names)
    }

    /// Returns the account's folders, organizations, and shared collections sorted by name.
    pub fn directory_snapshot(&self) -> Result<DirectorySnapshot> {
        let mut state = self.state();
        state.used();
        let unlocked = state.unlocked()?;
        let mut folders: Vec<FolderView> = unlocked
            .directory
            .folders
            .iter()
            .map(|(id, name)| FolderView {
                id: id.clone(),
                name: name.clone(),
            })
            .collect();
        folders.sort_by_cached_key(|folder| {
            (
                folder.name.to_lowercase(),
                folder.name.clone(),
                folder.id.clone(),
            )
        });

        let mut organizations: Vec<OrganizationView> = unlocked
            .directory
            .organization_views
            .values()
            .cloned()
            .collect();
        organizations.sort_by_cached_key(|org| {
            (org.name.to_lowercase(), org.name.clone(), org.id.clone())
        });

        let mut collections: Vec<CollectionView> = unlocked
            .directory
            .collections
            .values()
            .cloned()
            .collect();
        collections.sort_by_cached_key(|collection| {
            (
                collection.name.to_lowercase(),
                collection.name.clone(),
                collection.id.clone(),
            )
        });

        Ok(DirectorySnapshot {
            folders,
            organizations,
            collections,
        })
    }

    /// Returns summaries of all readable items (including trashed items), sorted by name.
    pub fn list(&self) -> Result<Vec<ItemSummary>> {
        let mut state = self.state();
        state.used();
        let unlocked = state.unlocked()?;
        Ok(unlocked.summaries.clone())
    }

    /// Returns strictly redacted, non-trashed item summaries filtered by `query`.
    ///
    /// Matches case-insensitively against `name`, `username`, and extracted `uri_hosts`.
    /// Never decrypts passwords, TOTP secrets, or note bodies.
    pub fn list_redacted(&self, query: &str) -> Result<Vec<RedactedItemSummary>> {
        let mut state = self.state();
        state.used();
        let unlocked = state.unlocked()?;
        let vault = state.vault.as_ref();
        let needle = query.trim().to_lowercase();
        let mut out = Vec::new();
        for (index, summary) in unlocked.summaries.iter().enumerate() {
            if summary.trashed {
                continue;
            }
            let uri_hosts = extract_uri_hosts(&summary.uris);
            if !needle.is_empty() {
                let matched = summary.name.to_lowercase().contains(&needle)
                    || summary
                        .username
                        .as_deref()
                        .is_some_and(|u| u.to_lowercase().contains(&needle))
                    || uri_hosts.iter().any(|h| h.contains(&needle));
                if !matched {
                    continue;
                }
            }
            let cipher = vault.and_then(|v| v.ciphers.get(unlocked.sources[index]));
            let fill = unlocked.fills.get(index).and_then(Option::as_ref);
            out.push(RedactedItemSummary {
                id: summary.id.clone(),
                name: summary.name.clone(),
                username: summary.username.clone(),
                uri_hosts,
                folder_id: cipher.and_then(|c| c.folder_id.clone()),
                favorite: summary.favorite,
                has_totp: fill.is_some_and(|f| f.has_code),
                reprompt: cipher.is_some_and(|c| c.reprompt != 0)
                    || fill.is_some_and(|f| f.reprompt),
                item_type: summary.kind,
            });
        }
        Ok(out)
    }

    /// Returns rich, strictly redacted item summaries filtered by `query`, optionally including
    /// trashed items (`include_trashed`).
    ///
    /// Matches case-insensitively against `name`, `username`, and extracted `uri_hosts`.
    /// Never decrypts passwords, TOTP secrets, CVVs, card numbers, or note bodies.
    pub fn list_vault_redacted(
        &self,
        query: &str,
        include_trashed: bool,
    ) -> Result<Vec<VaultItemSummary>> {
        let mut state = self.state();
        state.used();
        let unlocked = state.unlocked()?;
        let vault = state.vault.as_ref();
        let needle = query.trim().to_lowercase();
        let mut out = Vec::new();
        for (index, summary) in unlocked.summaries.iter().enumerate() {
            if summary.trashed && !include_trashed {
                continue;
            }
            let uri_hosts = extract_uri_hosts(&summary.uris);
            if !needle.is_empty() {
                let matched = summary.name.to_lowercase().contains(&needle)
                    || summary
                        .username
                        .as_deref()
                        .is_some_and(|u| u.to_lowercase().contains(&needle))
                    || uri_hosts.iter().any(|h| h.contains(&needle));
                if !matched {
                    continue;
                }
            }
            let cipher = vault.and_then(|v| v.ciphers.get(unlocked.sources[index]));
            let fill = unlocked.fills.get(index).and_then(Option::as_ref);
            out.push(VaultItemSummary {
                id: summary.id.clone(),
                name: summary.name.clone(),
                username: summary.username.clone(),
                uri_hosts,
                folder_id: cipher.and_then(|c| c.folder_id.clone()),
                folder_name: summary.folder.clone(),
                organization_id: cipher.and_then(|c| c.organization_id.clone()),
                organization_name: summary.organization.clone(),
                collection_ids: summary.collection_ids.clone(),
                can_edit: cipher.is_some_and(|c| c.can_edit(&unlocked.directory)),
                can_view_password: cipher.is_some_and(|c| c.can_view_password(&unlocked.directory)),
                favorite: summary.favorite,
                has_totp: fill.is_some_and(|f| f.has_code),
                reprompt: cipher.is_some_and(|c| c.reprompt != 0)
                    || fill.is_some_and(|f| f.reprompt),
                item_type: summary.kind,
                trashed: summary.trashed,
                shared: cipher.is_some_and(|c| c.organization_id.is_some())
                    || summary.organization.is_some(),
                revision_date: cipher.and_then(|c| c.revision_date.clone()),
                creation_date: cipher.and_then(|c| c.creation_date.clone()),
            });
        }
        Ok(out)
    }

    /// Decrypts a single item by exact ID (active or trashed) into an [`ItemDetail`] with
    /// zeroizing secret buffers and live TOTP metadata.
    ///
    /// Fails with [`Error::Locked`] or [`Error::NotLoggedIn`] unless the vault is unlocked.
    pub fn take_item_detail(&self, item_id: &str) -> Result<ItemDetail> {
        let item_id = item_id.trim();
        if item_id.is_empty() {
            return Err(Error::InvalidInput("item ID cannot be empty".into()));
        }
        let mut state = self.state();
        state.used();
        let unlocked = state.unlocked()?;
        let cipher = state
            .vault
            .as_ref()
            .and_then(|vault| {
                vault
                    .ciphers
                    .iter()
                    .find(|cipher| cipher.id.eq_ignore_ascii_case(item_id))
            })
            .ok_or_else(|| Error::NotFound(item_id.to_owned()))?;
        let item = cipher.item(&unlocked.keys, &unlocked.directory)?;
        let shared = cipher.organization_id.is_some() || item.organization.is_some();
        let can_edit = cipher.can_edit(&unlocked.directory);
        let can_view_password = cipher.can_view_password(&unlocked.directory);
        let collection_ids: Vec<String> = cipher
            .collection_ids
            .iter()
            .filter(|id| unlocked.directory.collections.contains_key(*id))
            .cloned()
            .collect();
        let revision_date = cipher
            .revision_date
            .clone()
            .or_else(|| item.revised.map(iso_timestamp));
        let creation_date = cipher
            .creation_date
            .clone()
            .or_else(|| item.created.map(iso_timestamp));

        let (username, password, totp_uri, totp_code, totp_period, totp_remaining, uris) =
            match item.login {
                Some(login) => {
                    let (password, totp_uri, code, period, remaining) = if can_view_password {
                        let (code, period, remaining) = match login.totp.as_deref() {
                            Some(secret) => {
                                let now = unix_now();
                                (
                                    crate::totp::code(secret, now).ok().map(Zeroizing::new),
                                    crate::totp::period(secret).ok(),
                                    crate::totp::seconds_left(secret, now).ok(),
                                )
                            }
                            None => (None, None, None),
                        };
                        (
                            login.password.map(Zeroizing::new),
                            login.totp.map(Zeroizing::new),
                            code,
                            period,
                            remaining,
                        )
                    } else {
                        (None, None, None, None, None)
                    };
                    let uris = login
                        .uris
                        .into_iter()
                        .enumerate()
                        .map(|(i, uri)| ItemDetailUri {
                            uri,
                            match_mode: login.uri_matches.get(i).copied().unwrap_or_default(),
                        })
                        .collect();
                    (
                        login.username.map(Zeroizing::new),
                        password,
                        totp_uri,
                        code,
                        period,
                        remaining,
                        uris,
                    )
                }
                None => (None, None, None, None, None, None, Vec::new()),
            };

        let card = item.card.map(|c| ItemDetailCard {
            cardholder_name: c.cardholder_name.map(Zeroizing::new),
            number: can_view_password
                .then_some(c.number)
                .flatten()
                .map(Zeroizing::new),
            exp_month: c.exp_month.map(Zeroizing::new),
            exp_year: c.exp_year.map(Zeroizing::new),
            code: can_view_password
                .then_some(c.code)
                .flatten()
                .map(Zeroizing::new),
            brand: c.brand.map(Zeroizing::new),
        });

        Ok(ItemDetail {
            id: item.id,
            item_type: item.kind,
            name: item.name,
            favorite: item.favorite,
            trashed: item.trashed,
            shared,
            folder_id: cipher.folder_id.clone(),
            folder_name: item.folder,
            organization_id: cipher.organization_id.clone(),
            organization_name: item.organization,
            collection_ids,
            can_edit,
            can_view_password,
            notes: item.notes.map(Zeroizing::new),
            username,
            password,
            totp_uri,
            totp_code,
            totp_period,
            totp_remaining,
            uris,
            card,
            revision_date,
            creation_date,
        })
    }

    /// Extracts a single login item's username, password, and computed current TOTP code.
    ///
    /// Fails with [`Error::Locked`] or [`Error::NotLoggedIn`] unless the vault is unlocked.
    /// All returned strings are wrapped in [`Zeroizing`] so memory is wiped on drop.
    pub fn take_login_secret(&self, item_id: &str) -> Result<LoginSecret> {
        let item_id = item_id.trim();
        if item_id.is_empty() {
            return Err(Error::InvalidInput("item ID cannot be empty".into()));
        }
        let mut state = self.state();
        state.used();
        let unlocked = state.unlocked()?;
        let cipher = state
            .vault
            .as_ref()
            .and_then(|vault| {
                vault
                    .ciphers
                    .iter()
                    .find(|cipher| cipher.id.eq_ignore_ascii_case(item_id))
            })
            .ok_or_else(|| Error::NotFound(item_id.to_owned()))?;
        let can_view_password = cipher.can_view_password(&unlocked.directory);
        let (username, mut password, mut raw_totp) = cipher.login_secret(&unlocked.keys)?;
        if !can_view_password {
            password = None;
            raw_totp = None;
        }
        let totp_code = match raw_totp {
            Some(secret) => crate::totp::code(&secret, unix_now())
                .ok()
                .map(Zeroizing::new),
            None => None,
        };
        Ok(LoginSecret {
            username,
            password,
            totp_code,
        })
    }

    /// Returns item summaries sorted by name, excluding trashed items unless `trash` is true.
    /// When `address` is provided, filters to logins that match that URL under autofill rules.
    pub fn list_matching(&self, trash: bool, address: Option<&str>) -> Result<Vec<ItemSummary>> {
        let offered = match address {
            Some(address) => {
                Some(self.fill_candidates(&[crate::FillTarget::Url(address.to_owned())], "")?)
            }
            None => None,
        };
        Ok(self
            .list()?
            .into_iter()
            .filter(|item| trash || !item.trashed)
            .filter(|item| {
                offered
                    .as_ref()
                    .is_none_or(|offered| offered.iter().any(|login| login.id == item.id))
            })
            .collect())
    }

    /// Resolves `query` to a single item and decrypts it. See [`ItemQuery`].
    pub fn get(&self, query: &ItemQuery) -> Result<Item> {
        let mut state = self.state();
        state.used();
        let unlocked = state.unlocked()?;
        let index = model::resolve(query, &unlocked.summaries)?;
        let vault = state.vault.as_ref().ok_or(Error::Locked)?;
        vault.ciphers[unlocked.sources[index]].item(&unlocked.keys, &unlocked.directory)
    }

    /// Resolves `query` and extracts a single field value.
    ///
    /// Prefer this when only one secret is needed so the rest of the item stays inside the core.
    /// TOTP codes are computed for the current time.
    pub fn get_field(&self, query: &ItemQuery, field: &FieldSelector) -> Result<String> {
        self.get(query)?.field(field, unix_now())
    }

    /// Downloads an attachment, decrypts it, and writes it to disk with owner-only permissions.
    ///
    /// `which` matches the attachment ID or exact filename. When `destination` is a directory,
    /// saves under the sanitized basename of the attachment filename so path-traversal names
    /// like `../x` cannot escape the directory. Refuses to overwrite existing files unless
    /// `overwrite` is true.
    pub async fn save_attachment(
        &self,
        query: &ItemQuery,
        which: &str,
        destination: &Path,
        overwrite: bool,
    ) -> Result<SavedAttachment> {
        let _network = self.network.lock().await;
        let api = self.api(self.account()?.server)?;
        let item_id = self.id_of(query)?;
        let attachment_id = self.with_cipher(&item_id, |cipher, unlocked| {
            Ok(cipher.attachment(which, &unlocked.keys)?.1.id)
        })?;

        let location = self
            .authorized(&api, Call::Attachment(&item_id, &attachment_id))
            .await?;
        let url = location
            .get("url")
            .and_then(|url| url.as_str())
            .ok_or_else(|| {
                Error::Server("server response missing attachment download URL".into())
            })?;
        // Allow headroom above MAX_ATTACHMENT_BYTES for encryption padding and MAC overhead.
        let most = attachments::MAX_ATTACHMENT_BYTES + 1024 * 1024;
        let encrypted = api.download(url, most).await?;

        let (file_name, contents) = self.with_cipher(&item_id, |cipher, unlocked| {
            let keys = &unlocked.keys;
            let (attachment, view) = cipher.attachment(&attachment_id, keys)?;
            let contents = cipher
                .crypto(keys)?
                .decrypt_file(attachment.key.as_deref(), &encrypted)?;
            Ok((view.file_name, contents))
        })?;

        let path = if destination.is_dir() {
            file_in(destination, &file_name, cfg!(windows)).ok_or_else(|| {
                Error::InvalidInput(format!(
                    "attachment filename \"{file_name}\" cannot be saved safely; specify a \
                     destination file path"
                ))
            })?
        } else {
            destination.to_owned()
        };
        let mut options = fs::OpenOptions::new();
        options.write(true);
        if overwrite {
            options.create(true).truncate(true);
        } else {
            options.create_new(true);
        }
        #[cfg(unix)]
        {
            use std::os::unix::fs::OpenOptionsExt;
            options.mode(0o600);
        }
        // A sandboxed copy can only save where the user picked in the app.
        let refused = |error: &io::Error| {
            super::file_refused(
                &path,
                error,
                self.sandboxed(),
                true,
                "save the attachment from the app instead",
            )
        };
        let mut file = options.open(&path).map_err(|error| match error.kind() {
            io::ErrorKind::AlreadyExists => {
                Error::InvalidInput(format!("{} already exists", path.display()))
            }
            _ => refused(&error).unwrap_or_else(|| {
                Error::Storage(format!("cannot write {}: {error}", path.display()))
            }),
        })?;
        file.write_all(&contents)
            .and_then(|()| file.sync_all())
            .map_err(|error| {
                refused(&error).unwrap_or_else(|| {
                    Error::Storage(format!("cannot write {}: {error}", path.display()))
                })
            })?;
        Ok(SavedAttachment {
            file_name,
            path: path.display().to_string(),
            bytes: contents.len() as u64,
        })
    }

    /// Runs `action` on the encrypted cipher matching `id` while the vault is unlocked.
    pub(super) fn with_cipher<T>(
        &self,
        id: &str,
        action: impl FnOnce(&Cipher, &Unlocked) -> Result<T>,
    ) -> Result<T> {
        let state = self.state();
        let unlocked = state.unlocked()?;
        let cipher = state
            .vault
            .as_ref()
            .and_then(|vault| vault.ciphers.iter().find(|cipher| cipher.id == id))
            .ok_or_else(|| Error::NotFound(id.to_owned()))?;
        action(cipher, unlocked)
    }

    /// Resolves `query` to its unique item ID.
    pub(super) fn id_of(&self, query: &ItemQuery) -> Result<String> {
        let mut state = self.state();
        state.used();
        let unlocked = state.unlocked()?;
        let index = model::resolve(query, &unlocked.summaries)?;
        Ok(unlocked.summaries[index].id.clone())
    }

    /// Returns the summary of the item with `id` from the local vault cache.
    pub(super) fn summary_of(&self, id: &str) -> Result<ItemSummary> {
        let state = self.state();
        state
            .unlocked()?
            .summaries
            .iter()
            .find(|summary| summary.id == id)
            .cloned()
            .ok_or_else(|| Error::NotFound(id.to_owned()))
    }
}

/// Extracts deduplicated lowercased hostnames from login URIs without paths, queries, or
/// embedded credentials.
fn extract_uri_hosts(uris: &[String]) -> Vec<String> {
    let mut hosts = Vec::new();
    for raw in uris {
        let trimmed = raw.trim();
        if trimmed.is_empty() {
            continue;
        }
        let parsed = url::Url::parse(trimmed)
            .ok()
            .or_else(|| {
                (!trimmed.contains("://"))
                    .then(|| url::Url::parse(&format!("https://{trimmed}")).ok())
                    .flatten()
            });
        if let Some(host) = parsed
            .as_ref()
            .and_then(|u| u.host_str())
            .map(str::to_ascii_lowercase)
            .filter(|h| !h.is_empty())
            && !hosts.contains(&host)
        {
            hosts.push(host);
        }
    }
    hosts
}

/// Resolves a safe destination path inside `directory` for an untrusted attachment filename.
///
/// Extracts only the final path component (after any `/` or `\`) and rejects empty names, `.`,
/// and `..`. On Windows, also rejects drive prefixes/ADS (`:`), reserved device names (`CON`,
/// `NUL`, `COM1`, etc.), and trailing dots or spaces that Windows silently strips.
fn file_in(directory: &Path, name: &str, on_windows: bool) -> Option<PathBuf> {
    let name = file_name_in(name, on_windows)?;
    let path = directory.join(name);
    // Double-check that the resolved path remains directly inside `directory`.
    (path.parent() == Some(directory)).then_some(path)
}

/// Sanitizes an untrusted attachment filename into a safe standalone filename for saving.
///
/// Keeps only the last path component (after `/` or `\`) and rejects traversal segments or
/// Windows-invalid names. Returns `None` if no safe filename can be derived, in which case the
/// caller should supply a fallback name.
pub fn save_name(attached_as: &str) -> Option<&str> {
    file_name_in(attached_as, cfg!(windows))
}

fn file_name_in(name: &str, on_windows: bool) -> Option<&str> {
    let name = name.rsplit(['/', '\\']).next()?;
    if name.is_empty() || name == "." || name == ".." {
        return None;
    }
    if on_windows {
        let stem = name
            .split('.')
            .next()
            .unwrap_or_default()
            .trim_end()
            .to_ascii_uppercase();
        let numbered = |prefix: &str| {
            stem.strip_prefix(prefix)
                .is_some_and(|rest| rest.len() == 1 && rest.bytes().all(|it| it.is_ascii_digit()))
        };
        let is_device = matches!(
            stem.as_str(),
            "CON" | "PRN" | "AUX" | "NUL" | "CONIN$" | "CONOUT$"
        ) || numbered("COM")
            || numbered("LPT");
        if is_device || name.contains(':') || name.ends_with(['.', ' ']) {
            return None;
        }
    }
    Some(name)
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn the_name_to_save_a_file_under_is_the_part_of_its_name_that_is_one() {
        assert_eq!(save_name("statement.pdf"), Some("statement.pdf"));
        // Attachment names may contain path separators of either style.
        assert_eq!(save_name("../../etc/passwd"), Some("passwd"));
        assert_eq!(
            save_name("C:\\Users\\someone\\codes.txt"),
            Some("codes.txt")
        );
        // Empty or traversal-only names return None so callers fall back to a default name.
        for hollow in ["", "/", "a/..", "folder/."] {
            assert_eq!(save_name(hollow), None, "{hollow}");
        }
    }

    #[test]
    fn an_attached_file_is_saved_in_the_folder_that_was_chosen_under_a_name_that_is_one() {
        let folder = Path::new("/home/me/Downloads");
        let saved = |name: &str, on_windows: bool| file_in(folder, name, on_windows);
        for on_windows in [false, true] {
            assert_eq!(
                saved("report.pdf", on_windows),
                Some(folder.join("report.pdf"))
            );
            // Strip directory prefixes using either slash style.
            assert_eq!(
                saved("../../etc/passwd", on_windows),
                Some(folder.join("passwd"))
            );
            assert_eq!(
                saved("C:\\Users\\me\\x.txt", on_windows),
                Some(folder.join("x.txt"))
            );
            for nothing in ["", ".", "..", "dir/", "a/.."] {
                assert_eq!(saved(nothing, on_windows), None, "{nothing:?}");
            }
        }
        // Reject Windows drive-relative paths, alternate data streams, reserved device names,
        // and trailing dots or spaces.
        for name in [
            "C:evil.cmd",
            "report.pdf:hidden",
            "NUL",
            "nul.txt",
            "CON",
            "com1",
            "LPT9.log",
            "aux .txt",
            "report.",
            "report ",
        ] {
            assert_eq!(saved(name, true), None, "{name:?}");
            // These are ordinary filenames on POSIX systems (on Windows itself, drive prefixes
            // are still caught by the parent-directory check).
            if !cfg!(windows) {
                assert!(
                    saved(name, false).is_some(),
                    "{name:?} is a valid filename on non-Windows platforms"
                );
            }
        }
        // Valid names that merely resemble reserved Windows device names are allowed.
        for name in ["COM10", "console.txt", "null", "LPT", "nul2.txt"] {
            assert_eq!(saved(name, true), Some(folder.join(name)), "{name:?}");
        }
    }
}
