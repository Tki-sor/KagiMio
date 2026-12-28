using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using KagiMio.Desktop.Models;
using KagiMio.Desktop.Services;

namespace KagiMio.Desktop.ViewModels;

public sealed partial class VaultItemSelectionItem : ObservableObject
{
    public VaultItemSelectionItem(VaultItemModel item, bool isLinked)
    {
        Item = item;
        _isLinked = isLinked;
    }

    public VaultItemModel Item { get; }

    public string ItemId => Item.Id;

    public string Name => Item.Name;

    public string Username => Item.Username;

    [ObservableProperty]
    private bool _isLinked;
}

public sealed partial class DesktopAutofillViewModel : ObservableObject
{
    private readonly VaultSessionService _session;
    private readonly MatchingRuleEngine _matchingEngine;
    private readonly List<AppMatchRuleItem> _subscribedMatchRules = [];
    private DesktopAppRuleModel? _subscribedApp;

    [ObservableProperty]
    private DesktopAppRuleModel? _selectedApp;

    [ObservableProperty]
    private bool _isAdvancedRulesExpanded;

    [ObservableProperty]
    private bool _isProcessRegexValid = true;

    [ObservableProperty]
    private string? _processRegexFeedback;

    [ObservableProperty]
    private bool _isWindowTitleRegexValid = true;

    [ObservableProperty]
    private string? _windowTitleRegexFeedback;

    [ObservableProperty]
    private string _ruleTestInput = string.Empty;

    [ObservableProperty]
    private bool? _ruleTestMatched;

    [ObservableProperty]
    private string _ruleTestStatusText = string.Empty;

    [ObservableProperty]
    private bool _isLinkAccountDialogOpen;

    [ObservableProperty]
    private bool _isAddCustomAppDialogOpen;

    [ObservableProperty]
    private string _newAppName = string.Empty;

    [ObservableProperty]
    private string _newAppProcessName = string.Empty;

    [ObservableProperty]
    private MatchMode _newAppProcessMatchMode = MatchMode.Exact;

    [ObservableProperty]
    private AutofillStrategy _newAppStrategy = AutofillStrategy.SmartAutofill;

    [ObservableProperty]
    private string? _newAppErrorMessage;

