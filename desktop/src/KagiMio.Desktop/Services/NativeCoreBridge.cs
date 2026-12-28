using System.Buffers.Text;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using KagiMio.Desktop.Models;

namespace KagiMio.Desktop.Services;

public sealed class NativeCoreException : Exception
{
    public NativeCoreException(string errorCode, string message)
        : base(message)
    {
        ErrorCode = errorCode;
    }

    public string ErrorCode { get; }
}

/// <summary>
/// Deterministic SafeHandle wrapper for opaque <c>*mut KmCore</c>.
/// </summary>
public sealed class KmCoreHandle : SafeHandle
{
    public KmCoreHandle()
        : base(IntPtr.Zero, ownsHandle: true)
    {
    }

    internal KmCoreHandle(IntPtr existingHandle)
        : base(IntPtr.Zero, ownsHandle: true)
    {
        SetHandle(existingHandle);
    }

    public override bool IsInvalid => handle == IntPtr.Zero;

    protected override bool ReleaseHandle()
    {
        if (handle != IntPtr.Zero)
        {
            NativeCoreMethods.km_core_free(handle);
            handle = IntPtr.Zero;
        }

        return true;
    }
}

internal static class NativeCoreMethods
{
    private const string LibraryName = "kagimio_core";

    // Core 12 original exports
    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    internal static extern IntPtr km_core_version();

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    internal static extern IntPtr km_core_new(byte[]? data_dir, out IntPtr out_err);

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    internal static extern void km_core_free(IntPtr core);

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    internal static extern void km_string_free(IntPtr s);

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    internal static extern IntPtr km_core_state_json(KmCoreHandle core);

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    internal static extern int km_core_lock(KmCoreHandle core);

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    internal static extern int km_core_lock_if_idle(KmCoreHandle core);

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    internal static extern IntPtr km_core_login_password(
        KmCoreHandle core,
        byte[] server_url,
        byte[] email,
        byte[] password,
        byte[]? two_factor_code);

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    internal static extern IntPtr km_core_login_password_ex(
        KmCoreHandle core,
        byte[] server_url,
        byte[] email,
        byte[] password,
        byte[]? two_factor_code,
        byte[]? kdf_json);

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    internal static extern IntPtr km_core_unlock_master(KmCoreHandle core, byte[] password);

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    internal static extern IntPtr km_core_sync_readonly(KmCoreHandle core);

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    internal static extern IntPtr km_core_list_items_json(KmCoreHandle core, byte[]? query);

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    internal static extern int km_core_take_login_secret(
        KmCoreHandle core,
        byte[] item_id,
        out IntPtr out_username,
        out IntPtr out_password,
        out IntPtr out_totp,
        out IntPtr out_err);

    // 16 Production C ABI extensions (Session/Auth, Device Unlock, Rich Listing, Detail, Vault CRUD)
    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    internal static extern IntPtr km_core_logout(KmCoreHandle core);

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    internal static extern IntPtr km_core_request_email_code(
        KmCoreHandle core,
        byte[] server_url,
        byte[] email,
        byte[] password);

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    internal static extern IntPtr km_core_request_email_code_ex(
        KmCoreHandle core,
        byte[] server_url,
        byte[] email,
        byte[] password,
        byte[]? kdf_json);

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    internal static extern IntPtr km_core_prelogin_info_json(
        KmCoreHandle core,
        byte[] server_url,
        byte[] email);

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    internal static extern IntPtr km_core_set_auto_lock_minutes(KmCoreHandle core, uint minutes);

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    internal static extern int km_core_has_device_unlock(KmCoreHandle core);

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    internal static extern IntPtr km_core_device_unlock_handle(KmCoreHandle core);

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    internal static extern IntPtr km_core_enable_device_unlock(
        KmCoreHandle core,
        byte[] secret_b64,
        byte[] handle_b64,
        byte[] password);

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    internal static extern IntPtr km_core_unlock_with_device(KmCoreHandle core, byte[] secret_b64);

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    internal static extern IntPtr km_core_disable_device_unlock(KmCoreHandle core);

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    internal static extern IntPtr km_core_list_vault_items_json(
        KmCoreHandle core,
        byte[]? query,
        int include_trashed);

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    internal static extern IntPtr km_core_get_item_detail_json(KmCoreHandle core, byte[] item_id);

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    internal static extern IntPtr km_core_create_item_json(KmCoreHandle core, byte[] item_json);

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    internal static extern IntPtr km_core_update_item_json(
        KmCoreHandle core,
        byte[] item_id,
        byte[] patch_json);

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    internal static extern IntPtr km_core_set_favorite(
        KmCoreHandle core,
        byte[] item_id,
        int favorite);

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    internal static extern IntPtr km_core_trash_item(KmCoreHandle core, byte[] item_id);

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    internal static extern IntPtr km_core_restore_item(KmCoreHandle core, byte[] item_id);

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    internal static extern IntPtr km_core_delete_item(KmCoreHandle core, byte[] item_id);

    // 13 Directory, Organization, Shared Collection, Cross-Space Transfer & Collection Permission exports
    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    internal static extern IntPtr km_core_get_directory_json(KmCoreHandle handle);

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    internal static extern IntPtr km_core_create_folder_json(KmCoreHandle handle, byte[] payload_json);

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    internal static extern IntPtr km_core_rename_folder_json(KmCoreHandle handle, byte[] payload_json);

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    internal static extern IntPtr km_core_delete_folder_json(KmCoreHandle handle, byte[] folder_id);

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    internal static extern IntPtr km_core_move_items_to_folder_json(KmCoreHandle handle, byte[] payload_json);

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    internal static extern IntPtr km_core_update_item_collections_json(KmCoreHandle handle, byte[] payload_json);

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    internal static extern IntPtr km_core_share_items_json(KmCoreHandle handle, byte[] payload_json);

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    internal static extern IntPtr km_core_clone_items_to_personal_json(KmCoreHandle handle, byte[] payload_json);

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    internal static extern IntPtr km_core_list_org_users_json(KmCoreHandle handle, byte[] organization_id);

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    internal static extern IntPtr km_core_get_collection_details_json(
        KmCoreHandle handle,
        byte[] organization_id,
        byte[] collection_id);

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    internal static extern IntPtr km_core_create_collection_json(KmCoreHandle handle, byte[] payload_json);

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    internal static extern IntPtr km_core_update_collection_json(KmCoreHandle handle, byte[] payload_json);

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    internal static extern IntPtr km_core_delete_collection_json(
        KmCoreHandle handle,
        byte[] organization_id,
        byte[] collection_id);
}

/// <summary>
/// Memory-safe P/Invoke bridge to all 44 exports of Rust <c>kagimio_core.dll</c>.
/// </summary>
public sealed class NativeCoreBridge : IDisposable
{
    public const string DataDirectoryEnvironmentVariable = "KAGIMIO_DATA_DIR";

    private readonly object _syncLock = new();
    private readonly KmCoreHandle _handle;
    private bool _disposed;

    public NativeCoreBridge()
        : this(ResolveDefaultDataDirectory())
    {
    }

    public NativeCoreBridge(string? dataDirectory)
    {
        DataDirectory = dataDirectory ?? string.Empty;

        byte[]? dirBytes = dataDirectory is null ? null : EncodeUtf8NullTerminated(dataDirectory);
        IntPtr errPtr = IntPtr.Zero;
        IntPtr rawHandle = IntPtr.Zero;
        try
        {
            rawHandle = NativeCoreMethods.km_core_new(dirBytes, out errPtr);
            if (rawHandle == IntPtr.Zero)
            {
                var errorText = TakeRustStringAndFree(ref errPtr) ?? "KM-CORE-INIT: failed to open core";
                var (code, message) = SplitErrorCode(errorText);
                throw new NativeCoreException(code, message);
            }

            _handle = new KmCoreHandle(rawHandle);
            rawHandle = IntPtr.Zero;
        }
        finally
        {
            if (errPtr != IntPtr.Zero)
            {
                NativeCoreMethods.km_string_free(errPtr);
            }

            if (rawHandle != IntPtr.Zero)
            {
                NativeCoreMethods.km_core_free(rawHandle);
            }
        }
    }

    public string DataDirectory { get; }

    public string Version => GetCoreVersion();

    public static string ResolveDefaultDataDirectory()
    {
        var envOverride = Environment.GetEnvironmentVariable(DataDirectoryEnvironmentVariable);
        if (!string.IsNullOrWhiteSpace(envOverride))
        {
            return envOverride.Trim();
        }

        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrWhiteSpace(localAppData))
        {
            localAppData = AppContext.BaseDirectory;
        }

