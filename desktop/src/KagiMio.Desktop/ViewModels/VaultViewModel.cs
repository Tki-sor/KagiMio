using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using KagiMio.Desktop.Models;
using KagiMio.Desktop.Services;

namespace KagiMio.Desktop.ViewModels;

public sealed partial class UriRuleDraftViewModel : ObservableObject
{
    private readonly MatchingRuleEngine _engine;
    private readonly LocalizationService _loc;

    [ObservableProperty]
    private string _pattern = string.Empty;

    [ObservableProperty]
    private MatchMode _matchMode = MatchMode.Standard;

    [ObservableProperty]
    private bool _isRegexValid = true;

    [ObservableProperty]
    private string? _regexFeedback;

    public UriRuleDraftViewModel(MatchingRuleEngine engine, LocalizationService loc, string pattern = "", MatchMode matchMode = MatchMode.Standard)
    {
        _engine = engine;
        _loc = loc;
        _pattern = pattern;
        _matchMode = matchMode;
        Revalidate();
    }

    public bool IsRegexMode => MatchMode == MatchMode.Regex;

    public void Revalidate()
    {
        OnPropertyChanged(nameof(IsRegexMode));
        if (MatchMode != MatchMode.Regex)
        {
            IsRegexValid = true;
            RegexFeedback = null;
            return;
        }

        var result = _engine.ValidateRegex(Pattern);
        IsRegexValid = result.IsValid;
        if (result.IsEmpty)
        {
            RegexFeedback = _loc["vault.rxEmpty"];
        }
        else if (result.IsValid)
        {
            RegexFeedback = _loc["vault.rxValid"];
        }
        else
        {
            RegexFeedback = _loc["vault.rxInvalidPrefix"] + result.ErrorMessage;
        }
    }

    partial void OnPatternChanged(string value) => Revalidate();

    partial void OnMatchModeChanged(MatchMode value) => Revalidate();
}

public sealed partial class AppSelectionItem : ObservableObject
{
    public AppSelectionItem(DesktopAppRuleModel app, bool isSelected)
    {
        App = app;
        _isSelected = isSelected;
    }

    public DesktopAppRuleModel App { get; }

    public string AppId => App.Id;

    public string Name => App.Name;

    public string ProcessName => App.ProcessName;

    [ObservableProperty]
    private bool _isSelected;
}

public sealed partial class VaultViewModel : ObservableObject
{
    private readonly VaultSessionService _session;
    private readonly MatchingRuleEngine _matchingEngine;
    private readonly PasswordGeneratorService _passwordGenerator;
    private readonly TotpService _totpService;
    private bool _deferFilter;

    [ObservableProperty]
    private VaultFilterCategory _selectedCategory = VaultFilterCategory.All;

    [ObservableProperty]
    private string _searchQuery = string.Empty;

    [ObservableProperty]
    private VaultItemModel? _selectedItem;

    [ObservableProperty]
    private bool _isPasswordRevealed;

    [ObservableProperty]
    private string? _revealedPassword;

