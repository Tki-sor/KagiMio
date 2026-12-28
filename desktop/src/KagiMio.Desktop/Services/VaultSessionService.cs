using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Security.Cryptography;
using KagiMio.Desktop.Models;
using KagiMio.Desktop.Services.Platform;

namespace KagiMio.Desktop.Services;

/// <summary>
/// Coordinates real Rust <see cref="NativeCoreBridge"/> sessions and Windows platform security
/// services (Windows Hello, Protected Clipboard, Startup Registration, LocalConfigStore).
/// </summary>
public sealed class VaultSessionService : IDisposable
{
    public const string OfficialBitwardenUsUrl = "https://vault.bitwarden.com";
    public const string OfficialBitwardenEuUrl = "https://vault.bitwarden.eu";
    public const string OfficialBitwardenUrl = OfficialBitwardenUsUrl;

    private static readonly HashSet<string> BuiltInAppIds = new(StringComparer.OrdinalIgnoreCase)
    {
        "qq", "steam", "wechat", "github", "notion"
    };

    private readonly NativeCoreBridge? _coreBridge;
    private readonly MatchingRuleEngine _matchingEngine;
    private readonly TotpService _totpService;
    private readonly LocalConfigStore _configStore;
    private readonly IWindowsHelloService _windowsHello;
    private readonly IProtectedClipboardService _protectedClipboard;
    private readonly IStartupRegistrationService _startupRegistration;
    private readonly bool _ownsClipboard;
    private readonly Dictionary<string, ItemLocalBindingOverlay> _itemBindingOverlays = new(StringComparer.Ordinal);
    private const int OpacitySaveDelayMs = 200;
    private readonly object _configSaveLock = new();
    private Timer? _opacitySaveTimer;
    private long _opacitySaveDeadline;
    private DesktopConfigData? _pendingConfig;
    private bool _suppressConfigSave;
    private bool _disposed;

    public VaultSessionService(
        MatchingRuleEngine matchingEngine,
        TotpService totpService,
        string? dataDirectory = null,
        IWindowsHelloService? windowsHelloService = null,
        IProtectedClipboardService? protectedClipboardService = null,
        IStartupRegistrationService? startupRegistrationService = null)
        : this(matchingEngine, totpService,
            new LocalConfigStore(string.IsNullOrWhiteSpace(dataDirectory) ? NativeCoreBridge.ResolveDefaultDataDirectory() : dataDirectory),
            null, windowsHelloService, protectedClipboardService, startupRegistrationService)
    {
    }

    internal VaultSessionService(
        MatchingRuleEngine matchingEngine,
        TotpService totpService,
        LocalConfigStore configStore,
        DesktopConfigData? initialConfig,
        IWindowsHelloService? windowsHelloService = null,
        IProtectedClipboardService? protectedClipboardService = null,
        IStartupRegistrationService? startupRegistrationService = null)
    {
        _matchingEngine = matchingEngine;
        _totpService = totpService;
        _configStore = configStore;
        string resolvedDir = configStore.DataDirectory;
        _windowsHello = windowsHelloService ?? WindowsHelloService.CreateDefault();
        if (protectedClipboardService is not null)
        {
            _protectedClipboard = protectedClipboardService;
            _ownsClipboard = false;
        }
        else
        {
            _protectedClipboard = new WindowsProtectedClipboardService();
            _ownsClipboard = true;
        }

        _startupRegistration = startupRegistrationService ?? new WindowsStartupRegistrationService();

        LoadPersistedConfig(initialConfig ?? _configStore.Load());

        try
        {
            _coreBridge = new NativeCoreBridge(resolvedDir);
            var snapshot = _coreBridge.GetState();
            SessionState = snapshot.State;
            CoreVersion = snapshot.Version;
            if (snapshot.State != CoreVaultState.LoggedOut)
            {
                CurrentEmail = snapshot.Email ?? string.Empty;
                CurrentDisplayName = snapshot.DisplayName?.Trim() ?? string.Empty;
                CurrentServerUrl = string.IsNullOrWhiteSpace(snapshot.ServerUrl)
                    ? OfficialBitwardenUsUrl
                    : snapshot.ServerUrl;
                ActiveKdf = snapshot.ActiveKdf;
                IsWindowsHelloEnrolled = _coreBridge.HasDeviceUnlock();
            }
            else
            {
                CurrentEmail = string.Empty;
        CurrentDisplayName = string.Empty;
                CurrentServerUrl = OfficialBitwardenUsUrl;
                ActiveKdf = null;
                IsWindowsHelloEnrolled = false;
            }
        }
        catch (DllNotFoundException)
        {
            _coreBridge = null;
            CoreVersion = "0.1.0";
            SessionState = CoreVaultState.LoggedOut;
            CurrentEmail = string.Empty;
        CurrentDisplayName = string.Empty;
            CurrentServerUrl = OfficialBitwardenUsUrl;
            ActiveKdf = null;
            IsWindowsHelloEnrolled = false;
        }
        catch (NativeCoreException)
        {
            _coreBridge = null;
            CoreVersion = "0.1.0";
            SessionState = CoreVaultState.LoggedOut;
            CurrentEmail = string.Empty;
        CurrentDisplayName = string.Empty;
            CurrentServerUrl = OfficialBitwardenUsUrl;
            ActiveKdf = null;
            IsWindowsHelloEnrolled = false;
        }

        Settings.PropertyChanged += OnSettingsPropertyChanged;
    }

    public event EventHandler? SessionLocked;

    public event EventHandler? SessionUnlocked;

    public event EventHandler? ItemsOrBindingsChanged;

    public NativeCoreBridge? CoreBridge => _coreBridge;

    public LocalConfigStore ConfigStore => _configStore;

    public IWindowsHelloService WindowsHello => _windowsHello;

    public IProtectedClipboardService ProtectedClipboard => _protectedClipboard;

    public IStartupRegistrationService StartupRegistration => _startupRegistration;

    public bool HasNativeCore => _coreBridge is not null;

    public string CoreVersion { get; private set; }

    public CoreVaultState SessionState { get; internal set; } = CoreVaultState.LoggedOut;

    public bool IsWindowsHelloEnrolled { get; private set; }

    public bool IsWindowsHelloAvailable { get; private set; }

    public string CurrentEmail { get; private set; } = string.Empty;

    public string CurrentDisplayName { get; private set; } = string.Empty;

    public string CurrentServerUrl { get; private set; } = OfficialBitwardenUsUrl;

    public ActiveKdfInfo? ActiveKdf { get; private set; }

    public DateTimeOffset? LastSyncedAt { get; private set; }

    public AppSettingsModel Settings { get; } = new();

    public ObservableCollection<VaultItemModel> Items { get; } = [];

    public ObservableCollection<CoreFolderInfo> Folders { get; } = [];

    public ObservableCollection<CoreOrganizationInfo> Organizations { get; } = [];

    public ObservableCollection<CoreCollectionInfo> Collections { get; } = [];

    public ObservableCollection<DesktopAppRuleModel> DesktopApps { get; } = [];

    public string UserInitial => ResolveUserInitial(
        !string.IsNullOrWhiteSpace(CurrentDisplayName) ? CurrentDisplayName : CurrentEmail);

    public bool HasUserInitial => !string.IsNullOrEmpty(UserInitial);

    public static string ResolveUserInitial(string? emailOrName)
    {
        if (string.IsNullOrWhiteSpace(emailOrName))
        {
            return string.Empty;
        }

        char first = emailOrName.Trim()[0];
        return char.IsLetter(first) ? char.ToUpperInvariant(first).ToString() : string.Empty;
    }

    public string GetAccountKey()
    {
        string email = string.IsNullOrWhiteSpace(CurrentEmail) ? "default" : CurrentEmail.Trim().ToLowerInvariant();
        string server = string.IsNullOrWhiteSpace(CurrentServerUrl) ? OfficialBitwardenUrl : CurrentServerUrl.Trim().ToLowerInvariant();
        return $"{email}|{server}";
    }

    public async Task<WindowsHelloAvailability> RefreshWindowsHelloAvailabilityAsync(CancellationToken ct = default)
    {
        try
        {
            var availability = await _windowsHello.CheckAvailabilityAsync(ct).ConfigureAwait(false);
            IsWindowsHelloAvailable = availability.IsAvailable;
            return availability;
        }
        catch
        {
            IsWindowsHelloAvailable = false;
            return new WindowsHelloAvailability(false, DeviceUnlockProtectionTier.Unavailable, "Unavailable");
        }
    }

    public void SaveConfig() => SaveConfig(deferOpacity: false);

    private DesktopConfigData? CaptureConfig()
    {
        try
        {
            return new DesktopConfigData
            {
                Settings = AppSettingsSnapshot.FromModel(Settings),
                DesktopAppRules = DesktopApps
                    .Select(a => DesktopAppRuleSnapshot.FromModel(a, isCustom: !BuiltInAppIds.Contains(a.Id)))
                    .ToList(),
                ItemBindings = new Dictionary<string, ItemLocalBindingOverlay>(_itemBindingOverlays, StringComparer.Ordinal)
            };
        }
        catch
        {
            // A failed capture must not leave an older snapshot queued for writing.
            return null;
        }
    }

