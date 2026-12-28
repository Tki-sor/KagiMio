using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using KagiMio.Desktop.Models;
using KagiMio.Desktop.Services;

namespace KagiMio.Desktop.ViewModels;

public sealed partial class MainWindowViewModel : ObservableObject
{
    private readonly VaultSessionService _session;

    [ObservableProperty]
    private MainNavSection _activeNavSection = MainNavSection.Vault;

    [ObservableProperty]
    private bool _isSyncing;

    [ObservableProperty]
    private string _lastSyncText = string.Empty;

    [ObservableProperty]
    private string? _toastMessage;

    public MainWindowViewModel(
        VaultSessionService session,
        LocalizationService loc,
        VaultViewModel vault,
        GeneratorViewModel generator,
        DesktopAutofillViewModel desktopAutofill,
        SettingsViewModel settings)
    {
        _session = session;
        Loc = loc;
        Vault = vault;
        Generator = generator;
        DesktopAutofill = desktopAutofill;
        Settings = settings;

        Vault.NavigateToAutofillAppRequested += (_, appId) => NavigateToAutofillApp(appId);
        Vault.ToastRequested += (_, msg) => ShowToast(msg);
        Generator.ToastRequested += (_, msg) => ShowToast(msg);
        DesktopAutofill.NavigateToVaultItemRequested += (_, itemId) => NavigateToVaultItem(itemId);
        DesktopAutofill.ToastRequested += (_, msg) => ShowToast(msg);
        Settings.ActionFeedbackRequested += (_, msg) => ShowToast(msg);

        _session.SessionUnlocked += (_, _) =>
        {
            // LoadItemsFromNativeCore has already notified both lists before this event.
            RefreshSessionMetadata();
            Generator.EnsureInitialValueAfterUnlock();
            Settings.RefreshConnectionInfo();
        };

        _session.Settings.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(AppSettingsModel.ShowMascot))
            {
                OnPropertyChanged(nameof(ShowMascot));
            }
            else if (e.PropertyName == nameof(AppSettingsModel.LockShortcut))
            {
                OnPropertyChanged(nameof(LockTooltipText));
            }
            else if (e.PropertyName == nameof(AppSettingsModel.VisualStyle))
            {
                OnPropertyChanged(nameof(IsGorgeousMode));
                OnPropertyChanged(nameof(IsLauncherMode));
                OnPropertyChanged(nameof(IsAnyAnimeMode));
                OnPropertyChanged(nameof(ShowGorgeousDecorations));
                OnPropertyChanged(nameof(ShowLauncherDecorations));
                OnPropertyChanged(nameof(ShowAnyDecorations));
                OnPropertyChanged(nameof(EnableMicroAnimations));
            }
            else if (e.PropertyName == nameof(AppSettingsModel.EnableGorgeousDecorations))
            {
                OnPropertyChanged(nameof(ShowGorgeousDecorations));
                OnPropertyChanged(nameof(ShowLauncherDecorations));
                OnPropertyChanged(nameof(ShowAnyDecorations));
            }
            else if (e.PropertyName == nameof(AppSettingsModel.EnableMicroAnimations))
            {
                OnPropertyChanged(nameof(EnableMicroAnimations));
            }
            else if (e.PropertyName == nameof(AppSettingsModel.BackgroundAmbienceOpacity))
            {
                OnPropertyChanged(nameof(BackgroundAmbienceOpacity));
            }
            else if (e.PropertyName == nameof(AppSettingsModel.LauncherPanelOpacity))
            {
                OnPropertyChanged(nameof(LauncherPanelOpacity));
                OnPropertyChanged(nameof(LauncherRailTintOpacity));
            }
            else if (e.PropertyName == nameof(AppSettingsModel.LauncherSceneId))
            {
                OnPropertyChanged(nameof(LauncherSceneId));
                OnPropertyChanged(nameof(IsAutoLauncherScene));
                OnPropertyChanged(nameof(ActiveLauncherSceneId));
                SyncSceneSelections();
            }
            else if (e.PropertyName == nameof(AppSettingsModel.ThemePreference))
            {
                RefreshSceneThumbnails();
            }
        };

        foreach (LauncherSceneDefinition def in LauncherSceneCatalog.MainSelectableScenes)
        {
            LauncherSceneOptions.Add(new LauncherSceneOptionItem(def, loc, IsDarkThemeHint()));
        }
        SyncSceneSelections();

        Loc.PropertyChanged += (_, _) =>
        {
            UpdateLastSyncText();
            OnPropertyChanged(nameof(AccountDisplayName));
            OnPropertyChanged(nameof(LockTooltipText));
            OnPropertyChanged(nameof(SyncTooltipText));
            foreach (LauncherSceneOptionItem item in LauncherSceneOptions)
            {
                item.RefreshLocalizedText();
            }
        };
        RefreshSessionMetadata();
    }

    public event EventHandler? VaultLocked;

    public event EventHandler<bool>? SwitchAccountRequested;

    public LocalizationService Loc { get; }

    public VaultViewModel Vault { get; }

    public GeneratorViewModel Generator { get; }

    public DesktopAutofillViewModel DesktopAutofill { get; }

    public SettingsViewModel Settings { get; }

    public string CurrentEmail => _session.CurrentEmail;

    public string AccountDisplayName => !string.IsNullOrWhiteSpace(_session.CurrentDisplayName)
        ? _session.CurrentDisplayName
        : Loc["nav.account"];

    public string UserInitial => _session.UserInitial;

    public bool HasUserInitial => _session.HasUserInitial;

    public bool ShowMascot => _session.Settings.ShowMascot;

    public bool IsGorgeousMode => _session.Settings.VisualStyle == VisualStyle.StarlightMio;

    public bool IsLauncherMode => _session.Settings.VisualStyle == VisualStyle.LauncherAstral;

    public bool IsAnyAnimeMode => IsGorgeousMode || IsLauncherMode;

    public bool ShowGorgeousDecorations => IsGorgeousMode && _session.Settings.EnableGorgeousDecorations;

    public bool ShowLauncherDecorations => IsLauncherMode && _session.Settings.EnableGorgeousDecorations;

    public bool ShowAnyDecorations => IsAnyAnimeMode && _session.Settings.EnableGorgeousDecorations;

    public bool EnableMicroAnimations => IsAnyAnimeMode && _session.Settings.EnableMicroAnimations;

    public double BackgroundAmbienceOpacity => _session.Settings.BackgroundAmbienceOpacity;

    public double LauncherPanelOpacity => _session.Settings.LauncherPanelOpacity;

    public double LauncherRailTintOpacity => Math.Clamp(_session.Settings.LauncherPanelOpacity - 0.06, 0.22, 0.88);

    public string LauncherSceneId => _session.Settings.LauncherSceneId;

    public bool IsAutoLauncherScene => string.Equals(_session.Settings.LauncherSceneId, LauncherSceneCatalog.AutoSceneId, StringComparison.Ordinal);

    public string ActiveLauncherSceneId => LauncherSceneCatalog.ResolveForMainNav(_session.Settings.LauncherSceneId, ActiveNavSection).Id;

    public ObservableCollection<LauncherSceneOptionItem> LauncherSceneOptions { get; } = [];

    public string LockTooltipText => $"{Loc["nav.lockTip"]} ({Settings.LockShortcut})";

    public string SyncTooltipText => $"{LastSyncText}\n{Loc["sync.clickToSync"]}";

    public void ClearToast()
    {
        ToastMessage = null;
    }

    partial void OnLastSyncTextChanged(string value)
    {
        OnPropertyChanged(nameof(SyncTooltipText));
    }

    public void RefreshSessionMetadata()
    {
        OnPropertyChanged(nameof(CurrentEmail));
        OnPropertyChanged(nameof(AccountDisplayName));
        OnPropertyChanged(nameof(UserInitial));
        OnPropertyChanged(nameof(HasUserInitial));
        OnPropertyChanged(nameof(ShowMascot));
        OnPropertyChanged(nameof(IsGorgeousMode));
        OnPropertyChanged(nameof(IsLauncherMode));
        OnPropertyChanged(nameof(IsAnyAnimeMode));
        OnPropertyChanged(nameof(ShowGorgeousDecorations));
        OnPropertyChanged(nameof(ShowLauncherDecorations));
        OnPropertyChanged(nameof(ShowAnyDecorations));
        OnPropertyChanged(nameof(EnableMicroAnimations));
        OnPropertyChanged(nameof(BackgroundAmbienceOpacity));
        OnPropertyChanged(nameof(LauncherPanelOpacity));
        OnPropertyChanged(nameof(LauncherRailTintOpacity));
        UpdateLastSyncText();
    }

    public void NavigateToAutofillApp(string appId)
    {
        if (!string.IsNullOrWhiteSpace(appId))
        {
            DesktopAutofill.SelectApp(appId);
        }

        ActiveNavSection = MainNavSection.DesktopAutofill;
    }

    public void OpenLinkAccountDialogForApp(string appId)
    {
        NavigateToAutofillApp(appId);
        DesktopAutofill.OpenLinkAccountDialogCommand.Execute(null);
    }

    public void NavigateToVaultItem(string itemId)
    {
        Vault.SelectItem(itemId);
        ActiveNavSection = MainNavSection.Vault;
    }

    public void ShowToast(string message)
    {
        ToastMessage = message;
    }

    [RelayCommand]
    private void SelectNavSection(MainNavSection section)
    {
        ActiveNavSection = section;
    }

    partial void OnActiveNavSectionChanged(MainNavSection value)
    {
        OnPropertyChanged(nameof(ActiveLauncherSceneId));
    }

    [RelayCommand]
    private void SelectLauncherScene(string? sceneId)
    {
        string normalized = LauncherSceneCatalog.NormalizeSceneId(sceneId);
        if (!string.Equals(_session.Settings.LauncherSceneId, normalized, StringComparison.Ordinal))
        {
            _session.Settings.LauncherSceneId = normalized;
        }
        else
        {
            OnPropertyChanged(nameof(ActiveLauncherSceneId));
            SyncSceneSelections();
        }
    }

    private void SyncSceneSelections()
    {
        string configured = LauncherSceneCatalog.NormalizeSceneId(_session.Settings.LauncherSceneId);
        foreach (LauncherSceneOptionItem item in LauncherSceneOptions)
        {
            item.IsSelected = string.Equals(item.Id, configured, StringComparison.Ordinal);
        }
    }

    private void RefreshSceneThumbnails()
    {
        bool isDark = IsDarkThemeHint();
        foreach (LauncherSceneOptionItem item in LauncherSceneOptions)
        {
            item.UpdateTheme(isDark);
        }
    }

    private bool IsDarkThemeHint()
    {
        return _session.Settings.ThemePreference != ThemePreference.Light;
    }

    [RelayCommand]
    private async Task SyncAsync()
    {
        if (IsSyncing)
        {
            return;
        }

        IsSyncing = true;
        LastSyncText = Loc["sync.syncing"];
        try
        {
            var result = await _session.SyncReadonlyAsync();
            if (result.Ok)
            {
                RefreshSessionMetadata();
            }

            UpdateLastSyncText();
            ShowToast(result.Ok ? Loc["sync.doneToast"] : Loc["sync.failedToast"]);
        }
        finally
        {
            IsSyncing = false;
        }
    }

    [RelayCommand]
    private void LockVault()
    {
        _session.Lock();
        Vault.ClearSensitiveViewState();
        Generator.ClearAll();
        DesktopAutofill.RefreshLinkedItems();
        VaultLocked?.Invoke(this, EventArgs.Empty);
    }

    [RelayCommand]
    private void SwitchAccount()
    {
        LockVault();
        SwitchAccountRequested?.Invoke(this, true);
    }

    [RelayCommand]
    private async Task SignOutAsync()
    {
        await _session.SignOutAsync();
        Vault.ClearSensitiveViewState();
        Generator.ClearAll();
        DesktopAutofill.RefreshLinkedItems();
        ShowToast(Loc["account.signedOutToast"]);
        SwitchAccountRequested?.Invoke(this, true);
    }

    private void UpdateLastSyncText()
    {
        if (_session.LastSyncedAt is null)
        {
            LastSyncText = $"{Loc["sync.synced"]} · {Loc["sync.justNow"]}";
            return;
        }

        var elapsed = DateTimeOffset.Now - _session.LastSyncedAt.Value;
        string timePart = elapsed.TotalMinutes < 1
            ? Loc["sync.justNow"]
            : _session.LastSyncedAt.Value.ToLocalTime().ToString("HH:mm");
        LastSyncText = $"{Loc["sync.synced"]} · {timePart}";
    }
}