    [ObservableProperty]
    private string _currentTotpCode = "------";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsTotpExpiringSoon))]
    [NotifyPropertyChangedFor(nameof(TotpProgress))]
    private int _totpRemainingSeconds = TotpService.PeriodSeconds;

    [ObservableProperty]
    private int _allCount;

    [ObservableProperty]
    private int _favoritesCount;

    [ObservableProperty]
    private int _loginCount;

    [ObservableProperty]
    private int _cardCount;

    [ObservableProperty]
    private int _noteCount;

    [ObservableProperty]
    private int _sharedCount;

    [ObservableProperty]
    private int _trashCount;

    [ObservableProperty]
    private bool _isEditorOpen;

    [ObservableProperty]
    private bool _isCreatingNew;

    [ObservableProperty]
    private bool _isSaving;

    [ObservableProperty]
    private bool _isDraftPasswordVisible;

    [ObservableProperty]
    private string _draftId = string.Empty;

    [ObservableProperty]
    private VaultItemCategory _draftCategory = VaultItemCategory.Login;

    [ObservableProperty]
    private string _draftName = string.Empty;

    [ObservableProperty]
    private string _draftUsername = string.Empty;

    [ObservableProperty]
    private string _draftPassword = string.Empty;

    [ObservableProperty]
    private string _draftTotpSecret = string.Empty;

    [ObservableProperty]
    private string _draftCardHolder = string.Empty;

    [ObservableProperty]
    private string _draftCardNumber = string.Empty;

    [ObservableProperty]
    private string _draftCardExpiration = string.Empty;

    [ObservableProperty]
    private string _draftCardCvv = string.Empty;

    [ObservableProperty]
    private string _draftNotes = string.Empty;

    [ObservableProperty]
    private bool _draftIsFavorite;

    [ObservableProperty]
    private string? _editorErrorMessage;

    [ObservableProperty]
    private bool _isAssignAppDialogOpen;

    [ObservableProperty]
    private string _quickNewAppName = string.Empty;

    [ObservableProperty]
    private string _quickNewAppProcessName = string.Empty;

    public VaultViewModel(
        VaultSessionService session,
        MatchingRuleEngine matchingEngine,
        PasswordGeneratorService passwordGenerator,
        TotpService totpService,
        LocalizationService loc)
    {
        _session = session;
        _matchingEngine = matchingEngine;
        _passwordGenerator = passwordGenerator;
        _totpService = totpService;
        Loc = loc;

        _session.ItemsOrBindingsChanged += (_, _) => RefreshAll();
        _session.SessionLocked += (_, _) => ClearSensitiveViewState();
        _session.Settings.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(AppSettingsModel.ShowMascot))
            {
                OnPropertyChanged(nameof(ShowMascot));
                RaiseEmptyStateNotifications();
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
                OnPropertyChanged(nameof(ShowLauncherDetailPod));
                OnPropertyChanged(nameof(ShowLauncherListPod));
                OnPropertyChanged(nameof(ShowLauncherSearchCap));
                RaiseEmptyStateNotifications();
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
            else if (e.PropertyName == nameof(AppSettingsModel.LauncherPanelOpacity))
            {
                OnPropertyChanged(nameof(LauncherPanelOpacity));
                OnPropertyChanged(nameof(LauncherCardTintOpacity));
            }
        };

        Loc.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(LocalizationService.CurrentLanguage))
            {
                return;
            }

            OnPropertyChanged(nameof(EmptyStateTitle));
            OnPropertyChanged(nameof(EmptyStateSubtitle));
            RefreshDirectoryLocalizedLabels();
        };

        InitializeDirectoryAndPermissions();
        RefreshAll();
    }

    public event EventHandler<string>? NavigateToAutofillAppRequested;

    public event EventHandler<string>? ToastRequested;

    public LocalizationService Loc { get; }

    public BulkObservableCollection<VaultItemModel> FilteredItems { get; } = [];

    public BulkObservableCollection<DesktopAppRuleModel> SelectedItemLinkedApps { get; } = [];

    public ObservableCollection<UriRuleDraftViewModel> DraftUriRules { get; } = [];

    public ObservableCollection<AppSelectionItem> DraftBoundApps { get; } = [];

    public ObservableCollection<AppSelectionItem> AssignableApps { get; } = [];

    public bool IsTotpExpiringSoon => TotpRemainingSeconds <= TotpService.ExpiringSoonThresholdSeconds;

    public double TotpProgress => Math.Clamp(TotpRemainingSeconds / (double)TotpService.PeriodSeconds, 0, 1);

    public bool HasFilteredItems => FilteredItems.Count > 0;

    public bool IsSearchActive => !string.IsNullOrWhiteSpace(SearchQuery);

    public bool ShowEmptyState => !HasFilteredItems;

    public bool ShowEmptyVaultState => !HasFilteredItems && !IsSearchActive;

    public bool ShowSearchEmptyState => !HasFilteredItems && IsSearchActive;

    public bool ShowEmptyNewItemButton => ShowEmptyVaultState && SelectedCategory != VaultFilterCategory.Trash;

    public bool ShowEmptyTrashIcon => !IsSearchActive && SelectedCategory == VaultFilterCategory.Trash;

    public bool ShowEmptyVaultIcon => !IsSearchActive && SelectedCategory != VaultFilterCategory.Trash;

    public string EmptyStateTitle
    {
        get
        {
            if (IsSearchActive)
            {
                return Loc["vault.searchEmptyTitle"];
            }

            if (SelectedCategory == VaultFilterCategory.Trash)
            {
                return Loc["vault.emptyTrashTitle"];
            }

            if (SelectedCategory is VaultFilterCategory.All or VaultFilterCategory.Login)
            {
                return Loc["vault.emptyVaultTitle"];
            }

            return Loc["vault.emptyCategoryTitle"];
        }
    }

    public string EmptyStateSubtitle
    {
        get
        {
            if (IsSearchActive)
            {
                return Loc["vault.searchEmptyDesc"];
            }

            if (SelectedCategory == VaultFilterCategory.Trash)
            {
                return Loc["vault.emptyTrashDesc"];
            }

            if (SelectedCategory is VaultFilterCategory.All or VaultFilterCategory.Login)
            {
                return Loc["vault.emptyVaultDesc"];
            }

            return Loc["vault.emptyCategoryDesc"];
        }
    }

    public bool ShowMascot => _session.Settings.ShowMascot;

    public bool IsGorgeousMode => _session.Settings.VisualStyle == VisualStyle.StarlightMio;

    public bool IsLauncherMode => _session.Settings.VisualStyle == VisualStyle.LauncherAstral;

    public bool IsAnyAnimeMode => IsGorgeousMode || IsLauncherMode;

    public bool ShowGorgeousDecorations => IsGorgeousMode && _session.Settings.EnableGorgeousDecorations;

    public bool ShowLauncherDecorations => IsLauncherMode && _session.Settings.EnableGorgeousDecorations;

    public bool ShowAnyDecorations => IsAnyAnimeMode && _session.Settings.EnableGorgeousDecorations;

    public bool EnableMicroAnimations => IsAnyAnimeMode && _session.Settings.EnableMicroAnimations;

    public double LauncherPanelOpacity => _session.Settings.LauncherPanelOpacity;

    public double LauncherCardTintOpacity => Math.Clamp(_session.Settings.LauncherPanelOpacity + 0.08, 0.35, 0.94);

    public bool ShowLauncherEmptyHud => IsLauncherMode && ShowEmptyState;

    public bool ShowLauncherDetailPod => IsLauncherMode && SelectedItem is not null;

    public bool ShowLauncherListPod => IsLauncherMode && HasFilteredItems;

    public bool ShowLauncherSearchCap => IsLauncherMode && !HasFilteredItems;

    public bool ShowGorgeousEmptyVaultChibi => IsGorgeousMode && ShowMascot && ShowEmptyVaultState && !ShowEmptyTrashIcon;

    public bool ShowGorgeousEmptyTrashChibi => IsGorgeousMode && ShowMascot && ShowEmptyTrashIcon;

    public bool ShowGorgeousSearchEmptyChibi => IsGorgeousMode && ShowMascot && ShowSearchEmptyState;

    public bool ShowFluentEmptyMascot => !IsAnyAnimeMode && ShowMascot && ShowEmptyState;

    public bool ShowEmptyFallbackIcon => !IsLauncherMode && !ShowMascot && ShowEmptyState;

    public bool ShowStandardEmptyState => ShowEmptyState && !IsLauncherMode;

    public bool ShowGorgeousDetailIdle => IsGorgeousMode && ShowMascot && HasFilteredItems && SelectedItem is null;

    public void NotifyToast(string message)
    {
        ToastRequested?.Invoke(this, message);
    }

    public bool DismissOpenModals()
    {
        if (DismissDirectoryModals())
        {
            return true;
        }

        if (IsEditorOpen)
        {
            CancelEdit();
            return true;
        }

        if (IsAssignAppDialogOpen)
        {
            IsAssignAppDialogOpen = false;
            return true;
        }

        return false;
    }

    public bool CopyUsername()
    {
        if (SelectedItem is null || string.IsNullOrEmpty(SelectedItem.Username))
        {
            return false;
        }

        bool copied = _session.ProtectedClipboard.CopyText(
            SelectedItem.Username,
            isSensitive: false,
            excludeFromHistory: false,
            autoClearSeconds: 0);
        if (copied)
        {
            NotifyToast(Loc["common.copied"]);
        }

        return copied;
    }

    public bool CopyPassword()
    {
        if (SelectedItem is null)
        {
            return false;
        }

        if (!SelectedItem.CanViewPassword)
        {
            NotifyToast(Loc["perm.hiddenPwNotice"]);
            return false;
        }

        var secretResult = _session.TryTakeLoginSecret(SelectedItem.Id);
        if (!secretResult.Ok || secretResult.Lease is null)
        {
            return false;
        }

        using (secretResult.Lease)
        {
            if (!secretResult.Lease.HasPassword)
            {
                return false;
            }

            int clearSeconds = _session.Settings.ClipboardClearSeconds;
            bool copied = _session.ProtectedClipboard.CopySecret(
                secretResult.Lease.PasswordSpan,
                excludeFromHistory: _session.Settings.ExcludeClipboardHistory,
                autoClearSeconds: clearSeconds);

            if (copied)
            {
                EmitSensitiveCopyToast(Loc["vault.passLabel"], clearSeconds);
            }

            return copied;
        }
    }

    public bool CopyTotp()
    {
        if (SelectedItem is null || !SelectedItem.HasTotp)
        {
            return false;
        }

        if (!SelectedItem.CanViewPassword)
        {
            NotifyToast(Loc["perm.hiddenPwNotice"]);
            return false;
        }

        var secretResult = _session.TryTakeLoginSecret(SelectedItem.Id);
        if (secretResult.Ok && secretResult.Lease is not null)
        {
            using (secretResult.Lease)
            {
                if (secretResult.Lease.HasTotp)
                {
                    int clearSeconds = _session.Settings.ClipboardClearSeconds;
                    bool copied = _session.ProtectedClipboard.CopySecret(
                        secretResult.Lease.TotpSpan,
                        excludeFromHistory: _session.Settings.ExcludeClipboardHistory,
                        autoClearSeconds: clearSeconds);
                    if (copied)
                    {
                        EmitSensitiveCopyToast(Loc["vault.totpLabel"], clearSeconds);
                    }

                    return copied;
                }
            }
        }

        if (!string.IsNullOrWhiteSpace(CurrentTotpCode) && !CurrentTotpCode.Contains('-', StringComparison.Ordinal))
        {
            int clearSeconds = _session.Settings.ClipboardClearSeconds;
            bool copied = _session.ProtectedClipboard.CopyText(
                CurrentTotpCode,
                isSensitive: true,
                excludeFromHistory: _session.Settings.ExcludeClipboardHistory,
                autoClearSeconds: clearSeconds);
            if (copied)
            {
                EmitSensitiveCopyToast(Loc["vault.totpLabel"], clearSeconds);
            }

            return copied;
        }

        return false;
    }

    public bool CopyCardHolder()
    {
        if (SelectedItem is null || string.IsNullOrWhiteSpace(SelectedItem.CardHolder))
        {
            return false;
        }

        bool copied = _session.ProtectedClipboard.CopyText(
            SelectedItem.CardHolder,
            isSensitive: false,
            excludeFromHistory: false,
            autoClearSeconds: 0);
        if (copied)
        {
            NotifyToast(Loc["common.copied"]);
        }

        return copied;
    }

    public bool CopyCardNumber()
    {
        if (SelectedItem is null || string.IsNullOrWhiteSpace(SelectedItem.CardNumber))
        {
            return false;
        }

        if (!SelectedItem.CanViewPassword)
        {
            NotifyToast(Loc["perm.hiddenPwNotice"]);
            return false;
        }

        int clearSeconds = _session.Settings.ClipboardClearSeconds;
        bool copied = _session.ProtectedClipboard.CopyText(
            SelectedItem.CardNumber,
            isSensitive: true,
            excludeFromHistory: _session.Settings.ExcludeClipboardHistory,
            autoClearSeconds: clearSeconds);
        if (copied)
        {
            EmitSensitiveCopyToast(Loc["vault.cardNumber"], clearSeconds);
        }

        return copied;
    }

    public bool CopyCardCvv()
    {
        if (SelectedItem is null || string.IsNullOrWhiteSpace(SelectedItem.CardCvv))
        {
            return false;
        }

        if (!SelectedItem.CanViewPassword)
        {
            NotifyToast(Loc["perm.hiddenPwNotice"]);
            return false;
        }

        int clearSeconds = _session.Settings.ClipboardClearSeconds;
        bool copied = _session.ProtectedClipboard.CopyText(
            SelectedItem.CardCvv,
            isSensitive: true,
            excludeFromHistory: _session.Settings.ExcludeClipboardHistory,
            autoClearSeconds: clearSeconds);
        if (copied)
        {
            EmitSensitiveCopyToast(Loc["vault.cardCvv"], clearSeconds);
        }

        return copied;
    }

    public bool CopyUri(string? uri)
    {
        if (string.IsNullOrWhiteSpace(uri))
        {
            return false;
        }

        bool copied = _session.ProtectedClipboard.CopyText(
            uri,
            isSensitive: false,
            excludeFromHistory: false,
            autoClearSeconds: 0);
        if (copied)
        {
            NotifyToast(Loc["common.copied"]);
        }

        return copied;
    }

    public void RefreshAll()
    {
        UpdateCategoryCounts();
        var previousItem = SelectedItem;
        ApplyFilter(refreshRows: true);
        if (ReferenceEquals(previousItem, SelectedItem))
        {
            // A new selection already refreshed its details in OnSelectedItemChanged.
            RefreshSelectedItemLinkedApps();
            RefreshTotp();
        }
    }

    public void SelectItem(string itemId)
    {
        var item = _session.Items.FirstOrDefault(i => string.Equals(i.Id, itemId, StringComparison.Ordinal));
        if (item is null)
        {
            return;
        }

        // Update both filters before selecting, so navigation never loads a transient first row.
        _deferFilter = true;
        try
        {
            if (item.IsTrashed)
            {
                SelectedCategory = VaultFilterCategory.Trash;
            }
            else if (!MatchesCategory(item))
            {
                ClearDirectorySelection();
            }

            SearchQuery = string.Empty;
        }
        finally
        {
            _deferFilter = false;
        }

        ApplyFilter(preferredId: itemId);
    }

    public void RefreshTotp(DateTimeOffset? now = null)
    {
        if (SelectedItem is null || !SelectedItem.HasTotp || !SelectedItem.CanViewPassword)
        {
            var emptySnap = _totpService.Compute(null, now);
            CurrentTotpCode = "------";
            TotpRemainingSeconds = emptySnap.RemainingSeconds;
            return;
        }

        if (SelectedItem.IsFromNativeCore)
        {
            var timeSnap = _totpService.Compute(null, now);
            TotpRemainingSeconds = timeSnap.RemainingSeconds;
            var secretResult = _session.TryTakeLoginSecret(SelectedItem.Id);
            if (secretResult.Ok && secretResult.Lease is not null)
            {
                using (secretResult.Lease)
                {
                    CurrentTotpCode = secretResult.Lease.ReadTotp() ?? "------";
                }
            }
            else
            {
                CurrentTotpCode = "------";
            }

            return;
        }

        var snapshot = _totpService.Compute(SelectedItem.TotpSecret, now);
        CurrentTotpCode = snapshot.Code;
        TotpRemainingSeconds = snapshot.RemainingSeconds;
    }

    public void ClearSensitiveViewState()
    {
        IsPasswordRevealed = false;
        RevealedPassword = null;
        CurrentTotpCode = "------";
        IsEditorOpen = false;
        IsDraftPasswordVisible = false;
        IsAssignAppDialogOpen = false;
        DraftPassword = string.Empty;
        DraftTotpSecret = string.Empty;
        DraftCardCvv = string.Empty;
        SelectedItem = null;
        FilteredItems.Clear();
        SelectedItemLinkedApps.Clear();
        ClearDirectoryModalState();
        RaiseEmptyStateNotifications();
    }

    [RelayCommand]
    private void SelectCategory(VaultFilterCategory category)
    {
        bool hadDirectorySelection = SelectedFolderId is not null
            || SelectedOrganizationId is not null
            || SelectedCollectionId is not null;

        if (category is not (VaultFilterCategory.Folder or VaultFilterCategory.Organization or VaultFilterCategory.Collection))
        {
            SelectedFolderId = null;
            SelectedOrganizationId = null;
            SelectedCollectionId = null;
            _selectedFolderSubtreeIds.Clear();
            _selectedCollectionSubtreeIds.Clear();
            _selectedFolderFullPath = string.Empty;
            _selectedOrganizationName = string.Empty;
            _selectedCollectionFullPath = string.Empty;
        }

        if (SelectedCategory == category)
        {
            if (hadDirectorySelection)
            {
                UpdateTreeSelectionVisuals();
                RaiseBreadcrumbNotifications();
                ApplyFilter();
            }

            return;
        }

        SelectedCategory = category;
    }

    [RelayCommand]
    private void ClearSearch()
    {
        SearchQuery = string.Empty;
    }

    [RelayCommand]
    private void ToggleRevealPassword()
    {
        if (SelectedItem is null || !SelectedItem.CanViewPassword)
        {
            return;
        }

        if (IsPasswordRevealed)
        {
            IsPasswordRevealed = false;
            RevealedPassword = null;
            return;
        }

        var secretResult = _session.TryTakeLoginSecret(SelectedItem.Id);
        if (secretResult.Ok && secretResult.Lease is not null)
        {
            using (secretResult.Lease)
            {
                RevealedPassword = secretResult.Lease.ReadPassword() ?? string.Empty;
                IsPasswordRevealed = true;
            }
        }
    }

    [RelayCommand]
    private void ToggleDraftPasswordVisibility()
    {
        IsDraftPasswordVisible = !IsDraftPasswordVisible;
    }

    [RelayCommand]
    private void OpenNewItem()
    {
        IsCreatingNew = true;
        IsDraftPasswordVisible = false;
        EditorErrorMessage = null;
        DraftId = string.Empty;
        DraftCategory = SelectedCategory switch
        {
            VaultFilterCategory.Card => VaultItemCategory.Card,
            VaultFilterCategory.Note => VaultItemCategory.Note,
            _ => VaultItemCategory.Login
        };
        DraftName = string.Empty;
        DraftUsername = string.Empty;
        DraftPassword = string.Empty;
        DraftTotpSecret = string.Empty;
        DraftCardHolder = string.Empty;
        DraftCardNumber = string.Empty;
        DraftCardExpiration = string.Empty;
        DraftCardCvv = string.Empty;
        DraftNotes = string.Empty;
        DraftIsFavorite = SelectedCategory == VaultFilterCategory.Favorites;

        DraftUriRules.Clear();
        DraftUriRules.Add(new UriRuleDraftViewModel(_matchingEngine, Loc));

        DraftBoundApps.Clear();
        foreach (var app in _session.DesktopApps)
        {
            DraftBoundApps.Add(new AppSelectionItem(app, isSelected: false));
        }

        PrepareEditorDirectoryChoicesForNew();
        IsEditorOpen = true;
    }

    [RelayCommand]
    private async Task OpenEditItemAsync()
    {
        if (SelectedItem is null)
        {
            return;
        }

        if (!SelectedItem.CanEdit)
        {
            NotifyToast(Loc["err.permissionDenied"]);
            return;
        }

        var item = SelectedItem;
        if (item.IsFromNativeCore)
        {
            try
            {
                await _session.LoadItemDetailAsync(item.Id);
            }
            catch
            {
                // Keep editor usable with already-loaded item metadata if detail refresh fails.
            }
        }

        IsCreatingNew = false;
        IsDraftPasswordVisible = false;
        EditorErrorMessage = null;
        DraftId = item.Id;
        DraftCategory = item.Category;
        DraftName = item.Name;
        DraftUsername = item.Username;
        DraftPassword = item.Password ?? string.Empty;
        DraftTotpSecret = item.TotpSecret ?? string.Empty;
        DraftCardHolder = item.CardHolder ?? string.Empty;
        DraftCardNumber = item.CardNumber ?? string.Empty;
        DraftCardExpiration = item.CardExpiration ?? string.Empty;
        DraftCardCvv = item.CardCvv ?? string.Empty;
        DraftNotes = item.Notes;
        DraftIsFavorite = item.IsFavorite;

        DraftUriRules.Clear();
        foreach (var rule in item.UriRules)
        {
            DraftUriRules.Add(new UriRuleDraftViewModel(_matchingEngine, Loc, rule.Pattern, rule.MatchMode));
        }

        if (DraftUriRules.Count == 0 && DraftCategory == VaultItemCategory.Login)
        {
            DraftUriRules.Add(new UriRuleDraftViewModel(_matchingEngine, Loc));
        }

        DraftBoundApps.Clear();
        foreach (var app in _session.DesktopApps)
        {
            bool bound = item.BoundAppIds.Contains(app.Id, StringComparer.OrdinalIgnoreCase);
            DraftBoundApps.Add(new AppSelectionItem(app, bound));
        }

        PrepareEditorDirectoryChoicesForEdit(item);
        IsEditorOpen = true;
    }

    [RelayCommand]
    private void AddUriRule()
    {
        DraftUriRules.Add(new UriRuleDraftViewModel(_matchingEngine, Loc));
    }

    [RelayCommand]
    private void RemoveUriRule(UriRuleDraftViewModel? rule)
    {
        if (rule is not null)
        {
            DraftUriRules.Remove(rule);
        }
    }

    [RelayCommand]
    private void QuickGeneratePassword()
    {
        DraftPassword = _passwordGenerator.GenerateOneOff();
        IsDraftPasswordVisible = true;
    }

    [RelayCommand]
    private async Task SaveItemAsync()
    {
        if (IsSaving)
        {
            return;
        }

        EditorErrorMessage = null;
        if (string.IsNullOrWhiteSpace(DraftName))
        {
            EditorErrorMessage = Loc["vault.errEmptyName"];
            return;
        }

        foreach (var rule in DraftUriRules)
        {
            rule.Revalidate();
            if (rule.IsRegexMode && !rule.IsRegexValid)
            {
                EditorErrorMessage = rule.RegexFeedback ?? Loc["af.errInvalidRegex"];
                return;
            }
        }

        VaultItemModel target;
        if (!IsCreatingNew && !string.IsNullOrWhiteSpace(DraftId))
        {
            target = _session.Items.FirstOrDefault(i => string.Equals(i.Id, DraftId, StringComparison.Ordinal))
                ?? new VaultItemModel { Id = DraftId };
            if (!target.CanEdit)
            {
                EditorErrorMessage = Loc["err.permissionDenied"];
                return;
            }
        }
        else
        {
            target = new VaultItemModel { Id = "item-" + Guid.NewGuid().ToString("N")[..8] };
        }

        if (IsCreatingNew)
        {
            if (SelectedDraftOrganization is { IsPersonal: false } org)
            {
                var chosenCols = DraftCollectionChoices
                    .Where(c => c.IsSelected)
                    .Select(c => c.CollectionId)
                    .ToList();
                if (chosenCols.Count == 0)
                {
                    EditorErrorMessage = Loc["vault.editorSelectCollectionRequired"];
                    return;
                }

                target.OrganizationId = org.OrganizationId;
                target.OrganizationName = org.Name;
                target.IsShared = true;
                target.CollectionIds.Clear();
                foreach (var cid in chosenCols)
                {
                    target.CollectionIds.Add(cid);
                }
            }
            else
            {
                target.OrganizationId = null;
                target.OrganizationName = null;
                target.IsShared = false;
                target.CollectionIds.Clear();
            }
        }
        else if (!target.IsPersonal && DraftCollectionChoices.Count > 0)
        {
            var chosenCols = DraftCollectionChoices
                .Where(c => c.IsSelected)
                .Select(c => c.CollectionId)
                .ToList();
            if (chosenCols.Count == 0)
            {
                EditorErrorMessage = Loc["vault.editorSelectCollectionRequired"];
                return;
            }

            target.CollectionIds.Clear();
            foreach (var cid in chosenCols)
            {
                target.CollectionIds.Add(cid);
            }
        }

        target.FolderId = SelectedDraftFolder?.FolderId;
        target.FolderName = SelectedDraftFolder is { FolderId: not null } ? SelectedDraftFolder.FullPath : null;

        target.Category = DraftCategory;
        target.Name = DraftName.Trim();
        target.Username = DraftUsername.Trim();
        if (target.CanViewPassword)
        {
            target.Password = string.IsNullOrEmpty(DraftPassword) ? null : DraftPassword;
            target.TotpSecret = string.IsNullOrWhiteSpace(DraftTotpSecret) ? null : DraftTotpSecret.Trim();
            target.HasTotp = !string.IsNullOrWhiteSpace(target.TotpSecret);
            target.CardNumber = string.IsNullOrWhiteSpace(DraftCardNumber) ? null : DraftCardNumber.Trim();
            target.CardCvv = string.IsNullOrWhiteSpace(DraftCardCvv) ? null : DraftCardCvv.Trim();
        }

        target.CardHolder = string.IsNullOrWhiteSpace(DraftCardHolder) ? null : DraftCardHolder.Trim();
        target.CardExpiration = string.IsNullOrWhiteSpace(DraftCardExpiration) ? null : DraftCardExpiration.Trim();
        target.Notes = DraftNotes;
        target.IsFavorite = DraftIsFavorite;

        target.UriRules.Clear();
        foreach (var rule in DraftUriRules)
        {
            if (!string.IsNullOrWhiteSpace(rule.Pattern))
            {
                target.UriRules.Add(new UriRuleModel { Pattern = rule.Pattern.Trim(), MatchMode = rule.MatchMode });
            }
        }

        target.BoundAppIds.Clear();
        foreach (var appSel in DraftBoundApps.Where(a => a.IsSelected))
        {
            target.BoundAppIds.Add(appSel.AppId);
        }

        IsSaving = true;
        try
        {
            var result = await _session.SaveVaultItemAsync(target, IsCreatingNew);
            if (!result.Ok)
            {
                EditorErrorMessage = MapFriendlyDirectoryError(result.ErrorCode, "vault.errSaveFailed");
                return;
            }

            string targetId = !string.IsNullOrWhiteSpace(result.ItemId) ? result.ItemId : target.Id;
            SelectItem(targetId);
            IsEditorOpen = false;
            IsDraftPasswordVisible = false;
            DraftPassword = string.Empty;
            DraftTotpSecret = string.Empty;
            DraftCardCvv = string.Empty;
            ToastRequested?.Invoke(this, Loc["vault.savedToast"]);
        }
        finally
        {
            IsSaving = false;
        }
    }

    [RelayCommand]
    private void CancelEdit()
    {
        IsEditorOpen = false;
        IsDraftPasswordVisible = false;
        EditorErrorMessage = null;
        DraftPassword = string.Empty;
        DraftTotpSecret = string.Empty;
        DraftCardCvv = string.Empty;
    }

    [RelayCommand]
    private async Task ToggleFavoriteAsync()
    {
        if (SelectedItem is null)
        {
            return;
        }

        if (!SelectedItem.CanEdit)
        {
            ToastRequested?.Invoke(this, Loc["err.permissionDenied"]);
            return;
        }

        var result = await _session.ToggleFavoriteAsync(SelectedItem.Id);
        if (!result.Ok)
        {
            ToastRequested?.Invoke(this, Loc["vault.errActionFailed"]);
        }
    }

    [RelayCommand]
    private async Task MoveToTrashAsync()
    {
        if (SelectedItem is null)
        {
            return;
        }

        if (!SelectedItem.CanEdit)
        {
            ToastRequested?.Invoke(this, Loc["err.permissionDenied"]);
            return;
        }

        var result = await _session.TrashItemAsync(SelectedItem.Id);
        ToastRequested?.Invoke(this, result.Ok ? Loc["vault.trashedToast"] : MapFriendlyDirectoryError(result.ErrorCode, "vault.errActionFailed"));
    }

    [RelayCommand]
    private async Task RestoreItemAsync()
    {
        if (SelectedItem is null)
        {
            return;
        }

        if (!SelectedItem.CanEdit)
        {
            ToastRequested?.Invoke(this, Loc["err.permissionDenied"]);
            return;
        }

        var result = await _session.RestoreItemAsync(SelectedItem.Id);
        ToastRequested?.Invoke(this, result.Ok ? Loc["vault.restoredToast"] : MapFriendlyDirectoryError(result.ErrorCode, "vault.errActionFailed"));
    }

    [RelayCommand]
    private async Task DeletePermanentlyAsync()
    {
        if (SelectedItem is null)
        {
            return;
        }

        if (!SelectedItem.CanEdit)
        {
            ToastRequested?.Invoke(this, Loc["err.permissionDenied"]);
            return;
        }

        var result = await _session.DeleteItemPermanentlyAsync(SelectedItem.Id);
        ToastRequested?.Invoke(this, result.Ok ? Loc["vault.deletedToast"] : MapFriendlyDirectoryError(result.ErrorCode, "vault.errActionFailed"));
    }

    [RelayCommand]
    private void DuplicateItem()
    {
        if (SelectedItem is null)
        {
            return;
        }

        if (!SelectedItem.CanViewPassword)
        {
            ToastRequested?.Invoke(this, Loc["perm.hiddenPwNotice"]);
            return;
        }

        var copy = _session.DuplicateItem(SelectedItem.Id);
        if (copy is not null)
        {
            SelectedItem = copy;
            ToastRequested?.Invoke(this, Loc["vault.duplicatedToast"]);
        }
    }

    [RelayCommand]
    private void OpenAssignAppDialog()
    {
        if (SelectedItem is null)
        {
            return;
        }

        AssignableApps.Clear();
        foreach (var app in _session.DesktopApps)
        {
            bool isBound = SelectedItem.BoundAppIds.Contains(app.Id, StringComparer.OrdinalIgnoreCase);
            AssignableApps.Add(new AppSelectionItem(app, isBound));
        }

        QuickNewAppName = string.Empty;
        QuickNewAppProcessName = string.Empty;
        IsAssignAppDialogOpen = true;
    }

    [RelayCommand]
    private void CloseAssignAppDialog()
    {
        IsAssignAppDialogOpen = false;
    }

    [RelayCommand]
    private void ToggleItemAppBinding(AppSelectionItem? selection)
    {
        if (SelectedItem is null || selection is null)
        {
            return;
        }

        if (selection.IsSelected)
        {
            _session.BindItemToApp(SelectedItem.Id, selection.AppId);
        }
        else
        {
            _session.UnbindItemFromApp(SelectedItem.Id, selection.AppId);
        }
    }

    [RelayCommand]
    private void QuickAddAndBindApp()
    {
        if (SelectedItem is null || string.IsNullOrWhiteSpace(QuickNewAppName) || string.IsNullOrWhiteSpace(QuickNewAppProcessName))
        {
            return;
        }

        var newRule = new DesktopAppRuleModel
        {
            Name = QuickNewAppName.Trim(),
            FillStrategy = AutofillStrategy.SmartAutofill,
            IsEnabled = true
        };
        newRule.MatchRules.Add(new AppMatchRuleItem(AppRuleTarget.ProcessName, QuickNewAppProcessName.Trim(), MatchMode.Exact));
        newRule.SyncLegacyRuleFields();

        var created = _session.AddDesktopApp(newRule);

        _session.BindItemToApp(SelectedItem.Id, created.Id);
        AssignableApps.Add(new AppSelectionItem(created, isSelected: true));
        QuickNewAppName = string.Empty;
        QuickNewAppProcessName = string.Empty;
        ToastRequested?.Invoke(this, Loc["af.addedToast"]);
    }

    [RelayCommand]
    private void UnbindAppFromSelectedItem(string? appId)
    {
        if (SelectedItem is null || string.IsNullOrWhiteSpace(appId))
        {
            return;
        }

        _session.UnbindItemFromApp(SelectedItem.Id, appId);
    }

    [RelayCommand]
    private void NavigateToAppRule(string? appId)
    {
        if (!string.IsNullOrWhiteSpace(appId))
        {
            NavigateToAutofillAppRequested?.Invoke(this, appId);
        }
    }

    partial void OnSelectedCategoryChanged(VaultFilterCategory value)
    {
        UpdateTreeSelectionVisuals();
        RaiseBreadcrumbNotifications();
        ApplyFilter();
    }

    partial void OnSearchQueryChanged(string? oldValue, string newValue) =>
        ApplyFilter(refreshEmptyState: string.IsNullOrWhiteSpace(oldValue) != string.IsNullOrWhiteSpace(newValue));

    partial void OnSelectedItemChanged(VaultItemModel? value)
    {
        IsPasswordRevealed = false;
        RevealedPassword = null;
        RefreshSelectedItemLinkedApps();
        RefreshTotp();
        RaiseSelectedItemPermissionNotifications();

        if (value is { IsFromNativeCore: true })
        {
            _ = LoadSelectedItemDetailAsync(value.Id);
        }
    }

    private async Task LoadSelectedItemDetailAsync(string itemId)
    {
        try
        {
            var detail = await _session.LoadItemDetailAsync(itemId);
            if (detail is not null && SelectedItem is not null && string.Equals(SelectedItem.Id, itemId, StringComparison.Ordinal))
            {
                RefreshSelectedItemLinkedApps();
                RefreshTotp();
                RaiseSelectedItemPermissionNotifications();
            }
        }
        catch
        {
            // Ignore detail load errors on lock/selection races.
        }
    }

    private void EmitSensitiveCopyToast(string fieldLabel, int autoClearSeconds)
    {
        string msg = autoClearSeconds > 0
            ? Loc.Format("vault.copiedSensitiveFmt", fieldLabel, autoClearSeconds)
            : Loc.Format("vault.copiedFieldFmt", fieldLabel);
        NotifyToast(msg);
    }

    private void UpdateCategoryCounts()
    {
        int favorites = 0, logins = 0, cards = 0, notes = 0;
        int shared = 0, personal = 0, unassigned = 0, trash = 0;
        foreach (var item in _session.Items)
        {
            if (item.IsTrashed)
            {
                trash++;
                continue;
            }

            switch (item.Category)
            {
                case VaultItemCategory.Login: logins++; break;
                case VaultItemCategory.Card: cards++; break;
                case VaultItemCategory.Note: notes++; break;
            }

            if (item.IsFavorite) favorites++;
            if (item.IsShared) shared++;
            if (item.IsPersonal)
            {
                personal++;
                if (string.IsNullOrWhiteSpace(item.FolderId)) unassigned++;
            }
        }

        AllCount = _session.Items.Count - trash;
        FavoritesCount = favorites;
        LoginCount = logins;
        CardCount = cards;
        NoteCount = notes;
        SharedCount = shared;
        PersonalCount = personal;
        UnassignedCount = unassigned;
        TrashCount = trash;
        RebuildDirectoryTrees();
    }

    private bool MatchesCategory(VaultItemModel item)
    {
        if (item.IsTrashed || SelectedCategory == VaultFilterCategory.Trash)
        {
            return item.IsTrashed && SelectedCategory == VaultFilterCategory.Trash;
        }

        return SelectedCategory switch
        {
            VaultFilterCategory.Favorites => item.IsFavorite,
            VaultFilterCategory.Login => item.Category == VaultItemCategory.Login,
            VaultFilterCategory.Card => item.Category == VaultItemCategory.Card,
            VaultFilterCategory.Note => item.Category == VaultItemCategory.Note,
            VaultFilterCategory.Shared => item.IsShared,
            VaultFilterCategory.PersonalVault => item.IsPersonal,
            VaultFilterCategory.UnassignedFolder => item.IsPersonal && string.IsNullOrWhiteSpace(item.FolderId),
            VaultFilterCategory.Folder => !string.IsNullOrWhiteSpace(item.FolderId) && _selectedFolderSubtreeIds.Contains(item.FolderId),
            VaultFilterCategory.Organization => string.Equals(item.OrganizationId, SelectedOrganizationId, StringComparison.OrdinalIgnoreCase),
            VaultFilterCategory.Collection => _selectedCollectionSubtreeIds.Overlaps(item.CollectionIds),
            _ => true
        };
    }

    private static bool MatchesSearch(VaultItemModel item, string needle)
    {
        if (needle.Length == 0 || item.Name.Contains(needle, StringComparison.OrdinalIgnoreCase)
            || item.NameEn?.Contains(needle, StringComparison.OrdinalIgnoreCase) == true
            || item.Username.Contains(needle, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        for (int i = 0; i < item.UriRules.Count; i++)
        {
            if (item.UriRules[i].Pattern.Contains(needle, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private void ApplyFilter(string? preferredId = null, bool refreshRows = false, bool refreshEmptyState = true)
    {
        if (_deferFilter)
        {
            return;
        }

        bool hadItems = HasFilteredItems;
        bool hadSelection = SelectedItem is not null;
        preferredId ??= SelectedItem?.Id;
        string needle = SearchQuery.Trim();
        VaultItemModel? preferred = null;
        var results = new List<VaultItemModel>();
        foreach (var item in _session.Items)
        {
            if (!MatchesCategory(item) || !MatchesSearch(item, needle))
            {
                continue;
            }

            results.Add(item);
            if (preferred is null && string.Equals(item.Id, preferredId, StringComparison.Ordinal))
            {
                preferred = item;
            }
        }

        // A Reset drops ListBox selection and scroll state. Keep the containers when
        // a filter yields the same instances, but rebind rows after in-place edits.
        if (refreshRows || !FilteredItems.SequenceEqual(results))
        {
            FilteredItems.ReplaceAll(results);
        }

        SelectedItem = preferred ?? results.FirstOrDefault();
        if (refreshEmptyState || hadItems != HasFilteredItems || hadSelection != (SelectedItem is not null))
        {
            RaiseEmptyStateNotifications();
        }
    }

    private void RaiseEmptyStateNotifications()
    {
        OnPropertyChanged(nameof(HasFilteredItems));
        OnPropertyChanged(nameof(IsSearchActive));
        OnPropertyChanged(nameof(ShowEmptyState));
        OnPropertyChanged(nameof(ShowStandardEmptyState));
        OnPropertyChanged(nameof(ShowLauncherEmptyHud));
        OnPropertyChanged(nameof(ShowLauncherDetailPod));
        OnPropertyChanged(nameof(ShowLauncherListPod));
        OnPropertyChanged(nameof(ShowLauncherSearchCap));
        OnPropertyChanged(nameof(ShowEmptyVaultState));
        OnPropertyChanged(nameof(ShowSearchEmptyState));
        OnPropertyChanged(nameof(ShowEmptyNewItemButton));
        OnPropertyChanged(nameof(ShowEmptyTrashIcon));
        OnPropertyChanged(nameof(ShowEmptyVaultIcon));
        OnPropertyChanged(nameof(ShowGorgeousEmptyVaultChibi));
        OnPropertyChanged(nameof(ShowGorgeousEmptyTrashChibi));
        OnPropertyChanged(nameof(ShowGorgeousSearchEmptyChibi));
        OnPropertyChanged(nameof(ShowFluentEmptyMascot));
        OnPropertyChanged(nameof(ShowEmptyFallbackIcon));
        OnPropertyChanged(nameof(ShowGorgeousDetailIdle));
        OnPropertyChanged(nameof(EmptyStateTitle));
        OnPropertyChanged(nameof(EmptyStateSubtitle));
    }

    private void RefreshSelectedItemLinkedApps()
    {
        var linked = SelectedItem is null
            ? Array.Empty<DesktopAppRuleModel>()
            : _matchingEngine.GetLinkedAppsForItem(_session.DesktopApps, SelectedItem);
        if (!SelectedItemLinkedApps.SequenceEqual(linked))
        {
            SelectedItemLinkedApps.ReplaceAll(linked);
        }
    }
}