    private void SaveConfig(bool deferOpacity)
    {
        lock (_configSaveLock)
        {
            if (_suppressConfigSave || _disposed)
            {
                return;
            }

            if (!deferOpacity)
            {
                _opacitySaveTimer?.Change(Timeout.Infinite, Timeout.Infinite);
                _pendingConfig = CaptureConfig();
                FlushPendingConfigLocked();
                return;
            }

            // Snapshot observable collections on the calling thread once per drag.
            // Only the two live slider values can change without an immediate save.
            _pendingConfig ??= CaptureConfig();
            if (_pendingConfig is null)
            {
                return;
            }

            _pendingConfig.Settings.BackgroundAmbienceOpacity = Settings.BackgroundAmbienceOpacity;
            _pendingConfig.Settings.LauncherPanelOpacity = Settings.LauncherPanelOpacity;
            _opacitySaveDeadline = Environment.TickCount64 + OpacitySaveDelayMs;
            _opacitySaveTimer ??= new Timer(OnOpacitySaveTimer);
            _opacitySaveTimer.Change(OpacitySaveDelayMs, Timeout.Infinite);
        }
    }

    private void OnOpacitySaveTimer(object? state)
    {
        lock (_configSaveLock)
        {
            if (_pendingConfig is null)
            {
                return;
            }

            // A previous callback might already have been queued when the timer was reset.
            long remaining = _opacitySaveDeadline - Environment.TickCount64;
            if (remaining > 0)
            {
                _opacitySaveTimer?.Change(remaining, Timeout.Infinite);
                return;
            }

            FlushPendingConfigLocked();
        }
    }

    private void FlushPendingConfigLocked()
    {
        if (_pendingConfig is not { } config)
        {
            return;
        }

        _pendingConfig = null;
        try
        {
            _configStore.Save(config);
        }
        catch
        {
            // Best-effort persistence: never crash UI on transient I/O contention.
        }
    }

    public async Task<CoreOperationResult> UnlockWithMasterPasswordAsync(
        string password,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(password))
        {
            return new CoreOperationResult(
                false,
                SessionState,
                CurrentEmail,
                CurrentServerUrl,
                Items.Count,
                "KM-EMPTY-PASSWORD",
                "master password is required",
                Array.Empty<string>());
        }

        if (_coreBridge is null)
        {
            return new CoreOperationResult(
                false,
                CoreVaultState.LoggedOut,
                null,
                null,
                0,
                "KM-CORE-UNAVAILABLE",
                "native core library is unavailable",
                Array.Empty<string>());
        }

        var nativeState = _coreBridge.GetState();
        if (nativeState.State == CoreVaultState.Locked)
        {
            var unlockResult = await _coreBridge.UnlockMasterAsync(password, cancellationToken);
            if (!unlockResult.Ok)
            {
                return unlockResult;
            }

            SessionState = CoreVaultState.Unlocked;
            CurrentEmail = unlockResult.Email ?? nativeState.Email ?? CurrentEmail;
        CurrentDisplayName = nativeState.DisplayName?.Trim() ?? CurrentDisplayName;
            CurrentServerUrl = unlockResult.ServerUrl ?? nativeState.ServerUrl ?? CurrentServerUrl;
            var postLoginState = _coreBridge.GetState();
        ActiveKdf = postLoginState.ActiveKdf;
        CurrentDisplayName = postLoginState.DisplayName?.Trim() ?? string.Empty;
            IsWindowsHelloEnrolled = _coreBridge.HasDeviceUnlock();
            _ = _coreBridge.SetAutoLockMinutes((uint)Math.Max(0, Settings.AutoLockMinutes));
            LoadItemsFromNativeCore();
            LastSyncedAt = DateTimeOffset.Now;
            SessionUnlocked?.Invoke(this, EventArgs.Empty);
            return unlockResult;
        }