        return Path.Combine(localAppData, "KagiMio", "desktop-data");
    }

    /// <summary>
    /// Reads the static read-only version string from <c>km_core_version()</c>.
    /// Must NEVER be passed to <c>km_string_free</c>.
    /// </summary>
    public static string GetCoreVersion()
    {
        var ptr = NativeCoreMethods.km_core_version();
        return ptr == IntPtr.Zero ? string.Empty : (Marshal.PtrToStringUTF8(ptr) ?? string.Empty);
    }

    public CoreStateSnapshot GetState()
    {
        lock (_syncLock)
        {
            ThrowIfDisposed();
            var ptr = NativeCoreMethods.km_core_state_json(_handle);
            var json = TakeRustStringAndFree(ref ptr);
            return ParseStateSnapshot(json);
        }
    }

    public bool Lock()
    {
        lock (_syncLock)
        {
            ThrowIfDisposed();
            return NativeCoreMethods.km_core_lock(_handle) == 1;
        }
    }

    public bool LockIfIdle()
    {
        lock (_syncLock)
        {
            ThrowIfDisposed();
            return NativeCoreMethods.km_core_lock_if_idle(_handle) == 1;
        }
    }

    public Task<CoreOperationResult> LoginPasswordAsync(
        string serverUrl,
        string email,
        string password,
        string? twoFactorCode = null,
        KdfLoginConfig? kdfConfig = null,
        CancellationToken cancellationToken = default)
    {
        var passwordChars = (password ?? string.Empty).ToCharArray();
        return LoginPasswordInternalAsync(serverUrl, email, passwordChars, clearCharsAfterUse: true, twoFactorCode, kdfConfig, cancellationToken);
    }

    public Task<CoreOperationResult> LoginPasswordAsync(
        string serverUrl,
        string email,
        char[] password,
        string? twoFactorCode = null,
        KdfLoginConfig? kdfConfig = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(password);
        return LoginPasswordInternalAsync(serverUrl, email, password, clearCharsAfterUse: false, twoFactorCode, kdfConfig, cancellationToken);
    }

    private Task<CoreOperationResult> LoginPasswordInternalAsync(
        string serverUrl,
        string email,
        char[] password,
        bool clearCharsAfterUse,
        string? twoFactorCode,
        KdfLoginConfig? kdfConfig,
        CancellationToken cancellationToken)
    {
        return Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            byte[] serverBytes = EncodeUtf8NullTerminated(serverUrl ?? string.Empty);
            byte[] emailBytes = EncodeUtf8NullTerminated(email ?? string.Empty);
            byte[] passwordBytes = EncodeUtf8NullTerminated(password);
            byte[]? twoFactorBytes = string.IsNullOrWhiteSpace(twoFactorCode)
                ? null
                : EncodeUtf8NullTerminated(twoFactorCode);
            string? kdfJson = kdfConfig?.ToKdfJson();
            byte[]? kdfBytes = string.IsNullOrWhiteSpace(kdfJson)
                ? null
                : EncodeUtf8NullTerminated(kdfJson);

            try
            {
                lock (_syncLock)
                {
                    ThrowIfDisposed();
                    var ptr = NativeCoreMethods.km_core_login_password_ex(
                        _handle,
                        serverBytes,
                        emailBytes,
                        passwordBytes,
                        twoFactorBytes,
                        kdfBytes);
                    var json = TakeRustStringAndFree(ref ptr);
                    return ParseOperationResult(json);
                }
            }
            finally
            {
                ZeroizeBytes(passwordBytes);
                ZeroizeBytes(twoFactorBytes);

                if (clearCharsAfterUse)
                {
                    ZeroizeChars(password);
                }
            }
        }, cancellationToken);
    }

    public Task<CoreOperationResult> UnlockMasterAsync(
        string password,
        CancellationToken cancellationToken = default)
    {
        var passwordChars = (password ?? string.Empty).ToCharArray();
        return UnlockMasterInternalAsync(passwordChars, clearCharsAfterUse: true, cancellationToken);
    }

    public Task<CoreOperationResult> UnlockMasterAsync(
        char[] password,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(password);
        return UnlockMasterInternalAsync(password, clearCharsAfterUse: false, cancellationToken);
    }

    private Task<CoreOperationResult> UnlockMasterInternalAsync(
        char[] password,
        bool clearCharsAfterUse,
        CancellationToken cancellationToken)
    {
        return Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            byte[] passwordBytes = EncodeUtf8NullTerminated(password);
            try
            {
                lock (_syncLock)
                {
                    ThrowIfDisposed();
                    var ptr = NativeCoreMethods.km_core_unlock_master(_handle, passwordBytes);
                    var json = TakeRustStringAndFree(ref ptr);
                    return ParseOperationResult(json);
                }
            }
            finally
            {
                ZeroizeBytes(passwordBytes);
                if (clearCharsAfterUse)
                {
                    ZeroizeChars(password);
                }
            }
        }, cancellationToken);
    }

    public Task<CoreOperationResult> SyncReadonlyAsync(CancellationToken cancellationToken = default)
    {
        return Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            lock (_syncLock)
            {
                ThrowIfDisposed();
                var ptr = NativeCoreMethods.km_core_sync_readonly(_handle);
                var json = TakeRustStringAndFree(ref ptr);
                return ParseOperationResult(json);
            }
        }, cancellationToken);
    }

    public RedactedItemListResult ListItems(string? query = null)
    {
        byte[]? queryBytes = string.IsNullOrWhiteSpace(query)
            ? null
            : EncodeUtf8NullTerminated(query);

        lock (_syncLock)
        {
            ThrowIfDisposed();
            var ptr = NativeCoreMethods.km_core_list_items_json(_handle, queryBytes);
            var json = TakeRustStringAndFree(ref ptr);
            return ParseItemListResult(json);
        }
    }

    public LoginSecretResult TakeLoginSecret(string itemId)
    {
        byte[] itemIdBytes = EncodeUtf8NullTerminated(itemId ?? string.Empty);

        lock (_syncLock)
        {
            ThrowIfDisposed();
            IntPtr outUsername = IntPtr.Zero;
            IntPtr outPassword = IntPtr.Zero;
            IntPtr outTotp = IntPtr.Zero;
            IntPtr outErr = IntPtr.Zero;
            try
            {
                int rc = NativeCoreMethods.km_core_take_login_secret(
                    _handle,
                    itemIdBytes,
                    out outUsername,
                    out outPassword,
                    out outTotp,
                    out outErr);

                if (rc != 1)
                {
                    var errorText = TakeRustStringAndFree(ref outErr) ?? "KM-SECRET-FAILED: failed to read login secret";
                    var (code, message) = SplitErrorCode(errorText);
                    return new LoginSecretResult(false, null, code, message);
                }

                char[]? usernameChars = TakeRustSecretCharsAndFree(ref outUsername);
                char[]? passwordChars = TakeRustSecretCharsAndFree(ref outPassword);
                char[]? totpChars = TakeRustSecretCharsAndFree(ref outTotp);
                var lease = new LoginSecretLease(usernameChars, passwordChars, totpChars);
                return new LoginSecretResult(true, lease, null, null);
            }
            finally
            {
                FreeIfNonZero(ref outUsername);
                FreeIfNonZero(ref outPassword);
                FreeIfNonZero(ref outTotp);
                FreeIfNonZero(ref outErr);
            }
        }
    }

    // =========================================================================
    // Session & Auth Extensions
    // =========================================================================

    public Task<CoreOperationResult> LogoutAsync(CancellationToken cancellationToken = default)
    {
        return Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            lock (_syncLock)
            {
                ThrowIfDisposed();
                var ptr = NativeCoreMethods.km_core_logout(_handle);
                var json = TakeRustStringAndFree(ref ptr);
                return ParseOperationResult(json);
            }
        }, cancellationToken);
    }

    public Task<CoreOperationResult> RequestEmailCodeAsync(
        string serverUrl,
        string email,
        string password,
        KdfLoginConfig? kdfConfig = null,
        CancellationToken cancellationToken = default)
    {
        var passwordChars = (password ?? string.Empty).ToCharArray();
        return Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            byte[] serverBytes = EncodeUtf8NullTerminated(serverUrl ?? string.Empty);
            byte[] emailBytes = EncodeUtf8NullTerminated(email ?? string.Empty);
            byte[] passwordBytes = EncodeUtf8NullTerminated(passwordChars);
            string? kdfJson = kdfConfig?.ToKdfJson();
            byte[]? kdfBytes = string.IsNullOrWhiteSpace(kdfJson)
                ? null
                : EncodeUtf8NullTerminated(kdfJson);
            try
            {
                lock (_syncLock)
                {
                    ThrowIfDisposed();
                    var ptr = NativeCoreMethods.km_core_request_email_code_ex(
                        _handle,
                        serverBytes,
                        emailBytes,
                        passwordBytes,
                        kdfBytes);
                    var json = TakeRustStringAndFree(ref ptr);
                    return ParseOperationResult(json);
                }
            }
            finally
            {
                ZeroizeBytes(passwordBytes);
                ZeroizeChars(passwordChars);
            }
        }, cancellationToken);
    }

    public Task<PreloginInfoResult> GetPreloginInfoAsync(
        string serverUrl,
        string email,
        CancellationToken cancellationToken = default)
    {
        return Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            byte[] serverBytes = EncodeUtf8NullTerminated(serverUrl ?? string.Empty);
            byte[] emailBytes = EncodeUtf8NullTerminated(email ?? string.Empty);
            lock (_syncLock)
            {
                ThrowIfDisposed();
                var ptr = NativeCoreMethods.km_core_prelogin_info_json(
                    _handle,
                    serverBytes,
                    emailBytes);
                var json = TakeRustStringAndFree(ref ptr);
                return ParsePreloginInfoResult(json);
            }
        }, cancellationToken);
    }

    public CoreOperationResult SetAutoLockMinutes(uint minutes)
    {
        lock (_syncLock)
        {
            ThrowIfDisposed();
            var ptr = NativeCoreMethods.km_core_set_auto_lock_minutes(_handle, minutes);
            var json = TakeRustStringAndFree(ref ptr);
            return ParseOperationResult(json);
        }
    }

    // =========================================================================
    // Device Unlock (Windows Hello)
    // =========================================================================

    public bool HasDeviceUnlock()
    {
        lock (_syncLock)
        {
            ThrowIfDisposed();
            return NativeCoreMethods.km_core_has_device_unlock(_handle) == 1;
        }
    }

    public byte[]? GetDeviceUnlockHandle()
    {
        lock (_syncLock)
        {
            ThrowIfDisposed();
            var ptr = NativeCoreMethods.km_core_device_unlock_handle(_handle);
            var json = TakeRustStringAndFree(ref ptr);
            if (string.IsNullOrWhiteSpace(json))
            {
                return null;
            }

            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            bool ok = root.TryGetProperty("ok", out var okEl) && okEl.GetBoolean();
            if (!ok || !root.TryGetProperty("handle_b64", out var handleEl))
            {
                return null;
            }

            string? b64 = handleEl.GetString();
            if (string.IsNullOrWhiteSpace(b64))
            {
                return null;
            }

            try
            {
                return Convert.FromBase64String(b64);
            }
            catch (FormatException)
            {
                return null;
            }
        }
    }

    public Task<CoreOperationResult> EnableDeviceUnlockAsync(
        byte[] secret,
        byte[] handle,
        string password,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(secret);
        ArgumentNullException.ThrowIfNull(handle);
        var passwordChars = (password ?? string.Empty).ToCharArray();

        return Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            byte[] secretB64Bytes = EncodeBase64Utf8NullTerminated(secret);
            byte[] handleB64Bytes = EncodeBase64Utf8NullTerminated(handle);
            byte[] passwordBytes = EncodeUtf8NullTerminated(passwordChars);

            try
            {
                lock (_syncLock)
                {
                    ThrowIfDisposed();
                    var ptr = NativeCoreMethods.km_core_enable_device_unlock(
                        _handle,
                        secretB64Bytes,
                        handleB64Bytes,
                        passwordBytes);
                    var json = TakeRustStringAndFree(ref ptr);
                    return ParseOperationResult(json);
                }
            }
            finally
            {
                ZeroizeBytes(secretB64Bytes);
                ZeroizeBytes(handleB64Bytes);
                ZeroizeBytes(passwordBytes);
                ZeroizeChars(passwordChars);
            }
        }, cancellationToken);
    }

    public Task<CoreOperationResult> UnlockWithDeviceAsync(
        byte[] secret,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(secret);

        return Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            byte[] secretB64Bytes = EncodeBase64Utf8NullTerminated(secret);
            try
            {
                lock (_syncLock)
                {
                    ThrowIfDisposed();
                    var ptr = NativeCoreMethods.km_core_unlock_with_device(_handle, secretB64Bytes);
                    var json = TakeRustStringAndFree(ref ptr);
                    return ParseOperationResult(json);
                }
            }
            finally
            {
                ZeroizeBytes(secretB64Bytes);
            }
        }, cancellationToken);
    }

    public CoreOperationResult DisableDeviceUnlock()
    {
        lock (_syncLock)
        {
            ThrowIfDisposed();
            var ptr = NativeCoreMethods.km_core_disable_device_unlock(_handle);
            var json = TakeRustStringAndFree(ref ptr);
            return ParseOperationResult(json);
        }
    }

    // =========================================================================
    // Rich Redacted Listing & On-Demand Item Detail
    // =========================================================================

    public VaultItemListResult ListVaultItems(string? query = null, bool includeTrashed = true)
    {
        byte[]? queryBytes = string.IsNullOrWhiteSpace(query)
            ? null
            : EncodeUtf8NullTerminated(query);

        lock (_syncLock)
        {
            ThrowIfDisposed();
            var ptr = NativeCoreMethods.km_core_list_vault_items_json(
                _handle,
                queryBytes,
                includeTrashed ? 1 : 0);
            var json = TakeRustStringAndFree(ref ptr);
            return ParseVaultItemListResult(json);
        }
    }

    public CoreItemDetailResult GetItemDetail(string itemId)
    {
        byte[] itemIdBytes = EncodeUtf8NullTerminated(itemId ?? string.Empty);

        lock (_syncLock)
        {
            ThrowIfDisposed();
            IntPtr ptr = NativeCoreMethods.km_core_get_item_detail_json(_handle, itemIdBytes);
            byte[]? utf8Json = TakeRustUtf8BytesAndFree(ref ptr);
            if (utf8Json is null || utf8Json.Length == 0)
            {
                return new CoreItemDetailResult(false, null, "KM-EMPTY-RESPONSE", "empty detail response");
            }

            try
            {
                return ParseItemDetailResult(utf8Json);
            }
            finally
            {
                ZeroizeBytes(utf8Json);
            }
        }
    }

    // =========================================================================
    // Full Vault CRUD
    // =========================================================================

    public Task<CoreOperationResult> CreateItemAsync(
        CoreItemCreatePayload payload,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(payload);
        return Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            byte[] jsonBytes = SerializeCreatePayloadNullTerminated(payload);
            try
            {
                lock (_syncLock)
                {
                    ThrowIfDisposed();
                    var ptr = NativeCoreMethods.km_core_create_item_json(_handle, jsonBytes);
                    var json = TakeRustStringAndFree(ref ptr);
                    return ParseOperationResult(json);
                }
            }
            finally
            {
                ZeroizeBytes(jsonBytes);
            }
        }, cancellationToken);
    }

    public Task<CoreOperationResult> UpdateItemAsync(
        string itemId,
        CoreItemUpdatePayload payload,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(payload);
        return Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            byte[] itemIdBytes = EncodeUtf8NullTerminated(itemId ?? string.Empty);
            byte[] patchBytes = SerializeUpdatePayloadNullTerminated(payload);
            try
            {
                lock (_syncLock)
                {
                    ThrowIfDisposed();
                    var ptr = NativeCoreMethods.km_core_update_item_json(_handle, itemIdBytes, patchBytes);
                    var json = TakeRustStringAndFree(ref ptr);
                    return ParseOperationResult(json);
                }
            }
            finally
            {
                ZeroizeBytes(patchBytes);
            }
        }, cancellationToken);
    }

    public Task<CoreOperationResult> SetFavoriteAsync(
        string itemId,
        bool favorite,
        CancellationToken cancellationToken = default)
    {
        return Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            byte[] itemIdBytes = EncodeUtf8NullTerminated(itemId ?? string.Empty);
            lock (_syncLock)
            {
                ThrowIfDisposed();
                var ptr = NativeCoreMethods.km_core_set_favorite(_handle, itemIdBytes, favorite ? 1 : 0);
                var json = TakeRustStringAndFree(ref ptr);
                return ParseOperationResult(json);
            }
        }, cancellationToken);
    }

    public Task<CoreOperationResult> TrashItemAsync(
        string itemId,
        CancellationToken cancellationToken = default)
    {
        return Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            byte[] itemIdBytes = EncodeUtf8NullTerminated(itemId ?? string.Empty);
            lock (_syncLock)
            {
                ThrowIfDisposed();
                var ptr = NativeCoreMethods.km_core_trash_item(_handle, itemIdBytes);
                var json = TakeRustStringAndFree(ref ptr);
                return ParseOperationResult(json);
            }
        }, cancellationToken);
    }

    public Task<CoreOperationResult> RestoreItemAsync(
        string itemId,
        CancellationToken cancellationToken = default)
    {
        return Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            byte[] itemIdBytes = EncodeUtf8NullTerminated(itemId ?? string.Empty);
            lock (_syncLock)
            {
                ThrowIfDisposed();
                var ptr = NativeCoreMethods.km_core_restore_item(_handle, itemIdBytes);
                var json = TakeRustStringAndFree(ref ptr);
                return ParseOperationResult(json);
            }
        }, cancellationToken);
    }

    public Task<CoreOperationResult> DeleteItemAsync(
        string itemId,
        CancellationToken cancellationToken = default)
    {
        return Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            byte[] itemIdBytes = EncodeUtf8NullTerminated(itemId ?? string.Empty);
            lock (_syncLock)
            {
                ThrowIfDisposed();
                var ptr = NativeCoreMethods.km_core_delete_item(_handle, itemIdBytes);
                var json = TakeRustStringAndFree(ref ptr);
                return ParseOperationResult(json);
            }
        }, cancellationToken);
    }

    // =========================================================================
    // Folders, Organizations, Shared Collections & Cross-Space Transfer
    // =========================================================================

    public CoreDirectoryResult GetDirectory()
    {
        lock (_syncLock)
        {
            ThrowIfDisposed();
            var ptr = NativeCoreMethods.km_core_get_directory_json(_handle);
            var json = TakeRustStringAndFree(ref ptr);
            return ParseDirectoryResult(json);
        }
    }

    public Task<CoreFolderResult> CreateFolderAsync(
        string name,
        CancellationToken cancellationToken = default)
    {
        return Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            byte[] payload = SerializeJsonNullTerminated(writer =>
            {
                writer.WriteStartObject();
                writer.WriteString("name", name ?? string.Empty);
                writer.WriteEndObject();
            });
            lock (_syncLock)
            {
                ThrowIfDisposed();
                var ptr = NativeCoreMethods.km_core_create_folder_json(_handle, payload);
                var json = TakeRustStringAndFree(ref ptr);
                return ParseFolderResult(json);
            }
        }, cancellationToken);
    }

    public Task<CoreOperationResult> RenameFolderAsync(
        string folderId,
        string name,
        CancellationToken cancellationToken = default)
    {
        return Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            byte[] payload = SerializeJsonNullTerminated(writer =>
            {
                writer.WriteStartObject();
                writer.WriteString("folder_id", folderId ?? string.Empty);
                writer.WriteString("name", name ?? string.Empty);
                writer.WriteEndObject();
            });
            lock (_syncLock)
            {
                ThrowIfDisposed();
                var ptr = NativeCoreMethods.km_core_rename_folder_json(_handle, payload);
                var json = TakeRustStringAndFree(ref ptr);
                return ParseOperationResult(json);
            }
        }, cancellationToken);
    }

    public Task<CoreOperationResult> DeleteFolderAsync(
        string folderId,
        CancellationToken cancellationToken = default)
    {
        return Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            byte[] folderIdBytes = EncodeUtf8NullTerminated(folderId ?? string.Empty);
            lock (_syncLock)
            {
                ThrowIfDisposed();
                var ptr = NativeCoreMethods.km_core_delete_folder_json(_handle, folderIdBytes);
                var json = TakeRustStringAndFree(ref ptr);
                return ParseOperationResult(json);
            }
        }, cancellationToken);
    }

    public Task<CoreBatchOperationResult> MoveItemsToFolderAsync(
        IReadOnlyList<string> itemIds,
        string? folderId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(itemIds);
        return Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            byte[] payload = SerializeJsonNullTerminated(writer =>
            {
                writer.WriteStartObject();
                WriteStringArray(writer, "item_ids", itemIds);
                WriteNullableString(writer, "folder_id", folderId);
                writer.WriteEndObject();
            });
            lock (_syncLock)
            {
                ThrowIfDisposed();
                var ptr = NativeCoreMethods.km_core_move_items_to_folder_json(_handle, payload);
                var json = TakeRustStringAndFree(ref ptr);
                return ParseBatchOperationResult(json);
            }
        }, cancellationToken);
    }

    public Task<CoreOperationResult> UpdateItemCollectionsAsync(
        string itemId,
        IReadOnlyList<string> collectionIds,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(collectionIds);
        return Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            byte[] payload = SerializeJsonNullTerminated(writer =>
            {
                writer.WriteStartObject();
                writer.WriteString("item_id", itemId ?? string.Empty);
                WriteStringArray(writer, "collection_ids", collectionIds);
                writer.WriteEndObject();
            });
            lock (_syncLock)
            {
                ThrowIfDisposed();
                var ptr = NativeCoreMethods.km_core_update_item_collections_json(_handle, payload);
                var json = TakeRustStringAndFree(ref ptr);
                return ParseOperationResult(json);
            }
        }, cancellationToken);
    }

    public Task<CoreBatchOperationResult> ShareItemsAsync(
        IReadOnlyList<string> itemIds,
        string organizationId,
        IReadOnlyList<string> collectionIds,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(itemIds);
        ArgumentNullException.ThrowIfNull(collectionIds);
        return Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            byte[] payload = SerializeJsonNullTerminated(writer =>
            {
                writer.WriteStartObject();
                WriteStringArray(writer, "item_ids", itemIds);
                writer.WriteString("organization_id", organizationId ?? string.Empty);
                WriteStringArray(writer, "collection_ids", collectionIds);
                writer.WriteEndObject();
            });
            lock (_syncLock)
            {
                ThrowIfDisposed();
                var ptr = NativeCoreMethods.km_core_share_items_json(_handle, payload);
                var json = TakeRustStringAndFree(ref ptr);
                return ParseBatchOperationResult(json);
            }
        }, cancellationToken);
    }

    public Task<CoreBatchOperationResult> CloneItemsToPersonalAsync(
        IReadOnlyList<string> itemIds,
        string? folderId,
        bool trashOriginals,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(itemIds);
        return Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            byte[] payload = SerializeJsonNullTerminated(writer =>
            {
                writer.WriteStartObject();
                WriteStringArray(writer, "item_ids", itemIds);
                WriteNullableString(writer, "folder_id", folderId);
                writer.WriteBoolean("trash_originals", trashOriginals);
                writer.WriteEndObject();
            });
            lock (_syncLock)
            {
                ThrowIfDisposed();
                var ptr = NativeCoreMethods.km_core_clone_items_to_personal_json(_handle, payload);
                var json = TakeRustStringAndFree(ref ptr);
                return ParseBatchOperationResult(json);
            }
        }, cancellationToken);
    }

    public Task<CoreOrgUsersResult> ListOrganizationUsersAsync(
        string organizationId,
        CancellationToken cancellationToken = default)
    {
        return Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            byte[] orgIdBytes = EncodeUtf8NullTerminated(organizationId ?? string.Empty);
            lock (_syncLock)
            {
                ThrowIfDisposed();
                var ptr = NativeCoreMethods.km_core_list_org_users_json(_handle, orgIdBytes);
                var json = TakeRustStringAndFree(ref ptr);
                return ParseOrgUsersResult(json);
            }
        }, cancellationToken);
    }

    public Task<CoreCollectionDetailsResult> GetCollectionDetailsAsync(
        string organizationId,
        string collectionId,
        CancellationToken cancellationToken = default)
    {
        return Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            byte[] orgIdBytes = EncodeUtf8NullTerminated(organizationId ?? string.Empty);
            byte[] colIdBytes = EncodeUtf8NullTerminated(collectionId ?? string.Empty);
            lock (_syncLock)
            {
                ThrowIfDisposed();
                var ptr = NativeCoreMethods.km_core_get_collection_details_json(_handle, orgIdBytes, colIdBytes);
                var json = TakeRustStringAndFree(ref ptr);
                return ParseCollectionDetailsResult(json);
            }
        }, cancellationToken);
    }

    public Task<CoreCollectionResult> CreateCollectionAsync(
        string organizationId,
        string name,
        IReadOnlyList<CoreCollectionAccessUser> users,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(users);
        return Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            byte[] payload = SerializeJsonNullTerminated(writer =>
            {
                writer.WriteStartObject();
                writer.WriteString("organization_id", organizationId ?? string.Empty);
                writer.WriteString("name", name ?? string.Empty);
                WriteCollectionAccessUsers(writer, "users", users);
                writer.WriteEndObject();
            });
            lock (_syncLock)
            {
                ThrowIfDisposed();
                var ptr = NativeCoreMethods.km_core_create_collection_json(_handle, payload);
                var json = TakeRustStringAndFree(ref ptr);
                return ParseCollectionResult(json);
            }
        }, cancellationToken);
    }

    public Task<CoreOperationResult> UpdateCollectionAsync(
        string organizationId,
        string collectionId,
        string name,
        IReadOnlyList<CoreCollectionAccessUser> users,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(users);
        return Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            byte[] payload = SerializeJsonNullTerminated(writer =>
            {
                writer.WriteStartObject();
                writer.WriteString("organization_id", organizationId ?? string.Empty);
                writer.WriteString("collection_id", collectionId ?? string.Empty);
                writer.WriteString("name", name ?? string.Empty);
                WriteCollectionAccessUsers(writer, "users", users);
                writer.WriteEndObject();
            });
            lock (_syncLock)
            {
                ThrowIfDisposed();
                var ptr = NativeCoreMethods.km_core_update_collection_json(_handle, payload);
                var json = TakeRustStringAndFree(ref ptr);
                return ParseOperationResult(json);
            }
        }, cancellationToken);
    }

    public Task<CoreOperationResult> DeleteCollectionAsync(
        string organizationId,
        string collectionId,
        CancellationToken cancellationToken = default)
    {
        return Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            byte[] orgIdBytes = EncodeUtf8NullTerminated(organizationId ?? string.Empty);
            byte[] colIdBytes = EncodeUtf8NullTerminated(collectionId ?? string.Empty);
            lock (_syncLock)
            {
                ThrowIfDisposed();
                var ptr = NativeCoreMethods.km_core_delete_collection_json(_handle, orgIdBytes, colIdBytes);
                var json = TakeRustStringAndFree(ref ptr);
                return ParseOperationResult(json);
            }
        }, cancellationToken);
    }

    public void Dispose()
    {
        lock (_syncLock)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _handle.Dispose();
        }
    }

    private void ThrowIfDisposed()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
    }

    private static void FreeIfNonZero(ref IntPtr ptr)
    {
        if (ptr != IntPtr.Zero)
        {
            NativeCoreMethods.km_string_free(ptr);
            ptr = IntPtr.Zero;
        }
    }

    private static string? TakeRustStringAndFree(ref IntPtr ptr)
    {
        if (ptr == IntPtr.Zero)
        {
            return null;
        }

        try
        {
            return Marshal.PtrToStringUTF8(ptr);
        }
        finally
        {
            NativeCoreMethods.km_string_free(ptr);
            ptr = IntPtr.Zero;
        }
    }

    private static byte[]? TakeRustUtf8BytesAndFree(ref IntPtr ptr)
    {
        if (ptr == IntPtr.Zero)
        {
            return null;
        }

        try
        {
            int length = 0;
            while (Marshal.ReadByte(ptr, length) != 0)
            {
                length++;
            }

            if (length == 0)
            {
                return [];
            }

            var buffer = new byte[length];
            Marshal.Copy(ptr, buffer, 0, length);
            return buffer;
        }
        finally
        {
            NativeCoreMethods.km_string_free(ptr);
            ptr = IntPtr.Zero;
        }
    }

    private static char[]? TakeRustSecretCharsAndFree(ref IntPtr ptr)
    {
        if (ptr == IntPtr.Zero)
        {
            return null;
        }

        byte[]? utf8Buffer = null;
        try
        {
            int length = 0;
            while (Marshal.ReadByte(ptr, length) != 0)
            {
                length++;
            }

            if (length == 0)
            {
                return [];
            }

            utf8Buffer = new byte[length];
            Marshal.Copy(ptr, utf8Buffer, 0, length);
            int charCount = Encoding.UTF8.GetCharCount(utf8Buffer, 0, length);
            var chars = new char[charCount];
            Encoding.UTF8.GetChars(utf8Buffer, 0, length, chars, 0);
            return chars;
        }
        finally
        {
            ZeroizeBytes(utf8Buffer);
            NativeCoreMethods.km_string_free(ptr);
            ptr = IntPtr.Zero;
        }
    }

    private static byte[] EncodeUtf8NullTerminated(string value)
    {
        int byteCount = Encoding.UTF8.GetByteCount(value);
        var buffer = new byte[byteCount + 1];
        Encoding.UTF8.GetBytes(value, 0, value.Length, buffer, 0);
        buffer[byteCount] = 0;
        return buffer;
    }

    private static byte[] EncodeUtf8NullTerminated(char[] value)
    {
        int byteCount = Encoding.UTF8.GetByteCount(value);
        var buffer = new byte[byteCount + 1];
        Encoding.UTF8.GetBytes(value, 0, value.Length, buffer, 0);
        buffer[byteCount] = 0;
        return buffer;
    }

    private static byte[] EncodeBase64Utf8NullTerminated(byte[] rawBytes)
    {
        int maxEncoded = Base64.GetMaxEncodedToUtf8Length(rawBytes.Length);
        var buffer = new byte[maxEncoded + 1];
        Base64.EncodeToUtf8(rawBytes, buffer, out _, out int written);
        buffer[written] = 0;
        if (written + 1 == buffer.Length)
        {
            return buffer;
        }

        var trimmed = new byte[written + 1];
        Buffer.BlockCopy(buffer, 0, trimmed, 0, written + 1);
        ZeroizeBytes(buffer);
        return trimmed;
    }

    private static byte[] SerializeCreatePayloadNullTerminated(CoreItemCreatePayload payload)
    {
        using var ms = new MemoryStream();
        using (var writer = new Utf8JsonWriter(ms))
        {
            writer.WriteStartObject();
            writer.WriteString("item_type", payload.ItemType);
            writer.WriteString("name", payload.Name);
            if (!string.IsNullOrEmpty(payload.Username))
            {
                writer.WriteString("username", payload.Username);
            }

            if (!string.IsNullOrEmpty(payload.Password))
            {
                writer.WriteString("password", payload.Password);
            }

            if (!string.IsNullOrEmpty(payload.Totp))
            {
                writer.WriteString("totp", payload.Totp);
            }

            if (!string.IsNullOrEmpty(payload.Notes))
            {
                writer.WriteString("notes", payload.Notes);
            }

            writer.WriteBoolean("favorite", payload.Favorite);
            writer.WriteBoolean("reprompt", payload.Reprompt);

            if (!string.IsNullOrEmpty(payload.Folder))
            {
                writer.WriteString("folder", payload.Folder);
            }

            if (!string.IsNullOrWhiteSpace(payload.FolderId))
            {
                writer.WriteString("folder_id", payload.FolderId);
            }

            if (!string.IsNullOrWhiteSpace(payload.OrganizationId))
            {
                writer.WriteString("organization_id", payload.OrganizationId);
            }

            if (payload.CollectionIds is { Count: > 0 })
            {
                WriteStringArray(writer, "collection_ids", payload.CollectionIds);
            }

            if (payload.Uris is { Count: > 0 })
            {
                writer.WriteStartArray("uris");
                foreach (var u in payload.Uris)
                {
                    if (string.IsNullOrWhiteSpace(u.Uri))
                    {
                        continue;
                    }

                    writer.WriteStartObject();
                    writer.WriteString("uri", u.Uri);
                    writer.WriteString("match_mode", string.IsNullOrWhiteSpace(u.MatchMode) ? "default" : u.MatchMode);
                    writer.WriteEndObject();
                }

                writer.WriteEndArray();
            }

            if (payload.Card is not null)
            {
                writer.WriteStartObject("card");
                if (!string.IsNullOrEmpty(payload.Card.CardholderName))
                {
                    writer.WriteString("cardholder_name", payload.Card.CardholderName);
                }

                if (!string.IsNullOrEmpty(payload.Card.Number))
                {
                    writer.WriteString("number", payload.Card.Number);
                }

                if (!string.IsNullOrEmpty(payload.Card.ExpMonth))
                {
                    writer.WriteString("exp_month", payload.Card.ExpMonth);
                }

                if (!string.IsNullOrEmpty(payload.Card.ExpYear))
                {
                    writer.WriteString("exp_year", payload.Card.ExpYear);
                }

                if (!string.IsNullOrEmpty(payload.Card.Code))
                {
                    writer.WriteString("code", payload.Card.Code);
                }

                if (!string.IsNullOrEmpty(payload.Card.Brand))
                {
                    writer.WriteString("brand", payload.Card.Brand);
                }

                writer.WriteEndObject();
            }

            writer.WriteEndObject();
            writer.Flush();
        }

        return FinalizeNullTerminatedBuffer(ms);
    }

    private static byte[] SerializeUpdatePayloadNullTerminated(CoreItemUpdatePayload payload)
    {
        using var ms = new MemoryStream();
        using (var writer = new Utf8JsonWriter(ms))
        {
            writer.WriteStartObject();
            if (payload.Name is not null)
            {
                writer.WriteString("name", payload.Name);
            }

            if (payload.IncludeUsername)
            {
                WriteNullableString(writer, "username", payload.Username);
            }

            if (payload.IncludePassword)
            {
                WriteNullableString(writer, "password", payload.Password);
            }

            if (payload.IncludeTotp)
            {
                WriteNullableString(writer, "totp", payload.Totp);
            }

            if (payload.IncludeNotes)
            {
                WriteNullableString(writer, "notes", payload.Notes);
            }

            if (payload.Favorite.HasValue)
            {
                writer.WriteBoolean("favorite", payload.Favorite.Value);
            }

            if (payload.Reprompt.HasValue)
            {
                writer.WriteBoolean("reprompt", payload.Reprompt.Value);
            }

            if (payload.SetFolder)
            {
                writer.WriteBoolean("set_folder", true);
                WriteNullableString(writer, "folder_id", payload.FolderId);
            }
            else if (!string.IsNullOrWhiteSpace(payload.FolderId))
            {
                writer.WriteString("folder_id", payload.FolderId);
            }
            else if (payload.IncludeFolder)
            {
                WriteNullableString(writer, "folder", payload.Folder);
            }

            if (payload.IncludeCollections || payload.CollectionIds is not null)
            {
                WriteStringArray(writer, "collection_ids", payload.CollectionIds ?? Array.Empty<string>());
            }

            if (payload.IncludeUris)
            {
                writer.WriteStartArray("uris");
                if (payload.Uris is not null)
                {
                    foreach (var u in payload.Uris)
                    {
                        if (string.IsNullOrWhiteSpace(u.Uri))
                        {
                            continue;
                        }

                        writer.WriteStartObject();
                        writer.WriteString("uri", u.Uri);
                        writer.WriteString("match_mode", string.IsNullOrWhiteSpace(u.MatchMode) ? "default" : u.MatchMode);
                        writer.WriteEndObject();
                    }
                }

                writer.WriteEndArray();
            }

            if (payload.IncludeCard && payload.Card is not null)
            {
                writer.WriteStartObject("card");
                WriteNullableString(writer, "cardholder_name", payload.Card.CardholderName);
                WriteNullableString(writer, "number", payload.Card.Number);
                WriteNullableString(writer, "exp_month", payload.Card.ExpMonth);
                WriteNullableString(writer, "exp_year", payload.Card.ExpYear);
                WriteNullableString(writer, "code", payload.Card.Code);
                WriteNullableString(writer, "brand", payload.Card.Brand);
                writer.WriteEndObject();
            }

            writer.WriteEndObject();
            writer.Flush();
        }

        return FinalizeNullTerminatedBuffer(ms);
    }

    private static void WriteNullableString(Utf8JsonWriter writer, string propertyName, string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            writer.WriteNull(propertyName);
        }
        else
        {
            writer.WriteString(propertyName, value);
        }
    }

    private static byte[] SerializeJsonNullTerminated(Action<Utf8JsonWriter> writeAction)
    {
        using var ms = new MemoryStream();
        using (var writer = new Utf8JsonWriter(ms))
        {
            writeAction(writer);
            writer.Flush();
        }

        return FinalizeNullTerminatedBuffer(ms);
    }

    private static void WriteStringArray(Utf8JsonWriter writer, string propertyName, IReadOnlyList<string> values)
    {
        writer.WriteStartArray(propertyName);
        foreach (string value in values)
        {
            if (!string.IsNullOrWhiteSpace(value))
            {
                writer.WriteStringValue(value);
            }
        }

        writer.WriteEndArray();
    }

    private static void WriteCollectionAccessUsers(
        Utf8JsonWriter writer,
        string propertyName,
        IReadOnlyList<CoreCollectionAccessUser> users)
    {
        writer.WriteStartArray(propertyName);
        foreach (var user in users)
        {
            if (string.IsNullOrWhiteSpace(user.Id))
            {
                continue;
            }

            writer.WriteStartObject();
            writer.WriteString("id", user.Id);
            writer.WriteBoolean("read_only", user.ReadOnly);
            writer.WriteBoolean("hide_passwords", user.HidePasswords);
            writer.WriteBoolean("manage", user.Manage);
            writer.WriteEndObject();
        }

        writer.WriteEndArray();
    }

    private static byte[] FinalizeNullTerminatedBuffer(MemoryStream ms)
    {
        int len = checked((int)ms.Length);
        var result = new byte[len + 1];
        if (ms.TryGetBuffer(out ArraySegment<byte> seg) && seg.Array is not null)
        {
            Buffer.BlockCopy(seg.Array, seg.Offset, result, 0, len);
            CryptographicOperations.ZeroMemory(seg.Array.AsSpan(seg.Offset, seg.Count));
        }
        else
        {
            byte[] copy = ms.ToArray();
            Buffer.BlockCopy(copy, 0, result, 0, len);
            ZeroizeBytes(copy);
        }

        result[len] = 0;
        return result;
    }

    private static void ZeroizeBytes(byte[]? buffer)
    {
        if (buffer is null || buffer.Length == 0)
        {
            return;
        }

        CryptographicOperations.ZeroMemory(buffer);
    }

    private static void ZeroizeChars(char[]? buffer)
    {
        if (buffer is null || buffer.Length == 0)
        {
            return;
        }

        CryptographicOperations.ZeroMemory(MemoryMarshal.AsBytes(buffer.AsSpan()));
        Array.Clear(buffer, 0, buffer.Length);
    }

    private static (string Code, string Message) SplitErrorCode(string raw)
    {
        int separator = raw.IndexOf(':');
        if (separator > 0)
        {
            string code = raw[..separator].Trim();
            string message = raw[(separator + 1)..].Trim();
            return (code, message);
        }

        return ("KM-CORE-ERROR", raw.Trim());
    }

    private static CoreVaultState ParseState(string? raw)
    {
        return raw?.ToLowerInvariant() switch
        {
            "unlocked" => CoreVaultState.Unlocked,
            "locked" => CoreVaultState.Locked,
            _ => CoreVaultState.LoggedOut
        };
    }

    private static DateTimeOffset? ParseOptionalDate(JsonElement parent, string propertyName)
    {
        if (!parent.TryGetProperty(propertyName, out var el) || el.ValueKind != JsonValueKind.String)
        {
            return null;
        }

        string? raw = el.GetString();
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        return DateTimeOffset.TryParse(
            raw,
            CultureInfo.InvariantCulture,
            DateTimeStyles.RoundtripKind,
            out var parsed)
            ? parsed
            : null;
    }

    private static CoreStateSnapshot ParseStateSnapshot(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return new CoreStateSnapshot(false, CoreVaultState.LoggedOut, null, null, 0, GetCoreVersion(), "KM-EMPTY-RESPONSE", "empty state response");
        }

        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        bool ok = root.TryGetProperty("ok", out var okEl) && okEl.GetBoolean();
        string? stateStr = root.TryGetProperty("state", out var stEl) ? stEl.GetString() : null;
        string? email = root.TryGetProperty("email", out var emEl) ? emEl.GetString() : null;
        string? displayName = root.TryGetProperty("display_name", out var dnEl) ? dnEl.GetString() : null;
        string? serverUrl = root.TryGetProperty("server_url", out var svEl) ? svEl.GetString() : null;
        int itemCount = TryGetNullableInt32(root, "item_count") ?? 0;
        string version = root.TryGetProperty("version", out var vEl) ? (vEl.GetString() ?? string.Empty) : GetCoreVersion();
        string? errorCode = root.TryGetProperty("error_code", out var ecEl) ? ecEl.GetString() : null;
        string? message = root.TryGetProperty("message", out var msgEl) ? msgEl.GetString() : null;

        ActiveKdfInfo? activeKdf = null;
        if (root.TryGetProperty("kdf_algorithm", out var kaEl) && kaEl.ValueKind == JsonValueKind.String)
        {
            string? algorithm = kaEl.GetString();
            int iterations = TryGetNullableInt32(root, "kdf_iterations") ?? 0;
            int? memoryMib = TryGetNullableInt32(root, "kdf_memory_mib");
            int? parallelism = TryGetNullableInt32(root, "kdf_parallelism");
            if (!string.IsNullOrWhiteSpace(algorithm) && iterations > 0)
            {
                activeKdf = new ActiveKdfInfo(algorithm, iterations, memoryMib, parallelism);
            }
        }

        return new CoreStateSnapshot(ok, ParseState(stateStr), email, serverUrl, itemCount, version, errorCode, message, activeKdf, displayName);
    }

    private static PreloginInfoResult ParsePreloginInfoResult(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return new PreloginInfoResult(false, null, null, null, null, false, "KM-EMPTY-RESPONSE", "empty prelogin response");
        }

        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        bool ok = root.TryGetProperty("ok", out var okEl) && okEl.GetBoolean();
        string? algorithm = root.TryGetProperty("algorithm", out var algEl) && algEl.ValueKind == JsonValueKind.String
            ? algEl.GetString()
            : null;
        int? iterations = TryGetNullableInt32(root, "iterations");
        int? memoryMib = TryGetNullableInt32(root, "memory_mib");
        int? parallelism = TryGetNullableInt32(root, "parallelism");
        bool nested = root.TryGetProperty("nested", out var nEl) && nEl.ValueKind == JsonValueKind.True;
        string? errorCode = root.TryGetProperty("error_code", out var ecEl) ? ecEl.GetString() : null;
        string? message = root.TryGetProperty("message", out var msgEl) ? msgEl.GetString() : null;

        return new PreloginInfoResult(ok, algorithm, iterations, memoryMib, parallelism, nested, errorCode, message);
    }

    internal static CoreOperationResult ParseOperationResult(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return new CoreOperationResult(false, null, null, null, null, "KM-EMPTY-RESPONSE", "empty response", Array.Empty<string>());
        }

        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        bool ok = root.TryGetProperty("ok", out var okEl) && okEl.GetBoolean();
        CoreVaultState? state = root.TryGetProperty("state", out var stEl) && stEl.ValueKind == JsonValueKind.String
            ? ParseState(stEl.GetString())
            : null;
        string? email = root.TryGetProperty("email", out var emEl) ? emEl.GetString() : null;
        string? serverUrl = root.TryGetProperty("server_url", out var svEl) ? svEl.GetString() : null;
        int? itemCount = TryGetNullableInt32(root, "item_count");
        string? errorCode = root.TryGetProperty("error_code", out var ecEl) ? ecEl.GetString() : null;
        string? message = root.TryGetProperty("message", out var msgEl) ? msgEl.GetString() : null;
        string? itemId = root.TryGetProperty("item_id", out var idEl) ? idEl.GetString() : null;
        uint? autoLockMinutes = TryGetNullableUInt32(root, "auto_lock_minutes");

        var providers = new List<string>();
        if (root.TryGetProperty("two_factor_providers", out var tfEl) && tfEl.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in tfEl.EnumerateArray())
            {
                var p = item.GetString();
                if (!string.IsNullOrWhiteSpace(p))
                {
                    providers.Add(p);
                }
            }
        }

        ActiveKdfInfo? matchedKdf = null;
        if (root.TryGetProperty("matched_kdf", out var mkEl) && mkEl.ValueKind == JsonValueKind.Object)
        {
            string? algorithm = mkEl.TryGetProperty("algorithm", out var algEl) && algEl.ValueKind == JsonValueKind.String
                ? algEl.GetString()
                : null;
            int iterations = TryGetNullableInt32(mkEl, "iterations") ?? 0;
            int? memoryMib = TryGetNullableInt32(mkEl, "memory_mib");
            int? parallelism = TryGetNullableInt32(mkEl, "parallelism");
            if (!string.IsNullOrWhiteSpace(algorithm) && iterations > 0)
            {
                matchedKdf = new ActiveKdfInfo(algorithm, iterations, memoryMib, parallelism);
            }
        }

        return new CoreOperationResult(ok, state, email, serverUrl, itemCount, errorCode, message, providers, itemId, autoLockMinutes, matchedKdf);
    }

    private static RedactedItemListResult ParseItemListResult(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return new RedactedItemListResult(false, Array.Empty<RedactedVaultItem>(), "KM-EMPTY-RESPONSE", "empty list response");
        }

        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        bool ok = root.TryGetProperty("ok", out var okEl) && okEl.GetBoolean();
        string? errorCode = root.TryGetProperty("error_code", out var ecEl) ? ecEl.GetString() : null;
        string? message = root.TryGetProperty("message", out var msgEl) ? msgEl.GetString() : null;

        var items = new List<RedactedVaultItem>();
        if (root.TryGetProperty("items", out var itemsEl) && itemsEl.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in itemsEl.EnumerateArray())
            {
                string id = item.TryGetProperty("id", out var idEl) ? (idEl.GetString() ?? string.Empty) : string.Empty;
                string name = item.TryGetProperty("name", out var nEl) ? (nEl.GetString() ?? string.Empty) : string.Empty;
                string? username = item.TryGetProperty("username", out var uEl) ? uEl.GetString() : null;
                string? folderId = item.TryGetProperty("folder_id", out var fEl) ? fEl.GetString() : null;
                bool favorite = item.TryGetProperty("favorite", out var favEl) && favEl.GetBoolean();
                bool hasTotp = item.TryGetProperty("has_totp", out var tEl) && tEl.GetBoolean();
                bool reprompt = item.TryGetProperty("reprompt", out var rEl) && rEl.GetBoolean();
                string itemType = item.TryGetProperty("item_type", out var itEl) ? (itEl.GetString() ?? "login") : "login";

                var hosts = new List<string>();
                if (item.TryGetProperty("uri_hosts", out var hEl) && hEl.ValueKind == JsonValueKind.Array)
                {
                    foreach (var host in hEl.EnumerateArray())
                    {
                        var h = host.GetString();
                        if (!string.IsNullOrWhiteSpace(h))
                        {
                            hosts.Add(h);
                        }
                    }
                }

                items.Add(new RedactedVaultItem(id, name, username, hosts, folderId, favorite, hasTotp, reprompt, itemType));
            }
        }

        return new RedactedItemListResult(ok, items, errorCode, message);
    }

    internal static VaultItemListResult ParseVaultItemListResult(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return new VaultItemListResult(false, Array.Empty<CoreVaultItemSummary>(), "KM-EMPTY-RESPONSE", "empty vault list response");
        }

        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        bool ok = TryGetOptionalBool(root, "ok", defaultValue: false);
        string? errorCode = TryGetOptionalString(root, "error_code");
        string? message = TryGetOptionalString(root, "message");

        var items = new List<CoreVaultItemSummary>();
        if (root.TryGetProperty("items", out var itemsEl) && itemsEl.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in itemsEl.EnumerateArray())
            {
                string id = TryGetOptionalString(item, "id") ?? string.Empty;
                string name = TryGetOptionalString(item, "name") ?? string.Empty;
                string? username = TryGetOptionalString(item, "username");
                string? folderId = TryGetOptionalString(item, "folder_id");
                string? folderName = TryGetOptionalString(item, "folder_name");
                string? organizationId = TryGetOptionalString(item, "organization_id");
                string? organizationName = TryGetOptionalString(item, "organization_name");
                IReadOnlyList<string> collectionIds = ReadStringArray(item, "collection_ids");
                bool canEdit = TryGetOptionalBool(item, "can_edit", defaultValue: true);
                bool canViewPassword = TryGetOptionalBool(item, "can_view_password", defaultValue: true);
                bool favorite = TryGetOptionalBool(item, "favorite", defaultValue: false);
                bool hasTotp = TryGetOptionalBool(item, "has_totp", defaultValue: false);
                bool reprompt = TryGetOptionalBool(item, "reprompt", defaultValue: false);
                string itemType = TryGetOptionalString(item, "item_type") ?? "login";
                bool trashed = TryGetOptionalBool(item, "trashed", defaultValue: false);
                bool shared = TryGetOptionalBool(item, "shared", defaultValue: false);
                DateTimeOffset? revisionDate = ParseOptionalDate(item, "revision_date");
                DateTimeOffset? creationDate = ParseOptionalDate(item, "creation_date");
                IReadOnlyList<string> hosts = ReadStringArray(item, "uri_hosts");

                items.Add(new CoreVaultItemSummary(
                    id,
                    name,
                    username,
                    hosts,
                    folderId,
                    favorite,
                    hasTotp,
                    reprompt,
                    itemType,
                    trashed,
                    shared,
                    revisionDate,
                    creationDate,
                    FolderName: folderName,
                    OrganizationId: organizationId,
                    OrganizationName: organizationName,
                    CollectionIds: collectionIds,
                    CanEdit: canEdit,
                    CanViewPassword: canViewPassword));
            }
        }

        return new VaultItemListResult(ok, items, errorCode, message);
    }

    internal static CoreItemDetailResult ParseItemDetailResult(byte[] utf8Json)
    {
        using var doc = JsonDocument.Parse(utf8Json);
        var root = doc.RootElement;
        bool ok = TryGetOptionalBool(root, "ok", defaultValue: false);
        string? errorCode = TryGetOptionalString(root, "error_code");
        string? message = TryGetOptionalString(root, "message");

        if (!ok || !root.TryGetProperty("item", out var itemEl) || itemEl.ValueKind != JsonValueKind.Object)
        {
            return new CoreItemDetailResult(false, null, errorCode, message);
        }

        string id = TryGetOptionalString(itemEl, "id") ?? string.Empty;
        string itemType = TryGetOptionalString(itemEl, "item_type") ?? "login";
        string name = TryGetOptionalString(itemEl, "name") ?? string.Empty;
        bool favorite = TryGetOptionalBool(itemEl, "favorite", defaultValue: false);
        bool trashed = TryGetOptionalBool(itemEl, "trashed", defaultValue: false);
        bool shared = TryGetOptionalBool(itemEl, "shared", defaultValue: false);
        string? folderId = TryGetOptionalString(itemEl, "folder_id");
        string? folderName = TryGetOptionalString(itemEl, "folder_name");
        string? organizationId = TryGetOptionalString(itemEl, "organization_id");
        string? organizationName = TryGetOptionalString(itemEl, "organization_name");
        IReadOnlyList<string> collectionIds = ReadStringArray(itemEl, "collection_ids");
        bool canEdit = TryGetOptionalBool(itemEl, "can_edit", defaultValue: true);
        bool canViewPassword = TryGetOptionalBool(itemEl, "can_view_password", defaultValue: true);
        string? notes = TryGetOptionalString(itemEl, "notes");
        string? username = TryGetOptionalString(itemEl, "username");
        string? password = TryGetOptionalString(itemEl, "password");
        string? totpUri = TryGetOptionalString(itemEl, "totp_uri");
        string? totpCode = TryGetOptionalString(itemEl, "totp_code");
        ulong? totpPeriod = TryGetNullableUInt64(itemEl, "totp_period");
        ulong? totpRemaining = TryGetNullableUInt64(itemEl, "totp_remaining");

        var uris = new List<CoreUriEntry>();
        if (itemEl.TryGetProperty("uris", out var urisEl) && urisEl.ValueKind == JsonValueKind.Array)
        {
            foreach (var u in urisEl.EnumerateArray())
            {
                if (u.ValueKind == JsonValueKind.Object)
                {
                    string uri = TryGetOptionalString(u, "uri") ?? string.Empty;
                    string mode = TryGetOptionalString(u, "match_mode") ?? "default";
                    if (!string.IsNullOrWhiteSpace(uri))
                    {
                        uris.Add(new CoreUriEntry(uri, mode));
                    }
                }
            }
        }

        CoreCardDetail? card = null;
        if (itemEl.TryGetProperty("card", out var cardEl) && cardEl.ValueKind == JsonValueKind.Object)
        {
            card = new CoreCardDetail(
                CardholderName: TryGetOptionalString(cardEl, "cardholder_name"),
                Number: TryGetOptionalString(cardEl, "number"),
                ExpMonth: TryGetOptionalString(cardEl, "exp_month"),
                ExpYear: TryGetOptionalString(cardEl, "exp_year"),
                Code: TryGetOptionalString(cardEl, "code"),
                Brand: TryGetOptionalString(cardEl, "brand"));
        }

        var detail = new CoreItemDetail(
            id,
            itemType,
            name,
            favorite,
            trashed,
            shared,
            notes,
            username,
            password,
            totpUri,
            totpCode,
            totpPeriod,
            totpRemaining,
            uris,
            card,
            ParseOptionalDate(itemEl, "revision_date"),
            ParseOptionalDate(itemEl, "creation_date"),
            FolderId: folderId,
            FolderName: folderName,
            OrganizationId: organizationId,
            OrganizationName: organizationName,
            CollectionIds: collectionIds,
            CanEdit: canEdit,
            CanViewPassword: canViewPassword);

        return new CoreItemDetailResult(true, detail, null, null);
    }

    internal static CoreDirectoryResult ParseDirectoryResult(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return new CoreDirectoryResult(
                false,
                Array.Empty<CoreFolderInfo>(),
                Array.Empty<CoreOrganizationInfo>(),
                Array.Empty<CoreCollectionInfo>(),
                "KM-EMPTY-RESPONSE",
                "empty directory response");
        }

        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        bool ok = TryGetOptionalBool(root, "ok", defaultValue: false);
        string? errorCode = TryGetOptionalString(root, "error_code");
        string? message = TryGetOptionalString(root, "message");

        var folders = new List<CoreFolderInfo>();
        if (root.TryGetProperty("folders", out var foldersEl) && foldersEl.ValueKind == JsonValueKind.Array)
        {
            foreach (var f in foldersEl.EnumerateArray())
            {
                if (f.ValueKind == JsonValueKind.Object)
                {
                    folders.Add(ParseFolderInfo(f));
                }
            }
        }

        var orgs = new List<CoreOrganizationInfo>();
        if (root.TryGetProperty("organizations", out var orgsEl) && orgsEl.ValueKind == JsonValueKind.Array)
        {
            foreach (var o in orgsEl.EnumerateArray())
            {
                if (o.ValueKind == JsonValueKind.Object)
                {
                    orgs.Add(new CoreOrganizationInfo(
                        Id: TryGetOptionalString(o, "id") ?? string.Empty,
                        Name: TryGetOptionalString(o, "name") ?? string.Empty,
                        Role: TryGetOptionalString(o, "role") ?? "user",
                        Enabled: TryGetOptionalBool(o, "enabled", defaultValue: true),
                        CanCreateCollections: TryGetOptionalBool(o, "can_create_collections", defaultValue: false),
                        CanManageAllCollections: TryGetOptionalBool(o, "can_manage_all_collections", defaultValue: false)));
                }
            }
        }

        var collections = new List<CoreCollectionInfo>();
        if (root.TryGetProperty("collections", out var colsEl) && colsEl.ValueKind == JsonValueKind.Array)
        {
            foreach (var c in colsEl.EnumerateArray())
            {
                if (c.ValueKind == JsonValueKind.Object)
                {
                    collections.Add(ParseCollectionInfo(c));
                }
            }
        }

        return new CoreDirectoryResult(ok, folders, orgs, collections, errorCode, message);
    }

    internal static CoreFolderResult ParseFolderResult(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return new CoreFolderResult(false, null, "KM-EMPTY-RESPONSE", "empty folder response");
        }

        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        bool ok = TryGetOptionalBool(root, "ok", defaultValue: false);
        string? errorCode = TryGetOptionalString(root, "error_code");
        string? message = TryGetOptionalString(root, "message");

        CoreFolderInfo? folder = null;
        if (root.TryGetProperty("folder", out var folderEl) && folderEl.ValueKind == JsonValueKind.Object)
        {
            folder = ParseFolderInfo(folderEl);
        }

        return new CoreFolderResult(ok, folder, errorCode, message);
    }

    internal static CoreCollectionResult ParseCollectionResult(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return new CoreCollectionResult(false, null, "KM-EMPTY-RESPONSE", "empty collection response");
        }

        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        bool ok = TryGetOptionalBool(root, "ok", defaultValue: false);
        string? errorCode = TryGetOptionalString(root, "error_code");
        string? message = TryGetOptionalString(root, "message");

        CoreCollectionInfo? collection = null;
        if (root.TryGetProperty("collection", out var colEl) && colEl.ValueKind == JsonValueKind.Object)
        {
            collection = ParseCollectionInfo(colEl);
        }

        return new CoreCollectionResult(ok, collection, errorCode, message);
    }

    internal static CoreBatchOperationResult ParseBatchOperationResult(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return new CoreBatchOperationResult(false, 0, "KM-EMPTY-RESPONSE", "empty batch response");
        }

        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        bool ok = TryGetOptionalBool(root, "ok", defaultValue: false);
        int affectedCount = TryGetNullableInt32(root, "affected_count") ?? 0;
        string? errorCode = TryGetOptionalString(root, "error_code");
        string? message = TryGetOptionalString(root, "message");

        return new CoreBatchOperationResult(ok, affectedCount, errorCode, message);
    }

    internal static CoreOrgUsersResult ParseOrgUsersResult(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return new CoreOrgUsersResult(false, Array.Empty<CoreOrgUserInfo>(), "KM-EMPTY-RESPONSE", "empty org users response");
        }

        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        bool ok = TryGetOptionalBool(root, "ok", defaultValue: false);
        string? errorCode = TryGetOptionalString(root, "error_code");
        string? message = TryGetOptionalString(root, "message");

        var users = new List<CoreOrgUserInfo>();
        if (root.TryGetProperty("users", out var usersEl) && usersEl.ValueKind == JsonValueKind.Array)
        {
            foreach (var u in usersEl.EnumerateArray())
            {
                if (u.ValueKind == JsonValueKind.Object)
                {
                    users.Add(new CoreOrgUserInfo(
                        Id: TryGetOptionalString(u, "id") ?? string.Empty,
                        UserId: TryGetOptionalString(u, "user_id"),
                        Name: TryGetOptionalString(u, "name"),
                        Email: TryGetOptionalString(u, "email") ?? string.Empty,
                        Role: TryGetOptionalString(u, "role") ?? "user",
                        Status: TryGetNullableInt32(u, "status") ?? 0));
                }
            }
        }

        return new CoreOrgUsersResult(ok, users, errorCode, message);
    }

    internal static CoreCollectionDetailsResult ParseCollectionDetailsResult(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return new CoreCollectionDetailsResult(false, null, "KM-EMPTY-RESPONSE", "empty collection details response");
        }

        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        bool ok = TryGetOptionalBool(root, "ok", defaultValue: false);
        string? errorCode = TryGetOptionalString(root, "error_code");
        string? message = TryGetOptionalString(root, "message");

        CoreCollectionDetailsInfo? details = null;
        if (root.TryGetProperty("collection", out var colEl) && colEl.ValueKind == JsonValueKind.Object)
        {
            var users = new List<CoreCollectionAccessUser>();
            if (colEl.TryGetProperty("users", out var usersEl) && usersEl.ValueKind == JsonValueKind.Array)
            {
                foreach (var u in usersEl.EnumerateArray())
                {
                    if (u.ValueKind == JsonValueKind.Object)
                    {
                        users.Add(new CoreCollectionAccessUser(
                            Id: TryGetOptionalString(u, "id") ?? string.Empty,
                            ReadOnly: TryGetOptionalBool(u, "read_only", defaultValue: false),
                            HidePasswords: TryGetOptionalBool(u, "hide_passwords", defaultValue: false),
                            Manage: TryGetOptionalBool(u, "manage", defaultValue: false)));
                    }
                }
            }

            details = new CoreCollectionDetailsInfo(
                Id: TryGetOptionalString(colEl, "id") ?? string.Empty,
                OrganizationId: TryGetOptionalString(colEl, "organization_id") ?? string.Empty,
                Name: TryGetOptionalString(colEl, "name") ?? string.Empty,
                ExternalId: TryGetOptionalString(colEl, "external_id"),
                Users: users);
        }

        return new CoreCollectionDetailsResult(ok, details, errorCode, message);
    }

    private static CoreFolderInfo ParseFolderInfo(JsonElement obj)
    {
        return new CoreFolderInfo(
            Id: TryGetOptionalString(obj, "id") ?? string.Empty,
            Name: TryGetOptionalString(obj, "name") ?? string.Empty);
    }

    private static CoreCollectionInfo ParseCollectionInfo(JsonElement obj)
    {
        return new CoreCollectionInfo(
            Id: TryGetOptionalString(obj, "id") ?? string.Empty,
            Name: TryGetOptionalString(obj, "name") ?? string.Empty,
            Organization: TryGetOptionalString(obj, "organization"),
            OrganizationId: TryGetOptionalString(obj, "organization_id") ?? string.Empty,
            ReadOnly: TryGetOptionalBool(obj, "read_only", defaultValue: false),
            HidePasswords: TryGetOptionalBool(obj, "hide_passwords", defaultValue: false),
            Manage: TryGetOptionalBool(obj, "manage", defaultValue: false));
    }

    private static bool TryGetOptionalBool(JsonElement obj, string propertyName, bool defaultValue)
    {
        if (!obj.TryGetProperty(propertyName, out var el))
        {
            return defaultValue;
        }

        return el.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            _ => defaultValue
        };
    }

    private static string? TryGetOptionalString(JsonElement obj, string propertyName)
    {
        return obj.TryGetProperty(propertyName, out var el) && el.ValueKind == JsonValueKind.String
            ? el.GetString()
            : null;
    }

    private static List<string> ReadStringArray(JsonElement obj, string propertyName)
    {
        var list = new List<string>();
        if (obj.TryGetProperty(propertyName, out var arr) && arr.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in arr.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.String)
                {
                    string? value = item.GetString();
                    if (!string.IsNullOrWhiteSpace(value))
                    {
                        list.Add(value);
                    }
                }
            }
        }

        return list;
    }

    private static int? TryGetNullableInt32(JsonElement obj, string propertyName)
    {
        return obj.TryGetProperty(propertyName, out var el)
            && el.ValueKind == JsonValueKind.Number
            && el.TryGetInt32(out var value)
            ? value
            : null;
    }

    private static uint? TryGetNullableUInt32(JsonElement obj, string propertyName)
    {
        return obj.TryGetProperty(propertyName, out var el)
            && el.ValueKind == JsonValueKind.Number
            && el.TryGetUInt32(out var value)
            ? value
            : null;
    }

    private static ulong? TryGetNullableUInt64(JsonElement obj, string propertyName)
    {
        return obj.TryGetProperty(propertyName, out var el)
            && el.ValueKind == JsonValueKind.Number
            && el.TryGetUInt64(out var value)
            ? value
            : null;
    }
}