    public DesktopAutofillViewModel(
        VaultSessionService session,
        MatchingRuleEngine matchingEngine,
        LocalizationService loc)
    {
        _session = session;
        _matchingEngine = matchingEngine;
        Loc = loc;

        _session.ItemsOrBindingsChanged += (_, _) => RefreshLinkedItems();
        _session.Settings.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(AppSettingsModel.EnableDesktopAutofill))
            {
                OnPropertyChanged(nameof(IsDesktopAutofillEnabled));
            }
            else if (e.PropertyName == nameof(AppSettingsModel.VisualStyle))
            {
                OnPropertyChanged(nameof(IsGorgeousMode));
                OnPropertyChanged(nameof(IsLauncherMode));
                OnPropertyChanged(nameof(IsAnyAnimeMode));
                OnPropertyChanged(nameof(ShowGorgeousDecorations));
                OnPropertyChanged(nameof(EnableMicroAnimations));
            }
            else if (e.PropertyName == nameof(AppSettingsModel.EnableGorgeousDecorations))
            {
                OnPropertyChanged(nameof(ShowGorgeousDecorations));
            }
            else if (e.PropertyName == nameof(AppSettingsModel.EnableMicroAnimations))
            {
                OnPropertyChanged(nameof(EnableMicroAnimations));
            }
            else if (e.PropertyName == nameof(AppSettingsModel.LauncherPanelOpacity))
            {
                OnPropertyChanged(nameof(LauncherPanelOpacity));
            }
        };
        Loc.PropertyChanged += (_, _) => ReevaluateRulesAndTest();

        SelectedApp = _session.DesktopApps.FirstOrDefault();
        RefreshLinkedItems();
        ReevaluateRulesAndTest();
    }

    public event EventHandler<string>? NavigateToVaultItemRequested;

    public event EventHandler<string>? ToastRequested;

    public LocalizationService Loc { get; }

    public ObservableCollection<DesktopAppRuleModel> Apps => _session.DesktopApps;

    public BulkObservableCollection<VaultItemModel> LinkedVaultItems { get; } = [];

    public BulkObservableCollection<VaultItemSelectionItem> LinkableVaultItems { get; } = [];

    public bool HasLinkedVaultItems => LinkedVaultItems.Count > 0;

    public bool HasMatchRules => SelectedApp is not null && SelectedApp.MatchRules.Count > 0;

    public bool IsGorgeousMode => _session.Settings.VisualStyle == VisualStyle.StarlightMio;

    public bool IsLauncherMode => _session.Settings.VisualStyle == VisualStyle.LauncherAstral;

    public bool IsAnyAnimeMode => IsGorgeousMode || IsLauncherMode;

    public bool ShowGorgeousDecorations => IsGorgeousMode && _session.Settings.EnableGorgeousDecorations;

    public bool EnableMicroAnimations => IsAnyAnimeMode && _session.Settings.EnableMicroAnimations;

    public double LauncherPanelOpacity => _session.Settings.LauncherPanelOpacity;

    public bool IsDesktopAutofillEnabled
    {
        get => _session.Settings.EnableDesktopAutofill;
        set
        {
            if (_session.Settings.EnableDesktopAutofill != value)
            {
                _session.Settings.EnableDesktopAutofill = value;
                OnPropertyChanged();
            }
        }
    }

    public void SelectApp(string appId)
    {
        var match = Apps.FirstOrDefault(a => string.Equals(a.Id, appId, StringComparison.OrdinalIgnoreCase));
        if (match is not null)
        {
            SelectedApp = match;
        }
    }

    public void RefreshLinkedItems()
    {
        var linked = SelectedApp is null
            ? Array.Empty<VaultItemModel>()
            : _matchingEngine.GetLinkedItemsForApp(_session.Items, SelectedApp.Id);
        if (!LinkedVaultItems.SequenceEqual(linked))
        {
            LinkedVaultItems.ReplaceAll(linked);
            OnPropertyChanged(nameof(HasLinkedVaultItems));
        }
    }

    public bool BindAccountToSelectedApp(string itemId)
    {
        if (SelectedApp is null)
        {
            return false;
        }

        return _session.BindItemToApp(itemId, SelectedApp.Id);
    }

    public bool UnbindAccountFromSelectedApp(string itemId)
    {
        if (SelectedApp is null)
        {
            return false;
        }

        return _session.UnbindItemFromApp(itemId, SelectedApp.Id);
    }

    [RelayCommand]
    private void SelectAppCommandExecute(DesktopAppRuleModel? app)
    {
        if (app is not null)
        {
            SelectedApp = app;
        }
    }

    [RelayCommand]
    private void ToggleAdvancedRules()
    {
        IsAdvancedRulesExpanded = !IsAdvancedRulesExpanded;
    }

    [RelayCommand]
    private void AddMatchRule()
    {
        if (SelectedApp is null)
        {
            return;
        }

        SelectedApp.EnsureMatchRulesInitialized();
        var item = new AppMatchRuleItem(AppRuleTarget.ProcessName, string.Empty, MatchMode.Exact);
        SelectedApp.MatchRules.Add(item);
        SelectedApp.SyncLegacyRuleFields();
        ReevaluateRulesAndTest();
    }

    [RelayCommand]
    private void RemoveMatchRule(AppMatchRuleItem? item)
    {
        if (SelectedApp is null || item is null)
        {
            return;
        }

        SelectedApp.EnsureMatchRulesInitialized();
        SelectedApp.MatchRules.Remove(item);
        SelectedApp.SyncLegacyRuleFields();
        ReevaluateRulesAndTest();
    }

    [RelayCommand]
    private void OpenLinkAccountDialog()
    {
        if (SelectedApp is null)
        {
            return;
        }

        var appId = SelectedApp.Id;
        LinkableVaultItems.ReplaceAll(_session.Items
            .Where(i => !i.IsTrashed && i.Category == VaultItemCategory.Login)
            .Select(i => new VaultItemSelectionItem(i, i.BoundAppIds.Contains(appId, StringComparer.OrdinalIgnoreCase))));

        IsLinkAccountDialogOpen = true;
    }

    [RelayCommand]
    private void CloseLinkAccountDialog()
    {
        IsLinkAccountDialogOpen = false;
    }

    [RelayCommand]
    private void ToggleAccountLink(VaultItemSelectionItem? entry)
    {
        if (SelectedApp is null || entry is null)
        {
            return;
        }

        if (entry.IsLinked)
        {
            _session.BindItemToApp(entry.ItemId, SelectedApp.Id);
        }
        else
        {
            _session.UnbindItemFromApp(entry.ItemId, SelectedApp.Id);
        }
    }

    [RelayCommand]
    private void UnlinkAccount(string? itemId)
    {
        if (!string.IsNullOrWhiteSpace(itemId))
        {
            UnbindAccountFromSelectedApp(itemId);
        }
    }

    [RelayCommand]
    private void NavigateToVaultItem(string? itemId)
    {
        if (!string.IsNullOrWhiteSpace(itemId))
        {
            NavigateToVaultItemRequested?.Invoke(this, itemId);
        }
    }

    [RelayCommand]
    private void OpenAddCustomAppDialog()
    {
        NewAppName = string.Empty;
        NewAppProcessName = string.Empty;
        NewAppProcessMatchMode = MatchMode.Exact;
        NewAppStrategy = AutofillStrategy.SmartAutofill;
        NewAppErrorMessage = null;
        IsAddCustomAppDialogOpen = true;
    }

    [RelayCommand]
    private void CloseAddCustomAppDialog()
    {
        IsAddCustomAppDialogOpen = false;
        NewAppErrorMessage = null;
    }

    [RelayCommand]
    private void ConfirmAddCustomApp()
    {
        NewAppErrorMessage = null;
        if (string.IsNullOrWhiteSpace(NewAppName) || string.IsNullOrWhiteSpace(NewAppProcessName))
        {
            NewAppErrorMessage = Loc["af.errAppEmpty"];
            return;
        }

        if (NewAppProcessMatchMode == MatchMode.Regex && !_matchingEngine.ValidateRegex(NewAppProcessName).IsValid)
        {
            NewAppErrorMessage = Loc["af.errInvalidRegex"];
            return;
        }

        var ruleModel = new DesktopAppRuleModel
        {
            Name = NewAppName.Trim(),
            FillStrategy = NewAppStrategy,
            IsEnabled = true
        };
        ruleModel.MatchRules.Add(new AppMatchRuleItem(
            AppRuleTarget.ProcessName,
            NewAppProcessName.Trim(),
            DesktopAppRuleModel.NormalizeAppRuleMode(NewAppProcessMatchMode)));
        ruleModel.SyncLegacyRuleFields();

        var created = _session.AddDesktopApp(ruleModel);
        SelectedApp = created;
        IsAddCustomAppDialogOpen = false;
        ToastRequested?.Invoke(this, Loc["af.addedToast"]);
    }

    [RelayCommand]
    private void RemoveSelectedApp()
    {
        if (SelectedApp is null)
        {
            return;
        }

        string id = SelectedApp.Id;
        _session.RemoveDesktopApp(id);
        SelectedApp = Apps.FirstOrDefault();
    }

    partial void OnSelectedAppChanged(DesktopAppRuleModel? value)
    {
        DetachSelectedAppListeners();

        _subscribedApp = value;
        if (_subscribedApp is not null)
        {
            _subscribedApp.EnsureMatchRulesInitialized();
            _subscribedApp.PropertyChanged += OnSelectedAppPropertyChanged;
            _subscribedApp.MatchRules.CollectionChanged += OnSelectedAppMatchRulesChanged;
            ResubscribeMatchRuleItems(_subscribedApp);
        }

        OnPropertyChanged(nameof(HasMatchRules));
        RefreshLinkedItems();
        ReevaluateRulesAndTest();
    }

    partial void OnRuleTestInputChanged(string value) => ReevaluateRulesAndTest();

    private void DetachSelectedAppListeners()
    {
        if (_subscribedApp is not null)
        {
            _subscribedApp.PropertyChanged -= OnSelectedAppPropertyChanged;
            _subscribedApp.MatchRules.CollectionChanged -= OnSelectedAppMatchRulesChanged;
        }

        foreach (AppMatchRuleItem item in _subscribedMatchRules)
        {
            item.PropertyChanged -= OnMatchRuleItemPropertyChanged;
        }

        _subscribedMatchRules.Clear();
    }

    private void ResubscribeMatchRuleItems(DesktopAppRuleModel app)
    {
        foreach (AppMatchRuleItem item in _subscribedMatchRules)
        {
            item.PropertyChanged -= OnMatchRuleItemPropertyChanged;
        }

        _subscribedMatchRules.Clear();
        foreach (AppMatchRuleItem item in app.MatchRules)
        {
            item.PropertyChanged += OnMatchRuleItemPropertyChanged;
            _subscribedMatchRules.Add(item);
        }
    }

    private void OnSelectedAppMatchRulesChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (_subscribedApp is not null)
        {
            ResubscribeMatchRuleItems(_subscribedApp);
            _subscribedApp.SyncLegacyRuleFields();
        }

        OnPropertyChanged(nameof(HasMatchRules));
        ReevaluateRulesAndTest();
    }

    private void OnMatchRuleItemPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(AppMatchRuleItem.Target)
            or nameof(AppMatchRuleItem.Pattern)
            or nameof(AppMatchRuleItem.MatchMode))
        {
            _subscribedApp?.SyncLegacyRuleFields();
            ReevaluateRulesAndTest();
        }
    }

    private void OnSelectedAppPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(DesktopAppRuleModel.ProcessName)
            or nameof(DesktopAppRuleModel.ProcessMatchMode)
            or nameof(DesktopAppRuleModel.WindowTitlePattern)
            or nameof(DesktopAppRuleModel.WindowTitleMatchMode))
        {
            ReevaluateRulesAndTest();
        }
    }

    public void ReevaluateRulesAndTest()
    {
        if (SelectedApp is null)
        {
            IsProcessRegexValid = true;
            ProcessRegexFeedback = null;
            IsWindowTitleRegexValid = true;
            WindowTitleRegexFeedback = null;
            RuleTestMatched = null;
            RuleTestStatusText = Loc["af.ruleIdle"];
            return;
        }

        bool procAllValid = true;
        string? procFeedback = null;
        bool titleAllValid = true;
        string? titleFeedback = null;

        foreach (AppMatchRuleItem item in SelectedApp.MatchRules)
        {
            item.Revalidate(_matchingEngine, Loc);
            if (item.MatchMode == MatchMode.Regex)
            {
                if (item.Target == AppRuleTarget.ProcessName)
                {
                    if (!item.IsRegexValid)
                    {
                        procAllValid = false;
                        procFeedback = item.RegexFeedback;
                    }
                    else if (procFeedback is null)
                    {
                        procFeedback = item.RegexFeedback;
                    }
                }
                else
                {
                    if (!item.IsRegexValid)
                    {
                        titleAllValid = false;
                        titleFeedback = item.RegexFeedback;
                    }
                    else if (titleFeedback is null)
                    {
                        titleFeedback = item.RegexFeedback;
                    }
                }
            }
        }

        IsProcessRegexValid = procAllValid;
        ProcessRegexFeedback = procFeedback;
        IsWindowTitleRegexValid = titleAllValid;
        WindowTitleRegexFeedback = titleFeedback;

        if (string.IsNullOrWhiteSpace(RuleTestInput))
        {
            RuleTestMatched = null;
            RuleTestStatusText = Loc["af.ruleIdle"];
            return;
        }

        var test = _matchingEngine.TestDesktopAppRule(SelectedApp, RuleTestInput);
        if (!test.IsValid)
        {
            RuleTestMatched = false;
            RuleTestStatusText = Loc["af.errInvalidRegex"];
            return;
        }

        RuleTestMatched = test.IsMatch;
        RuleTestStatusText = test.IsMatch ? Loc["af.ruleHit"] : Loc["af.ruleMiss"];
    }
}