        return new CoreOperationResult(
            false,
            CoreVaultState.LoggedOut,
            null,
            null,
            0,
            "KM-NOT-LOGGED-IN",
            "not logged in",
            Array.Empty<string>());
    }

    public async Task<CoreOperationResult> UnlockWithWindowsHelloAsync(
        nint ownerHwnd = 0,
        CancellationToken cancellationToken = default)
    {
        if (_coreBridge is null)
        {
            return new CoreOperationResult(
                false,
                SessionState,
                CurrentEmail,
                CurrentServerUrl,
                Items.Count,
                "KM-CORE-UNAVAILABLE",
                "native core library is unavailable",
                Array.Empty<string>());
        }

        byte[]? handle = _coreBridge.GetDeviceUnlockHandle();
        if (handle is null || handle.Length == 0)
        {
            return new CoreOperationResult(
                false,
                SessionState,
                CurrentEmail,
                CurrentServerUrl,
                Items.Count,
                "KM-DEVICE-UNLOCK-NOT-CONFIGURED",
                "device unlock is not configured",
                Array.Empty<string>());
        }

        WindowsHelloUnlockResult helloResult = await _windowsHello
            .UnlockAsync(GetAccountKey(), handle, ownerHwnd, cancellationToken);

        if (!helloResult.Ok || helloResult.Secret is null || helloResult.Secret.Length == 0)
        {
            string code = helloResult.FailureReason switch
            {
                DeviceUnlockFailureReason.UserCanceled => "KM-HELLO-CANCELED",
                DeviceUnlockFailureReason.Unavailable => "KM-HELLO-UNAVAILABLE",
                DeviceUnlockFailureReason.KeyInvalidated => "KM-DEVICE-UNLOCK-INVALID",
                _ => "KM-HELLO-FAILED"
            };
            return new CoreOperationResult(
                false,
                SessionState,
                CurrentEmail,
                CurrentServerUrl,
                Items.Count,
                code,
                helloResult.ErrorMessage ?? "Windows Hello unlock failed",
                Array.Empty<string>());
        }

        try
        {
            var unlockResult = await _coreBridge.UnlockWithDeviceAsync(helloResult.Secret, cancellationToken);
            if (!unlockResult.Ok)
            {
                return unlockResult;
            }

            SessionState = CoreVaultState.Unlocked;
            CurrentEmail = unlockResult.Email ?? CurrentEmail;
            CurrentServerUrl = unlockResult.ServerUrl ?? CurrentServerUrl;
            var postLoginState = _coreBridge.GetState();
        ActiveKdf = postLoginState.ActiveKdf;
        CurrentDisplayName = postLoginState.DisplayName?.Trim() ?? string.Empty;
            IsWindowsHelloEnrolled = _coreBridge.HasDeviceUnlock();
            _ = _coreBridge.SetAutoLockMinutes((uint)Math.Max(0, Settings.AutoLockMinutes));
            LoadItemsFromNativeCore();
            LastSyncedAt = DateTimeOffset.Now;
            SessionUnlocked?.Invoke(this, EventArgs.Empty);
            return unlockResult;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(helloResult.Secret);
        }
    }

    public async Task<CoreOperationResult> EnableWindowsHelloAsync(
        string masterPassword,
        nint ownerHwnd = 0,
        CancellationToken cancellationToken = default)
    {
        if (_coreBridge is null || SessionState != CoreVaultState.Unlocked)
        {
            return new CoreOperationResult(
                false,
                SessionState,
                CurrentEmail,
                CurrentServerUrl,
                Items.Count,
                "KM-LOCKED",
                "vault must be unlocked",
                Array.Empty<string>());
        }

        if (string.IsNullOrWhiteSpace(masterPassword))
        {
            return new CoreOperationResult(
                false,
                SessionState,
                CurrentEmail,
                CurrentServerUrl,
                Items.Count,
                "KM-EMPTY-PASSWORD",
                "master password is required",
                Array.Empty<string>());
        }

        WindowsHelloEnrollResult enroll = await _windowsHello
            .EnrollAsync(GetAccountKey(), ownerHwnd, cancellationToken);

        if (!enroll.Ok || enroll.Secret is null || enroll.Handle is null)
        {
            string code = enroll.FailureReason switch
            {
                DeviceUnlockFailureReason.UserCanceled => "KM-HELLO-CANCELED",
                DeviceUnlockFailureReason.Unavailable => "KM-HELLO-UNAVAILABLE",
                _ => "KM-HELLO-FAILED"
            };
            return new CoreOperationResult(
                false,
                SessionState,
                CurrentEmail,
                CurrentServerUrl,
                Items.Count,
                code,
                enroll.ErrorMessage ?? "Windows Hello enrollment failed",
                Array.Empty<string>());
        }

        try
        {
            var result = await _coreBridge.EnableDeviceUnlockAsync(
                enroll.Secret,
                enroll.Handle,
                masterPassword,
                cancellationToken);

            if (!result.Ok)
            {
                await _windowsHello.RemoveCredentialAsync(GetAccountKey(), cancellationToken);
                return result;
            }

            IsWindowsHelloEnrolled = true;
            Settings.EnableWindowsHello = true;
            SaveConfig();
            return result;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(enroll.Secret);
        }
    }

    public async Task<CoreOperationResult> DisableWindowsHelloAsync(CancellationToken cancellationToken = default)
    {
        CoreOperationResult result = new(
            true,
            SessionState,
            CurrentEmail,
            CurrentServerUrl,
            Items.Count,
            null,
            null,
            Array.Empty<string>());

        if (_coreBridge is not null && SessionState == CoreVaultState.Unlocked)
        {
            result = _coreBridge.DisableDeviceUnlock();
        }

        await _windowsHello.RemoveCredentialAsync(GetAccountKey(), cancellationToken);
        IsWindowsHelloEnrolled = false;
        Settings.EnableWindowsHello = false;
        SaveConfig();
        return result;
    }

    public Task<CoreOperationResult> ApplyAutoLockMinutesAsync(int minutes)
    {
        int clamped = Math.Max(0, minutes);
        Settings.AutoLockMinutes = clamped;
        SaveConfig();

        if (_coreBridge is not null && SessionState == CoreVaultState.Unlocked)
        {
            return Task.FromResult(_coreBridge.SetAutoLockMinutes((uint)clamped));
        }

        return Task.FromResult(new CoreOperationResult(
            true,
            SessionState,
            CurrentEmail,
            CurrentServerUrl,
            Items.Count,
            null,
            null,
            Array.Empty<string>(),
            AutoLockMinutes: (uint)clamped));
    }

    public bool ApplyLaunchOnStartup(bool enabled)
    {
        bool ok = !OperatingSystem.IsWindows() || _startupRegistration.SetEnabled(enabled);
        if (ok)
        {
            Settings.LaunchAtStartup = enabled;
            SaveConfig();
        }

        return ok;
    }

    public async Task<CoreOperationResult> RequestEmailCodeAsync(
        string serverUrl,
        string email,
        string password,
        KdfLoginConfig? kdfConfig = null,
        CancellationToken cancellationToken = default)
    {
        if (_coreBridge is null)
        {
            return new CoreOperationResult(
                false,
                SessionState,
                CurrentEmail,
                CurrentServerUrl,
                Items.Count,
                "KM-CORE-UNAVAILABLE",
                "native core library is unavailable",
                Array.Empty<string>());
        }

        return await _coreBridge.RequestEmailCodeAsync(serverUrl, email, password, kdfConfig, cancellationToken);
    }

    public async Task<CoreOperationResult> LoginAndSyncAsync(
        string serverUrl,
        string email,
        string password,
        string? twoFactorCode = null,
        KdfLoginConfig? kdfConfig = null,
        CancellationToken cancellationToken = default)
    {
        if (_coreBridge is null)
        {
            return new CoreOperationResult(
                false,
                SessionState,
                CurrentEmail,
                CurrentServerUrl,
                Items.Count,
                "KM-CORE-UNAVAILABLE",
                "native core library is unavailable",
                Array.Empty<string>());
        }

        var result = await _coreBridge.LoginPasswordAsync(serverUrl, email, password, twoFactorCode, kdfConfig, cancellationToken);
        if (!result.Ok)
        {
            return result;
        }

        SessionState = CoreVaultState.Unlocked;
        CurrentEmail = result.Email ?? email.Trim();
        CurrentServerUrl = result.ServerUrl ?? serverUrl.Trim();
        var postLoginState = _coreBridge.GetState();
        ActiveKdf = postLoginState.ActiveKdf;
        CurrentDisplayName = postLoginState.DisplayName?.Trim() ?? string.Empty;
        IsWindowsHelloEnrolled = _coreBridge.HasDeviceUnlock();
        _ = _coreBridge.SetAutoLockMinutes((uint)Math.Max(0, Settings.AutoLockMinutes));
        LoadItemsFromNativeCore();
        LastSyncedAt = DateTimeOffset.Now;
        SessionUnlocked?.Invoke(this, EventArgs.Empty);
        return result;
    }

    public async Task<CoreOperationResult> SyncReadonlyAsync(CancellationToken cancellationToken = default)
    {
        if (_coreBridge is null)
        {
            return new CoreOperationResult(
                false,
                SessionState,
                CurrentEmail,
                CurrentServerUrl,
                Items.Count,
                "KM-CORE-UNAVAILABLE",
                "native core library is unavailable",
                Array.Empty<string>());
        }

        var result = await _coreBridge.SyncReadonlyAsync(cancellationToken);
        if (result.Ok)
        {
            var syncedState = _coreBridge.GetState();
            CurrentDisplayName = syncedState.DisplayName?.Trim() ?? CurrentDisplayName;
            LoadItemsFromNativeCore();
            LastSyncedAt = DateTimeOffset.Now;
        }

        return result;
    }

    public async Task<CoreItemDetail?> LoadItemDetailAsync(
        string itemId,
        CancellationToken cancellationToken = default)
    {
        if (SessionState != CoreVaultState.Unlocked || string.IsNullOrWhiteSpace(itemId))
        {
            return null;
        }

        var item = Items.FirstOrDefault(i => string.Equals(i.Id, itemId, StringComparison.Ordinal));
        if (item is null || !item.IsFromNativeCore || _coreBridge is null)
        {
            return null;
        }

        var detailResult = await Task.Run(() => _coreBridge.GetItemDetail(itemId), cancellationToken);
        if (!detailResult.Ok || detailResult.Item is null)
        {
            return null;
        }

        CoreItemDetail detail = detailResult.Item;
        item.Name = detail.Name;
        item.IsFavorite = detail.Favorite;
        item.IsTrashed = detail.Trashed;
        item.IsShared = detail.Shared;
        item.FolderId = detail.FolderId;
        item.FolderName = detail.FolderName;
        item.OrganizationId = detail.OrganizationId;
        item.OrganizationName = detail.OrganizationName;
        item.CanEdit = detail.CanEdit;
        item.CanViewPassword = detail.CanViewPassword;
        item.CollectionIds.Clear();
        if (detail.CollectionIds is not null)
        {
            foreach (string colId in detail.CollectionIds)
            {
                item.CollectionIds.Add(colId);
            }
        }

        item.Notes = detail.Notes ?? string.Empty;
        item.Username = detail.Username ?? string.Empty;
        item.Password = detail.CanViewPassword ? detail.Password : null;
        item.TotpSecret = detail.CanViewPassword ? detail.TotpUri : null;
        item.HasTotp = !string.IsNullOrWhiteSpace(detail.TotpUri) || !string.IsNullOrWhiteSpace(detail.TotpCode);

        if (detail.Card is not null)
        {
            item.CardHolder = detail.Card.CardholderName;
            item.CardNumber = detail.CanViewPassword ? detail.Card.Number : null;
            item.CardExpiration = FormatCardExpiration(detail.Card.ExpMonth, detail.Card.ExpYear);
            item.CardCvv = detail.CanViewPassword ? detail.Card.Code : null;
        }

        if (detail.CreationDate.HasValue)
        {
            item.CreatedAt = detail.CreationDate.Value;
        }

        if (detail.RevisionDate.HasValue)
        {
            item.UpdatedAt = detail.RevisionDate.Value;
        }

        item.UriRules.Clear();
        foreach (var uri in detail.Uris)
        {
            item.UriRules.Add(new UriRuleModel
            {
                Pattern = uri.Uri,
                MatchMode = MapCoreUriMatchMode(uri.MatchMode)
            });
        }

        ApplyLocalOverlay(item);
        return detail;
    }

    public async Task<CoreOperationResult> SaveVaultItemAsync(
        VaultItemModel item,
        bool isNew,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(item);

        if (_coreBridge is not null && (_coreBridge.GetState().State == CoreVaultState.Unlocked || item.IsFromNativeCore))
        {
            CoreOperationResult result;
            if (isNew)
            {
                var payload = BuildCreatePayload(item);
                result = await _coreBridge.CreateItemAsync(payload, cancellationToken);
            }
            else
            {
                var existing = Items.FirstOrDefault(i => string.Equals(i.Id, item.Id, StringComparison.Ordinal));
                var payload = BuildUpdatePayload(item, existing);
                result = await _coreBridge.UpdateItemAsync(item.Id, payload, cancellationToken);
            }

            if (!result.Ok)
            {
                return result;
            }

            string effectiveId = !string.IsNullOrWhiteSpace(result.ItemId) ? result.ItemId : item.Id;
            item.Id = effectiveId;
            SaveItemOverlay(item);
            LoadItemsFromNativeCore();
            return result;
        }

        AddOrUpdateVaultItem(item);
        return new CoreOperationResult(
            true,
            SessionState,
            CurrentEmail,
            CurrentServerUrl,
            Items.Count,
            null,
            null,
            Array.Empty<string>(),
            ItemId: item.Id);
    }

    public async Task<CoreOperationResult> ToggleFavoriteAsync(
        string itemId,
        CancellationToken cancellationToken = default)
    {
        var item = Items.FirstOrDefault(i => string.Equals(i.Id, itemId, StringComparison.Ordinal));
        if (item is null)
        {
            return new CoreOperationResult(false, SessionState, CurrentEmail, CurrentServerUrl, Items.Count, "KM-NOT-FOUND", "item not found", Array.Empty<string>());
        }

        bool nextFavorite = !item.IsFavorite;
        if (_coreBridge is not null && item.IsFromNativeCore)
        {
            var result = await _coreBridge.SetFavoriteAsync(itemId, nextFavorite, cancellationToken);
            if (result.Ok)
            {
                item.IsFavorite = nextFavorite;
                ItemsOrBindingsChanged?.Invoke(this, EventArgs.Empty);
            }

            return result;
        }

        item.IsFavorite = nextFavorite;
        ItemsOrBindingsChanged?.Invoke(this, EventArgs.Empty);
        return new CoreOperationResult(true, SessionState, CurrentEmail, CurrentServerUrl, Items.Count, null, null, Array.Empty<string>(), ItemId: itemId);
    }

    public async Task<CoreOperationResult> TrashItemAsync(
        string itemId,
        CancellationToken cancellationToken = default)
    {
        var existing = Items.FirstOrDefault(i => string.Equals(i.Id, itemId, StringComparison.Ordinal));
        if (_coreBridge is not null && (existing?.IsFromNativeCore == true || _coreBridge.GetState().State == CoreVaultState.Unlocked))
        {
            var result = await _coreBridge.TrashItemAsync(itemId, cancellationToken);
            if (result.Ok)
            {
                LoadItemsFromNativeCore();
            }

            return result;
        }

        MoveItemToTrash(itemId);
        return new CoreOperationResult(true, SessionState, CurrentEmail, CurrentServerUrl, Items.Count, null, null, Array.Empty<string>(), ItemId: itemId);
    }

    public async Task<CoreOperationResult> RestoreItemAsync(
        string itemId,
        CancellationToken cancellationToken = default)
    {
        var existing = Items.FirstOrDefault(i => string.Equals(i.Id, itemId, StringComparison.Ordinal));
        if (_coreBridge is not null && (existing?.IsFromNativeCore == true || _coreBridge.GetState().State == CoreVaultState.Unlocked))
        {
            var result = await _coreBridge.RestoreItemAsync(itemId, cancellationToken);
            if (result.Ok)
            {
                LoadItemsFromNativeCore();
            }

            return result;
        }

        RestoreItem(itemId);
        return new CoreOperationResult(true, SessionState, CurrentEmail, CurrentServerUrl, Items.Count, null, null, Array.Empty<string>(), ItemId: itemId);
    }

    public async Task<CoreOperationResult> DeleteItemPermanentlyAsync(
        string itemId,
        CancellationToken cancellationToken = default)
    {
        var existing = Items.FirstOrDefault(i => string.Equals(i.Id, itemId, StringComparison.Ordinal));
        if (_coreBridge is not null && (existing?.IsFromNativeCore == true || _coreBridge.GetState().State == CoreVaultState.Unlocked))
        {
            var result = await _coreBridge.DeleteItemAsync(itemId, cancellationToken);
            if (result.Ok)
            {
                _itemBindingOverlays.Remove(itemId);
                SaveConfig();
                LoadItemsFromNativeCore();
            }

            return result;
        }

        DeleteItemPermanently(itemId);
        return new CoreOperationResult(true, SessionState, CurrentEmail, CurrentServerUrl, Items.Count, null, null, Array.Empty<string>(), ItemId: itemId);
    }

    public LoginSecretResult TryTakeLoginSecret(string itemId)
    {
        if (SessionState != CoreVaultState.Unlocked)
        {
            return new LoginSecretResult(false, null, "KM-LOCKED", "vault is locked");
        }

        var item = Items.FirstOrDefault(i => string.Equals(i.Id, itemId, StringComparison.Ordinal));
        if (item is null)
        {
            return new LoginSecretResult(false, null, "KM-NOT-FOUND", "item not found");
        }

        if (item.IsFromNativeCore && _coreBridge is not null)
        {
            var nativeResult = _coreBridge.TakeLoginSecret(itemId);
            if (nativeResult.Ok && nativeResult.Lease is not null && !item.CanViewPassword)
            {
                // Defense-in-depth: never expose password or TOTP for hidden-password items.
                using (nativeResult.Lease)
                {
                    char[]? safeUser = nativeResult.Lease.CopyUsernameChars();
                    return new LoginSecretResult(true, new LoginSecretLease(safeUser, null, null), null, null);
                }
            }

            return nativeResult;
        }

        char[]? userChars = string.IsNullOrEmpty(item.Username) ? null : item.Username.ToCharArray();
        char[]? passChars = item.CanViewPassword && !string.IsNullOrEmpty(item.Password)
            ? item.Password.ToCharArray()
            : null;
        char[]? totpChars = item.CanViewPassword && item.HasTotp && !string.IsNullOrWhiteSpace(item.TotpSecret)
            ? _totpService.Compute(item.TotpSecret).Code.ToCharArray()
            : null;
        return new LoginSecretResult(true, new LoginSecretLease(userChars, passChars, totpChars), null, null);
    }

    public async Task<CoreFolderResult> CreateFolderAsync(
        string name,
        CancellationToken ct = default)
    {
        if (_coreBridge is null)
        {
            return new CoreFolderResult(false, null, "KM-CORE-UNAVAILABLE", "native core library is unavailable");
        }

        if (SessionState != CoreVaultState.Unlocked)
        {
            return new CoreFolderResult(false, null, "KM-LOCKED", "vault is locked");
        }

        var result = await _coreBridge.CreateFolderAsync(name, ct);
        if (result.Ok)
        {
            RefreshItemsAndDirectoryFromCore();
        }

        return result;
    }

    public async Task<CoreOperationResult> RenameFolderAsync(
        string folderId,
        string newName,
        CancellationToken ct = default)
    {
        if (_coreBridge is null)
        {
            return UnavailableOperationResult();
        }

        if (SessionState != CoreVaultState.Unlocked)
        {
            return LockedOperationResult();
        }

        var result = await _coreBridge.RenameFolderAsync(folderId, newName, ct);
        if (result.Ok)
        {
            RefreshItemsAndDirectoryFromCore();
        }

        return result;
    }

    public async Task<CoreOperationResult> DeleteFolderAsync(
        string folderId,
        CancellationToken ct = default)
    {
        if (_coreBridge is null)
        {
            return UnavailableOperationResult();
        }

        if (SessionState != CoreVaultState.Unlocked)
        {
            return LockedOperationResult();
        }

        var result = await _coreBridge.DeleteFolderAsync(folderId, ct);
        if (result.Ok)
        {
            RefreshItemsAndDirectoryFromCore();
        }

        return result;
    }

    public async Task<CoreBatchOperationResult> MoveItemsToFolderAsync(
        IReadOnlyList<string> itemIds,
        string? folderId,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(itemIds);
        if (_coreBridge is null)
        {
            return new CoreBatchOperationResult(false, 0, "KM-CORE-UNAVAILABLE", "native core library is unavailable");
        }

        if (SessionState != CoreVaultState.Unlocked)
        {
            return new CoreBatchOperationResult(false, 0, "KM-LOCKED", "vault is locked");
        }

        var result = await _coreBridge.MoveItemsToFolderAsync(itemIds, folderId, ct);
        if (result.Ok)
        {
            RefreshItemsAndDirectoryFromCore();
        }

        return result;
    }

    public async Task<CoreOperationResult> UpdateItemCollectionsAsync(
        string itemId,
        IReadOnlyList<string> collectionIds,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(collectionIds);
        if (_coreBridge is null)
        {
            return UnavailableOperationResult();
        }

        if (SessionState != CoreVaultState.Unlocked)
        {
            return LockedOperationResult();
        }

        var result = await _coreBridge.UpdateItemCollectionsAsync(itemId, collectionIds, ct);
        if (result.Ok)
        {
            RefreshItemsAndDirectoryFromCore();
        }

        return result;
    }

    public async Task<CoreBatchOperationResult> ShareItemsToOrganizationAsync(
        IReadOnlyList<string> itemIds,
        string organizationId,
        IReadOnlyList<string> collectionIds,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(itemIds);
        ArgumentNullException.ThrowIfNull(collectionIds);
        if (_coreBridge is null)
        {
            return new CoreBatchOperationResult(false, 0, "KM-CORE-UNAVAILABLE", "native core library is unavailable");
        }

        if (SessionState != CoreVaultState.Unlocked)
        {
            return new CoreBatchOperationResult(false, 0, "KM-LOCKED", "vault is locked");
        }

        var result = await _coreBridge.ShareItemsAsync(itemIds, organizationId, collectionIds, ct);
        if (result.Ok)
        {
            RefreshItemsAndDirectoryFromCore();
        }

        return result;
    }

    public async Task<CoreBatchOperationResult> CloneItemsToPersonalAsync(
        IReadOnlyList<string> itemIds,
        string? targetFolderId,
        bool trashOriginals,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(itemIds);
        if (_coreBridge is null)
        {
            return new CoreBatchOperationResult(false, 0, "KM-CORE-UNAVAILABLE", "native core library is unavailable");
        }

        if (SessionState != CoreVaultState.Unlocked)
        {
            return new CoreBatchOperationResult(false, 0, "KM-LOCKED", "vault is locked");
        }

        var result = await _coreBridge.CloneItemsToPersonalAsync(itemIds, targetFolderId, trashOriginals, ct);
        if (result.Ok)
        {
            RefreshItemsAndDirectoryFromCore();
        }

        return result;
    }

    public async Task<CoreBatchOperationResult> ShareFolderToOrganizationAsync(
        string sourceFolderId,
        string organizationId,
        string? targetParentCollectionId,
        bool createMatchingSubcollection,
        bool deleteSourceFolderIfEmpty,
        CancellationToken ct = default)
    {
        if (_coreBridge is null)
        {
            return new CoreBatchOperationResult(false, 0, "KM-CORE-UNAVAILABLE", "native core library is unavailable");
        }

        if (SessionState != CoreVaultState.Unlocked)
        {
            return new CoreBatchOperationResult(false, 0, "KM-LOCKED", "vault is locked");
        }

        var sourceFolder = Folders.FirstOrDefault(f =>
            string.Equals(f.Id, sourceFolderId, StringComparison.OrdinalIgnoreCase));
        if (sourceFolder is null)
        {
            return new CoreBatchOperationResult(false, 0, "KM-NOT-FOUND", "source folder not found");
        }

        string normalizedSourcePath = VaultTreeBuilder.CombinePath(null, sourceFolder.Name);
        string childPrefix = normalizedSourcePath + "/";
        var subtreeFolderIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { sourceFolder.Id };
        foreach (var folder in Folders)
        {
            string normalized = VaultTreeBuilder.CombinePath(null, folder.Name);
            if (normalized.StartsWith(childPrefix, StringComparison.OrdinalIgnoreCase))
            {
                subtreeFolderIds.Add(folder.Id);
            }
        }

        var personalItemIds = Items
            .Where(i => !i.IsTrashed
                && i.IsPersonal
                && !string.IsNullOrWhiteSpace(i.FolderId)
                && subtreeFolderIds.Contains(i.FolderId))
            .Select(i => i.Id)
            .Distinct(StringComparer.Ordinal)
            .ToList();

        CoreCollectionInfo? parentCollection = string.IsNullOrWhiteSpace(targetParentCollectionId)
            ? null
            : Collections.FirstOrDefault(c =>
                string.Equals(c.Id, targetParentCollectionId, StringComparison.OrdinalIgnoreCase)
                && string.Equals(c.OrganizationId, organizationId, StringComparison.OrdinalIgnoreCase));

        string targetCollectionId;
        if (createMatchingSubcollection)
        {
            (_, string leafName) = VaultTreeBuilder.SplitParentAndLeaf(sourceFolder.Name);
            string targetColName = VaultTreeBuilder.CombinePath(parentCollection?.Name, leafName);
            if (string.IsNullOrWhiteSpace(targetColName))
            {
                return new CoreBatchOperationResult(false, 0, "KM-INVALID-INPUT", "target collection name cannot be empty");
            }

            var existingCollection = Collections.FirstOrDefault(c =>
                string.Equals(c.OrganizationId, organizationId, StringComparison.OrdinalIgnoreCase)
                && string.Equals(
                    VaultTreeBuilder.CombinePath(null, c.Name),
                    targetColName,
                    StringComparison.OrdinalIgnoreCase));

            if (existingCollection is not null)
            {
                targetCollectionId = existingCollection.Id;
            }
            else
            {
                var accessUsers = new List<CoreCollectionAccessUser>();
                if (!string.IsNullOrWhiteSpace(CurrentEmail))
                {
                    var usersRes = await _coreBridge.ListOrganizationUsersAsync(organizationId, ct);
                    if (usersRes.Ok)
                    {
                        var selfUser = usersRes.Users.FirstOrDefault(u =>
                            string.Equals(u.Email, CurrentEmail, StringComparison.OrdinalIgnoreCase));
                        if (selfUser is not null && !string.IsNullOrWhiteSpace(selfUser.Id))
                        {
                            accessUsers.Add(CoreCollectionAccessUser.FromPermissionLevel(
                                selfUser.Id,
                                CollectionPermissionLevel.Manage));
                        }
                    }
                }

                var createdCol = await _coreBridge.CreateCollectionAsync(organizationId, targetColName, accessUsers, ct);
                if (!createdCol.Ok || createdCol.Collection is null)
                {
                    return new CoreBatchOperationResult(
                        false,
                        0,
                        createdCol.ErrorCode ?? "KM-COLLECTION-CREATE-FAILED",
                        createdCol.Message ?? "failed to create target collection");
                }

                targetCollectionId = createdCol.Collection.Id;
            }
        }
        else
        {
            if (string.IsNullOrWhiteSpace(targetParentCollectionId))
            {
                return new CoreBatchOperationResult(false, 0, "KM-INVALID-INPUT", "target collection is required");
            }

            targetCollectionId = targetParentCollectionId;
        }

        int affectedCount = 0;
        if (personalItemIds.Count > 0)
        {
            var shareRes = await _coreBridge.ShareItemsAsync(
                personalItemIds,
                organizationId,
                [targetCollectionId],
                ct);
            if (!shareRes.Ok)
            {
                RefreshItemsAndDirectoryFromCore();
                return shareRes;
            }

            affectedCount = shareRes.AffectedCount;
        }

        RefreshItemsAndDirectoryFromCore();

        if (deleteSourceFolderIfEmpty)
        {
            bool stillReferenced = Items.Any(i =>
                !string.IsNullOrWhiteSpace(i.FolderId)
                && string.Equals(i.FolderId, sourceFolder.Id, StringComparison.OrdinalIgnoreCase));
            if (!stillReferenced)
            {
                _ = await _coreBridge.DeleteFolderAsync(sourceFolder.Id, ct);
                RefreshItemsAndDirectoryFromCore();
            }
        }

        return new CoreBatchOperationResult(true, affectedCount);
    }

    public async Task<CoreBatchOperationResult> MirrorCollectionSubtreeToFoldersAsync(
        string organizationId,
        string rootCollectionPath,
        IReadOnlyList<string> subtreeCollectionIds,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(subtreeCollectionIds);
        if (_coreBridge is null)
        {
            return new CoreBatchOperationResult(false, 0, "KM-CORE-UNAVAILABLE", "native core library is unavailable");
        }

        if (SessionState != CoreVaultState.Unlocked)
        {
            return new CoreBatchOperationResult(false, 0, "KM-LOCKED", "vault is locked");
        }

        var idSet = new HashSet<string>(
            subtreeCollectionIds.Where(id => !string.IsNullOrWhiteSpace(id)),
            StringComparer.OrdinalIgnoreCase);

        var targetCollections = Collections
            .Where(c => idSet.Contains(c.Id)
                && (string.IsNullOrWhiteSpace(organizationId)
                    || string.Equals(c.OrganizationId, organizationId, StringComparison.OrdinalIgnoreCase)))
            .OrderBy(c => c.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (targetCollections.Count == 0)
        {
            return new CoreBatchOperationResult(false, 0, "KM-NOT-FOUND", "no collections found in subtree");
        }

        var folderIdByPath = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var folder in Folders)
        {
            string normalized = VaultTreeBuilder.CombinePath(null, folder.Name);
            if (!string.IsNullOrEmpty(normalized) && !folderIdByPath.ContainsKey(normalized))
            {
                folderIdByPath[normalized] = folder.Id;
            }
        }

        var collectionToFolderId = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var collectionPathById = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (var col in targetCollections)
        {
            string normalizedPath = VaultTreeBuilder.CombinePath(null, col.Name);
            if (string.IsNullOrEmpty(normalizedPath))
            {
                normalizedPath = VaultTreeBuilder.CombinePath(null, rootCollectionPath);
            }

            if (string.IsNullOrEmpty(normalizedPath))
            {
                continue;
            }

            collectionPathById[col.Id] = normalizedPath;

            if (!folderIdByPath.TryGetValue(normalizedPath, out string? folderId))
            {
                var created = await _coreBridge.CreateFolderAsync(normalizedPath, ct);
                if (!created.Ok || created.Folder is null)
                {
                    RefreshItemsAndDirectoryFromCore();
                    return new CoreBatchOperationResult(
                        false,
                        0,
                        created.ErrorCode ?? "KM-FOLDER-CREATE-FAILED",
                        created.Message ?? "failed to create mirror folder");
                }

                folderId = created.Folder.Id;
                folderIdByPath[normalizedPath] = folderId;
            }

            collectionToFolderId[col.Id] = folderId;
        }

        var itemsByTargetFolder = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in Items)
        {
            if (item.IsTrashed || item.CollectionIds.Count == 0)
            {
                continue;
            }

            string? bestColId = item.CollectionIds
                .Where(cid => collectionToFolderId.ContainsKey(cid))
                .OrderByDescending(cid => collectionPathById.TryGetValue(cid, out var p) ? p.Length : 0)
                .ThenBy(cid => collectionPathById.TryGetValue(cid, out var p) ? p : cid, StringComparer.OrdinalIgnoreCase)
                .FirstOrDefault();

            if (bestColId is null)
            {
                continue;
            }

            string targetFolderId = collectionToFolderId[bestColId];
            if (string.Equals(item.FolderId, targetFolderId, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (!itemsByTargetFolder.TryGetValue(targetFolderId, out var batch))
            {
                batch = [];
                itemsByTargetFolder[targetFolderId] = batch;
            }

            batch.Add(item.Id);
        }

        int totalAffected = 0;
        foreach (var (targetFolderId, batchItemIds) in itemsByTargetFolder)
        {
            if (batchItemIds.Count == 0)
            {
                continue;
            }

            var moveRes = await _coreBridge.MoveItemsToFolderAsync(batchItemIds, targetFolderId, ct);
            if (!moveRes.Ok)
            {
                RefreshItemsAndDirectoryFromCore();
                return new CoreBatchOperationResult(false, totalAffected, moveRes.ErrorCode, moveRes.Message);
            }

            totalAffected += moveRes.AffectedCount;
        }

        RefreshItemsAndDirectoryFromCore();
        return new CoreBatchOperationResult(true, totalAffected);
    }

    public async Task<CoreOrgUsersResult> ListOrganizationUsersAsync(
        string organizationId,
        CancellationToken ct = default)
    {
        if (_coreBridge is null)
        {
            return new CoreOrgUsersResult(false, Array.Empty<CoreOrgUserInfo>(), "KM-CORE-UNAVAILABLE", "native core library is unavailable");
        }

        if (SessionState != CoreVaultState.Unlocked)
        {
            return new CoreOrgUsersResult(false, Array.Empty<CoreOrgUserInfo>(), "KM-LOCKED", "vault is locked");
        }

        return await _coreBridge.ListOrganizationUsersAsync(organizationId, ct);
    }

    public async Task<CoreCollectionDetailsResult> GetCollectionDetailsAsync(
        string organizationId,
        string collectionId,
        CancellationToken ct = default)
    {
        if (_coreBridge is null)
        {
            return new CoreCollectionDetailsResult(false, null, "KM-CORE-UNAVAILABLE", "native core library is unavailable");
        }

        if (SessionState != CoreVaultState.Unlocked)
        {
            return new CoreCollectionDetailsResult(false, null, "KM-LOCKED", "vault is locked");
        }

        return await _coreBridge.GetCollectionDetailsAsync(organizationId, collectionId, ct);
    }

    public async Task<CoreCollectionResult> CreateCollectionAsync(
        string organizationId,
        string name,
        IReadOnlyList<CoreCollectionAccessUser> users,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(users);
        if (_coreBridge is null)
        {
            return new CoreCollectionResult(false, null, "KM-CORE-UNAVAILABLE", "native core library is unavailable");
        }

        if (SessionState != CoreVaultState.Unlocked)
        {
            return new CoreCollectionResult(false, null, "KM-LOCKED", "vault is locked");
        }

        var result = await _coreBridge.CreateCollectionAsync(organizationId, name, users, ct);
        if (result.Ok)
        {
            RefreshItemsAndDirectoryFromCore();
        }

        return result;
    }

    public async Task<CoreOperationResult> UpdateCollectionAsync(
        string organizationId,
        string collectionId,
        string name,
        IReadOnlyList<CoreCollectionAccessUser> users,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(users);
        if (_coreBridge is null)
        {
            return UnavailableOperationResult();
        }

        if (SessionState != CoreVaultState.Unlocked)
        {
            return LockedOperationResult();
        }

        var result = await _coreBridge.UpdateCollectionAsync(organizationId, collectionId, name, users, ct);
        if (result.Ok)
        {
            RefreshItemsAndDirectoryFromCore();
        }

        return result;
    }

    public async Task<CoreOperationResult> DeleteCollectionAsync(
        string organizationId,
        string collectionId,
        CancellationToken ct = default)
    {
        if (_coreBridge is null)
        {
            return UnavailableOperationResult();
        }

        if (SessionState != CoreVaultState.Unlocked)
        {
            return LockedOperationResult();
        }

        var result = await _coreBridge.DeleteCollectionAsync(organizationId, collectionId, ct);
        if (result.Ok)
        {
            RefreshItemsAndDirectoryFromCore();
        }

        return result;
    }

    public void RefreshDirectoryFromCore()
    {
        Folders.Clear();
        Organizations.Clear();
        Collections.Clear();

        if (_coreBridge is null)
        {
            return;
        }

        var dir = _coreBridge.GetDirectory();
        if (!dir.Ok)
        {
            return;
        }

        foreach (var folder in dir.Folders)
        {
            Folders.Add(folder);
        }

        foreach (var org in dir.Organizations)
        {
            Organizations.Add(org);
        }

        foreach (var col in dir.Collections)
        {
            Collections.Add(col);
        }
    }

    public void Lock()
    {
        _coreBridge?.Lock();
        _protectedClipboard.ClearNowIfOwned();
        SessionState = CoreVaultState.Locked;

        foreach (var item in Items)
        {
            item.ClearSecrets();
        }

        Items.Clear();
        ClearDirectoryCollections();
        ItemsOrBindingsChanged?.Invoke(this, EventArgs.Empty);
        SessionLocked?.Invoke(this, EventArgs.Empty);
    }

    public async Task SignOutAsync(CancellationToken cancellationToken = default)
    {
        string accountKey = GetAccountKey();
        _protectedClipboard.ClearNowIfOwned();

        if (_coreBridge is not null)
        {
            _ = await _coreBridge.LogoutAsync(cancellationToken);
        }

        await _windowsHello.RemoveCredentialAsync(accountKey, cancellationToken);

        foreach (var item in Items)
        {
            item.ClearSecrets();
        }

        Items.Clear();
        ClearDirectoryCollections();
        IsWindowsHelloEnrolled = false;
        ActiveKdf = null;
        CurrentEmail = string.Empty;
        CurrentDisplayName = string.Empty;
        SessionState = CoreVaultState.LoggedOut;
        ItemsOrBindingsChanged?.Invoke(this, EventArgs.Empty);
        SessionLocked?.Invoke(this, EventArgs.Empty);
    }

    public void SignOut()
    {
        string accountKey = GetAccountKey();
        _protectedClipboard.ClearNowIfOwned();

        if (_coreBridge is not null)
        {
            try
            {
                _ = _coreBridge.LogoutAsync().GetAwaiter().GetResult();
            }
            catch
            {
                _coreBridge.Lock();
            }
        }

        try
        {
            _windowsHello.RemoveCredentialAsync(accountKey).GetAwaiter().GetResult();
        }
        catch
        {
            // Best-effort cleanup.
        }

        foreach (var item in Items)
        {
            item.ClearSecrets();
        }

        Items.Clear();
        ClearDirectoryCollections();
        IsWindowsHelloEnrolled = false;
        ActiveKdf = null;
        CurrentEmail = string.Empty;
        CurrentDisplayName = string.Empty;
        SessionState = CoreVaultState.LoggedOut;
        ItemsOrBindingsChanged?.Invoke(this, EventArgs.Empty);
        SessionLocked?.Invoke(this, EventArgs.Empty);
    }

    public bool BindItemToApp(string itemId, string appId)
    {
        bool changed = _matchingEngine.BindItemToApp(Items, itemId, appId);
        if (changed)
        {
            var item = Items.FirstOrDefault(i => string.Equals(i.Id, itemId, StringComparison.Ordinal));
            if (item is not null)
            {
                SaveItemOverlay(item);
            }

            ItemsOrBindingsChanged?.Invoke(this, EventArgs.Empty);
        }

        return changed;
    }

    public bool UnbindItemFromApp(string itemId, string appId)
    {
        bool changed = _matchingEngine.UnbindItemFromApp(Items, itemId, appId);
        if (changed)
        {
            var item = Items.FirstOrDefault(i => string.Equals(i.Id, itemId, StringComparison.Ordinal));
            if (item is not null)
            {
                SaveItemOverlay(item);
            }

            ItemsOrBindingsChanged?.Invoke(this, EventArgs.Empty);
        }

        return changed;
    }

    public DesktopAppRuleModel AddDesktopApp(DesktopAppRuleModel rule)
    {
        ArgumentNullException.ThrowIfNull(rule);
        if (string.IsNullOrWhiteSpace(rule.Id))
        {
            rule.Id = "app-" + Guid.NewGuid().ToString("N")[..8];
        }

        if (string.IsNullOrWhiteSpace(rule.IconGlyph) && !string.IsNullOrWhiteSpace(rule.Name))
        {
            rule.IconGlyph = char.ToUpperInvariant(rule.Name.Trim()[0]).ToString();
        }

        rule.EnsureMatchRulesInitialized();
        AttachAppRuleListener(rule);
        DesktopApps.Add(rule);
        SaveConfig();
        ItemsOrBindingsChanged?.Invoke(this, EventArgs.Empty);
        return rule;
    }

    public void RemoveDesktopApp(string appId)
    {
        var existing = DesktopApps.FirstOrDefault(a => string.Equals(a.Id, appId, StringComparison.OrdinalIgnoreCase));
        if (existing is null)
        {
            return;
        }

        DetachAppRuleListener(existing);

        foreach (var item in Items)
        {
            var bound = item.BoundAppIds.FirstOrDefault(id => string.Equals(id, appId, StringComparison.OrdinalIgnoreCase));
            if (bound is not null)
            {
                item.BoundAppIds.Remove(bound);
                SaveItemOverlay(item, persist: false);
            }
        }

        DesktopApps.Remove(existing);
        SaveConfig();
        ItemsOrBindingsChanged?.Invoke(this, EventArgs.Empty);
    }

    public void AddOrUpdateVaultItem(VaultItemModel item)
    {
        ArgumentNullException.ThrowIfNull(item);
        item.UpdatedAt = DateTimeOffset.Now;

        int existingIndex = -1;
        for (int i = 0; i < Items.Count; i++)
        {
            if (string.Equals(Items[i].Id, item.Id, StringComparison.Ordinal))
            {
                existingIndex = i;
                break;
            }
        }

        if (existingIndex >= 0)
        {
            Items[existingIndex] = item;
        }
        else
        {
            if (string.IsNullOrWhiteSpace(item.Id))
            {
                item.Id = "item-" + Guid.NewGuid().ToString("N")[..8];
            }

            item.CreatedAt = DateTimeOffset.Now;
            Items.Insert(0, item);
        }

        SaveItemOverlay(item);
        ItemsOrBindingsChanged?.Invoke(this, EventArgs.Empty);
    }

    public void MoveItemToTrash(string itemId)
    {
        var item = Items.FirstOrDefault(i => string.Equals(i.Id, itemId, StringComparison.Ordinal));
        if (item is null)
        {
            return;
        }

        item.IsTrashed = true;
        item.UpdatedAt = DateTimeOffset.Now;
        ItemsOrBindingsChanged?.Invoke(this, EventArgs.Empty);
    }

    public void RestoreItem(string itemId)
    {
        var item = Items.FirstOrDefault(i => string.Equals(i.Id, itemId, StringComparison.Ordinal));
        if (item is null)
        {
            return;
        }

        item.IsTrashed = false;
        item.UpdatedAt = DateTimeOffset.Now;
        ItemsOrBindingsChanged?.Invoke(this, EventArgs.Empty);
    }

    public void DeleteItemPermanently(string itemId)
    {
        var item = Items.FirstOrDefault(i => string.Equals(i.Id, itemId, StringComparison.Ordinal));
        if (item is null)
        {
            return;
        }

        item.ClearSecrets();
        Items.Remove(item);
        _itemBindingOverlays.Remove(itemId);
        SaveConfig();
        ItemsOrBindingsChanged?.Invoke(this, EventArgs.Empty);
    }

    public VaultItemModel? DuplicateItem(string itemId)
    {
        var source = Items.FirstOrDefault(i => string.Equals(i.Id, itemId, StringComparison.Ordinal));
        if (source is null || !source.CanViewPassword)
        {
            return null;
        }

        var copy = new VaultItemModel
        {
            Id = "item-" + Guid.NewGuid().ToString("N")[..8],
            Category = source.Category,
            Name = source.Name + " (副本)",
            NameEn = string.IsNullOrWhiteSpace(source.NameEn) ? null : source.NameEn + " (Copy)",
            Username = source.Username,
            Password = source.Password,
            TotpSecret = source.TotpSecret,
            HasTotp = source.HasTotp,
            CardHolder = source.CardHolder,
            CardNumber = source.CardNumber,
            CardExpiration = source.CardExpiration,
            CardCvv = source.CardCvv,
            Notes = source.Notes,
            NotesEn = source.NotesEn,
            IsFavorite = false,
            IsShared = source.IsShared,
            IsTrashed = false,
            IsFromNativeCore = false,
            FolderId = source.FolderId,
            FolderName = source.FolderName,
            OrganizationId = source.OrganizationId,
            OrganizationName = source.OrganizationName,
            CanEdit = source.CanEdit,
            CanViewPassword = source.CanViewPassword,
            CreatedAt = DateTimeOffset.Now,
            UpdatedAt = DateTimeOffset.Now
        };

        foreach (var colId in source.CollectionIds)
        {
            copy.CollectionIds.Add(colId);
        }

        foreach (var appId in source.BoundAppIds)
        {
            copy.BoundAppIds.Add(appId);
        }

        foreach (var rule in source.UriRules)
        {
            copy.UriRules.Add(new UriRuleModel { Pattern = rule.Pattern, MatchMode = rule.MatchMode });
        }

        Items.Insert(0, copy);
        SaveItemOverlay(copy);
        ItemsOrBindingsChanged?.Invoke(this, EventArgs.Empty);
        return copy;
    }

    public void Dispose()
    {
        lock (_configSaveLock)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _opacitySaveTimer?.Dispose();
            FlushPendingConfigLocked();
        }

        Settings.PropertyChanged -= OnSettingsPropertyChanged;
        foreach (var app in DesktopApps)
        {
            DetachAppRuleListener(app);
        }

        foreach (var item in Items)
        {
            item.ClearSecrets();
        }

        Items.Clear();
        ClearDirectoryCollections();

        if (_ownsClipboard)
        {
            _protectedClipboard.Dispose();
        }

        _coreBridge?.Dispose();
    }

    private void LoadPersistedConfig(DesktopConfigData loaded)
    {
        _suppressConfigSave = true;
        try
        {
            loaded.Settings.ApplyTo(Settings);
            Settings.DataDirectoryDisplay = _configStore.DataDirectory;

            _itemBindingOverlays.Clear();
            foreach (var (itemId, overlay) in loaded.ItemBindings)
            {
                _itemBindingOverlays[itemId] = overlay;
            }

            DesktopApps.Clear();
            if (loaded.DesktopAppRules.Count > 0)
            {
                foreach (var snapshot in loaded.DesktopAppRules)
                {
                    var model = snapshot.ToModel();
                    AttachAppRuleListener(model);
                    DesktopApps.Add(model);
                }
            }
            else
            {
                SeedDefaultDesktopApps();
            }
        }
        finally
        {
            _suppressConfigSave = false;
        }
    }

    private readonly Dictionary<DesktopAppRuleModel, NotifyCollectionChangedEventHandler> _matchRuleCollectionHandlers = [];
    private readonly Dictionary<AppMatchRuleItem, PropertyChangedEventHandler> _matchRuleItemHandlers = [];

    private void AttachAppRuleListener(DesktopAppRuleModel rule)
    {
        DetachAppRuleListener(rule);
        rule.PropertyChanged += OnAppRulePropertyChanged;

        NotifyCollectionChangedEventHandler colHandler = (_, e) =>
        {
            if (e.OldItems is not null)
            {
                foreach (AppMatchRuleItem oldItem in e.OldItems)
                {
                    DetachMatchRuleItem(oldItem);
                }
            }

            if (e.NewItems is not null)
            {
                foreach (AppMatchRuleItem newItem in e.NewItems)
                {
                    AttachMatchRuleItem(rule, newItem);
                }
            }

            rule.SyncLegacyRuleFields();
            SaveConfig();
        };

        _matchRuleCollectionHandlers[rule] = colHandler;
        rule.MatchRules.CollectionChanged += colHandler;

        foreach (AppMatchRuleItem item in rule.MatchRules)
        {
            AttachMatchRuleItem(rule, item);
        }
    }

    private void DetachAppRuleListener(DesktopAppRuleModel rule)
    {
        rule.PropertyChanged -= OnAppRulePropertyChanged;
        if (_matchRuleCollectionHandlers.Remove(rule, out var colHandler))
        {
            rule.MatchRules.CollectionChanged -= colHandler;
        }

        foreach (AppMatchRuleItem item in rule.MatchRules)
        {
            DetachMatchRuleItem(item);
        }
    }

    private void AttachMatchRuleItem(DesktopAppRuleModel ownerRule, AppMatchRuleItem item)
    {
        DetachMatchRuleItem(item);
        PropertyChangedEventHandler itemHandler = (_, e) =>
        {
            if (e.PropertyName is nameof(AppMatchRuleItem.Target)
                or nameof(AppMatchRuleItem.Pattern)
                or nameof(AppMatchRuleItem.MatchMode))
            {
                ownerRule.SyncLegacyRuleFields();
                SaveConfig();
            }
        };
        _matchRuleItemHandlers[item] = itemHandler;
        item.PropertyChanged += itemHandler;
    }

    private void DetachMatchRuleItem(AppMatchRuleItem item)
    {
        if (_matchRuleItemHandlers.Remove(item, out var handler))
        {
            item.PropertyChanged -= handler;
        }
    }

    private void OnSettingsPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(AppSettingsModel.DataDirectoryDisplay))
        {
            SaveConfig(deferOpacity: e.PropertyName is nameof(AppSettingsModel.BackgroundAmbienceOpacity)
                or nameof(AppSettingsModel.LauncherPanelOpacity));
        }
    }

    private void OnAppRulePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        SaveConfig();
    }

    private void SaveItemOverlay(VaultItemModel item, bool persist = true)
    {
        if (string.IsNullOrWhiteSpace(item.Id))
        {
            return;
        }

        var overlay = DesktopConfigData.CaptureOverlayFrom(item);
        if (overlay.BoundAppIds.Count == 0 && overlay.UriRules.Count == 0)
        {
            _itemBindingOverlays.Remove(item.Id);
        }
        else
        {
            _itemBindingOverlays[item.Id] = overlay;
        }

        if (persist)
        {
            SaveConfig();
        }
    }

    internal void ApplyLocalOverlay(VaultItemModel item)
    {
        if (string.IsNullOrWhiteSpace(item.Id)
            || !_itemBindingOverlays.TryGetValue(item.Id, out var overlay))
        {
            return;
        }

        foreach (string appId in overlay.BoundAppIds)
        {
            if (!item.BoundAppIds.Any(existing => string.Equals(existing, appId, StringComparison.OrdinalIgnoreCase)))
            {
                item.BoundAppIds.Add(appId);
            }
        }

        foreach (var rule in overlay.UriRules)
        {
            bool exists = item.UriRules.Any(existing =>
                existing.MatchMode == rule.MatchMode
                && string.Equals(existing.Pattern, rule.Pattern, StringComparison.OrdinalIgnoreCase));
            if (!exists)
            {
                item.UriRules.Add(new UriRuleModel
                {
                    Pattern = rule.Pattern,
                    MatchMode = rule.MatchMode
                });
            }
        }
    }

    private void ClearDirectoryCollections()
    {
        Folders.Clear();
        Organizations.Clear();
        Collections.Clear();
    }

    private CoreOperationResult UnavailableOperationResult() =>
        new(
            false,
            SessionState,
            CurrentEmail,
            CurrentServerUrl,
            Items.Count,
            "KM-CORE-UNAVAILABLE",
            "native core library is unavailable",
            Array.Empty<string>());

    private CoreOperationResult LockedOperationResult() =>
        new(
            false,
            SessionState,
            CurrentEmail,
            CurrentServerUrl,
            Items.Count,
            "KM-LOCKED",
            "vault is locked",
            Array.Empty<string>());

    private void RefreshItemsAndDirectoryFromCore()
    {
        LoadItemsFromNativeCore();
    }

    private void LoadItemsFromNativeCore()
    {
        if (_coreBridge is null)
        {
            return;
        }

        RefreshDirectoryFromCore();

        var listResult = _coreBridge.ListVaultItems(query: null, includeTrashed: true);
        foreach (var existing in Items)
        {
            existing.ClearSecrets();
        }

        Items.Clear();
        if (!listResult.Ok)
        {
            ItemsOrBindingsChanged?.Invoke(this, EventArgs.Empty);
            return;
        }

        foreach (var summary in listResult.Items)
        {
            var category = summary.ItemType.ToLowerInvariant() switch
            {
                "card" => VaultItemCategory.Card,
                "note" or "secure_note" => VaultItemCategory.Note,
                _ => VaultItemCategory.Login
            };

            var model = new VaultItemModel
            {
                Id = summary.Id,
                Category = category,
                Name = summary.Name,
                Username = summary.Username ?? string.Empty,
                HasTotp = summary.HasTotp,
                IsFavorite = summary.Favorite,
                IsTrashed = summary.Trashed,
                IsShared = summary.Shared,
                IsFromNativeCore = true,
                FolderId = summary.FolderId,
                FolderName = summary.FolderName,
                OrganizationId = summary.OrganizationId,
                OrganizationName = summary.OrganizationName,
                CanEdit = summary.CanEdit,
                CanViewPassword = summary.CanViewPassword,
                CreatedAt = summary.CreationDate ?? DateTimeOffset.UtcNow,
                UpdatedAt = summary.RevisionDate ?? DateTimeOffset.UtcNow
            };

            if (summary.CollectionIds is not null)
            {
                foreach (var colId in summary.CollectionIds)
                {
                    model.CollectionIds.Add(colId);
                }
            }

            foreach (var host in summary.UriHosts)
            {
                model.UriRules.Add(new UriRuleModel { Pattern = "https://" + host, MatchMode = MatchMode.Standard });
            }

            ApplyLocalOverlay(model);
            Items.Add(model);
        }

        ItemsOrBindingsChanged?.Invoke(this, EventArgs.Empty);
    }

    private static CoreItemCreatePayload BuildCreatePayload(VaultItemModel item)
    {
        string itemType = item.Category switch
        {
            VaultItemCategory.Card => "card",
            VaultItemCategory.Note => "secure_note",
            _ => "login"
        };

        var uris = item.UriRules
            .Where(u => !string.IsNullOrWhiteSpace(u.Pattern))
            .Select(u => new CoreUriEntry(u.Pattern.Trim(), MapToCoreUriMatchMode(u.MatchMode)))
            .ToList();

        CoreCardPayload? card = null;
        if (item.Category == VaultItemCategory.Card)
        {
            var (expMonth, expYear) = SplitCardExpiration(item.CardExpiration);
            card = new CoreCardPayload(
                CardholderName: item.CardHolder,
                Number: item.CardNumber,
                ExpMonth: expMonth,
                ExpYear: expYear,
                Code: item.CardCvv);
        }

        return new CoreItemCreatePayload(
            ItemType: itemType,
            Name: item.Name.Trim(),
            Username: item.Category == VaultItemCategory.Login ? item.Username : null,
            Password: item.Category == VaultItemCategory.Login ? item.Password : null,
            Totp: item.Category == VaultItemCategory.Login ? item.TotpSecret : null,
            Uris: item.Category == VaultItemCategory.Login ? uris : null,
            Notes: item.Notes,
            Favorite: item.IsFavorite,
            Card: card,
            FolderId: item.FolderId,
            OrganizationId: item.OrganizationId,
            CollectionIds: item.CollectionIds.Count > 0 ? item.CollectionIds.ToArray() : null);
    }

    private static CoreItemUpdatePayload BuildUpdatePayload(VaultItemModel item, VaultItemModel? existing = null)
    {
        var uris = item.UriRules
            .Where(u => !string.IsNullOrWhiteSpace(u.Pattern))
            .Select(u => new CoreUriEntry(u.Pattern.Trim(), MapToCoreUriMatchMode(u.MatchMode)))
            .ToList();

        CoreCardPayload? card = null;
        if (item.Category == VaultItemCategory.Card)
        {
            var (expMonth, expYear) = SplitCardExpiration(item.CardExpiration);
            card = new CoreCardPayload(
                CardholderName: item.CardHolder,
                Number: item.CardNumber,
                ExpMonth: expMonth,
                ExpYear: expYear,
                Code: item.CardCvv);
        }

        bool setFolder = existing is null
            || !string.Equals(existing.FolderId, item.FolderId, StringComparison.OrdinalIgnoreCase);

        bool includeCollections = !string.IsNullOrWhiteSpace(item.OrganizationId)
            && item.CollectionIds.Count > 0
            && (existing is null || !AreCollectionIdListsEqual(existing.CollectionIds, item.CollectionIds));

        return new CoreItemUpdatePayload(
            Name: item.Name.Trim(),
            Username: item.Category == VaultItemCategory.Login ? item.Username : null,
            IncludeUsername: item.Category == VaultItemCategory.Login,
            Password: item.Category == VaultItemCategory.Login ? item.Password : null,
            IncludePassword: item.Category == VaultItemCategory.Login && item.CanViewPassword,
            Totp: item.Category == VaultItemCategory.Login ? item.TotpSecret : null,
            IncludeTotp: item.Category == VaultItemCategory.Login && item.CanViewPassword,
            Notes: item.Notes,
            IncludeNotes: true,
            Favorite: item.IsFavorite,
            Uris: item.Category == VaultItemCategory.Login ? uris : null,
            IncludeUris: item.Category == VaultItemCategory.Login,
            Card: card,
            IncludeCard: item.Category == VaultItemCategory.Card && item.CanViewPassword,
            FolderId: item.FolderId,
            SetFolder: setFolder,
            CollectionIds: includeCollections ? item.CollectionIds.ToArray() : null,
            IncludeCollections: includeCollections);
    }

    private static bool AreCollectionIdListsEqual(IReadOnlyList<string> left, IReadOnlyList<string> right)
    {
        if (left.Count != right.Count)
        {
            return false;
        }

        var leftSet = new HashSet<string>(left, StringComparer.OrdinalIgnoreCase);
        return leftSet.SetEquals(right);
    }

    private static MatchMode MapCoreUriMatchMode(string? mode)
    {
        return (mode ?? string.Empty).ToLowerInvariant() switch
        {
            "starts_with" => MatchMode.StartsWith,
            "exact" => MatchMode.Exact,
            "regex" or "regular_expression" => MatchMode.Regex,
            "never" => MatchMode.Never,
            _ => MatchMode.Standard
        };
    }

    private static string MapToCoreUriMatchMode(MatchMode mode)
    {
        return mode switch
        {
            MatchMode.StartsWith => "starts_with",
            MatchMode.Exact => "exact",
            MatchMode.Regex => "regex",
            MatchMode.Never => "never",
            _ => "default"
        };
    }

    private static string? FormatCardExpiration(string? month, string? year)
    {
        if (string.IsNullOrWhiteSpace(month) && string.IsNullOrWhiteSpace(year))
        {
            return null;
        }

        string m = (month ?? string.Empty).Trim().PadLeft(2, '0');
        string y = (year ?? string.Empty).Trim();
        if (y.Length == 4)
        {
            y = y[2..];
        }

        return string.IsNullOrEmpty(y) ? m : $"{m}/{y}";
    }

    private static (string? Month, string? Year) SplitCardExpiration(string? exp)
    {
        if (string.IsNullOrWhiteSpace(exp))
        {
            return (null, null);
        }

        var parts = exp.Split('/', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length >= 2)
        {
            string year = parts[1].Length == 2 ? "20" + parts[1] : parts[1];
            return (parts[0], year);
        }

        return (exp.Trim(), null);
    }

    private void SeedDefaultDesktopApps()
    {
        DesktopApps.Clear();
        DesktopAppRuleModel[] defaults =
        [
            CreateDefaultAppRule("qq", "QQ", "QQ.exe", AutofillStrategy.SmartAutofill, isEnabled: true, iconGlyph: "Q"),
            CreateDefaultAppRule("steam", "Steam", "steam.exe", AutofillStrategy.SmartAutofill, isEnabled: true, iconGlyph: "S"),
            CreateDefaultAppRule("wechat", "微信 / WeChat", "WeChat.exe", AutofillStrategy.ProtectedCopy, isEnabled: true, iconGlyph: "W"),
            CreateDefaultAppRule("github", "GitHub Desktop", "GitHubDesktop.exe", AutofillStrategy.SmartAutofill, isEnabled: true, iconGlyph: "G"),
            CreateDefaultAppRule("notion", "Notion", "Notion.exe", AutofillStrategy.ManualOnly, isEnabled: false, iconGlyph: "N")
        ];

        foreach (var app in defaults)
        {
            AttachAppRuleListener(app);
            DesktopApps.Add(app);
        }
    }

    private static DesktopAppRuleModel CreateDefaultAppRule(
        string id,
        string name,
        string processName,
        AutofillStrategy strategy,
        bool isEnabled,
        string iconGlyph)
    {
        var model = new DesktopAppRuleModel
        {
            Id = id,
            Name = name,
            FillStrategy = strategy,
            IsEnabled = isEnabled,
            IconGlyph = iconGlyph
        };
        model.MatchRules.Add(new AppMatchRuleItem(AppRuleTarget.ProcessName, processName, MatchMode.Exact));
        model.SyncLegacyRuleFields();
        return model;
    }
}
