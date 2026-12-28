using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using KagiMio.Desktop.Models;
using KagiMio.Desktop.Services;
using KagiMio.Desktop.Services.Autofill;

namespace KagiMio.Desktop.ViewModels;

public enum AutofillCopyFieldKind
{
    Username,
    Password,
    Totp
}

public sealed record AutofillCopyRequest(
    AutofillCandidateModel Candidate,
    AutofillCopyFieldKind Field);

public sealed partial class AutofillPopupViewModel : ObservableObject
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasTargetAppName))]
    private string _targetAppName = "QQ";

    [ObservableProperty]
    private string _targetProcessName = "QQ.exe";

    [ObservableProperty]
    private bool _isTargetVerified = true;

    [ObservableProperty]
    private bool _isDarkPreview;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowPopupSticker))]
    private bool _isGorgeousMode;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowPopupSticker))]
    private bool _isLauncherMode;

    [ObservableProperty]
    private bool _showGorgeousDecorations;

    [ObservableProperty]
    private bool _showLauncherDecorations;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowPopupSticker))]
    private bool _showMascot = true;

    [ObservableProperty]
    private bool _enableMicroAnimations;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsProtectedCopyAssistMode))]
    [NotifyPropertyChangedFor(nameof(FooterHintText))]
    private AutofillExecutionMode _executionMode = AutofillExecutionMode.DirectFill;

    [ObservableProperty]
    private AutofillTargetContext? _activeTarget;

    [ObservableProperty]
    private int _selectedIndex;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowCopyAssistBar))]
    private bool _isCopyAssistExpanded;

    [ObservableProperty]
    private string? _copyFeedbackText;

    [ObservableProperty]
    private string _statusText = string.Empty;

    [ObservableProperty]
    private bool _isDismissed;

    public AutofillPopupViewModel(LocalizationService loc, bool isDarkPreview = false)
    {
        Loc = loc;
        _isDarkPreview = isDarkPreview;

        LoadDefaultPreviewCandidates();
        Loc.PropertyChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(FooterHintText));
            UpdateIdleStatus();
        };
    }

    public event EventHandler<AutofillCandidateModel>? CandidateConfirmed;

    public event EventHandler<AutofillCopyRequest>? CopyFieldRequested;

    public event EventHandler<string>? LinkAccountRequested;

    public event EventHandler<AutofillCandidateModel>? SuggestionBindRequested;

    public event EventHandler? Dismissed;

    public LocalizationService Loc { get; }

    public ObservableCollection<AutofillCandidateModel> Candidates { get; } = [];

    public ObservableCollection<AutofillCandidateModel> SuggestedCandidates { get; } = [];

    public bool HasCandidates => Candidates.Count > 0;

    public bool HasSuggestedCandidates => SuggestedCandidates.Count > 0;

    public bool ShowSuggestionsState => !HasCandidates && HasSuggestedCandidates;

    public bool ShowNoAccountsEmptyState => !HasCandidates && !HasSuggestedCandidates;

    public bool HasTargetAppName => !string.IsNullOrWhiteSpace(TargetAppName);

    public bool ShowPopupSticker => (IsGorgeousMode || IsLauncherMode) && ShowMascot;

    public bool ShowAnyDecorations => ShowGorgeousDecorations || ShowLauncherDecorations;

    public void SyncVisualSettings(AppSettingsModel settings)
    {
        bool gorgeous = settings.VisualStyle == VisualStyle.StarlightMio;
        bool launcher = settings.VisualStyle == VisualStyle.LauncherAstral;
        IsGorgeousMode = gorgeous;
        IsLauncherMode = launcher;
        ShowGorgeousDecorations = gorgeous && settings.EnableGorgeousDecorations;
        ShowLauncherDecorations = launcher && settings.EnableGorgeousDecorations;
        ShowMascot = settings.ShowMascot;
        EnableMicroAnimations = (gorgeous || launcher) && settings.EnableMicroAnimations;
        OnPropertyChanged(nameof(ShowAnyDecorations));
    }

    public AutofillCandidateModel? SelectedCandidate =>
        SelectedIndex >= 0 && SelectedIndex < Candidates.Count ? Candidates[SelectedIndex] : null;

    public bool IsProtectedCopyAssistMode => ExecutionMode == AutofillExecutionMode.ProtectedCopyAssist;

    public bool ShowCopyAssistBar => IsProtectedCopyAssistMode && IsCopyAssistExpanded && SelectedCandidate is not null;

    public string FooterHintText =>
        !HasCandidates
            ? (HasSuggestedCandidates ? Loc["popup.suggestHint"] : Loc["popup.emptyHint"])
            : IsProtectedCopyAssistMode
                ? Loc["popup.copyAssistHint"]
                : Loc["popup.hint"];

    public void LoadCandidates(
        string appName,
        string processName,
        IEnumerable<AutofillCandidateModel> candidates,
        bool isVerified = true,
        AutofillExecutionMode executionMode = AutofillExecutionMode.DirectFill,
        AutofillTargetContext? target = null,
        IEnumerable<AutofillCandidateModel>? suggestedCandidates = null)
    {
        TargetAppName = appName;
        TargetProcessName = processName;
        IsTargetVerified = isVerified;
        ExecutionMode = executionMode;
        ActiveTarget = target;
        IsDismissed = false;
        IsCopyAssistExpanded = false;
        CopyFeedbackText = null;

        Candidates.Clear();
        foreach (var candidate in candidates)
        {
            Candidates.Add(candidate);
        }

        SuggestedCandidates.Clear();
        if (suggestedCandidates is not null && Candidates.Count == 0)
        {
            foreach (var suggested in suggestedCandidates)
            {
                SuggestedCandidates.Add(suggested);
            }
        }

        SelectedIndex = Candidates.Count > 0 ? 0 : -1;
        OnPropertyChanged(nameof(HasCandidates));
        OnPropertyChanged(nameof(HasSuggestedCandidates));
        OnPropertyChanged(nameof(ShowSuggestionsState));
        OnPropertyChanged(nameof(ShowNoAccountsEmptyState));
        OnPropertyChanged(nameof(HasTargetAppName));
        OnPropertyChanged(nameof(FooterHintText));
        OnPropertyChanged(nameof(SelectedCandidate));
        OnPropertyChanged(nameof(ShowCopyAssistBar));
        UpdateIdleStatus();
    }

    public void LoadDefaultPreviewCandidates()
    {
        var defaults = new[]
        {
            new AutofillCandidateModel("item-qq-main", Loc.IsEnglish ? "QQ Main" : "QQ 主号", "mio@example.com", "QQ", true, "Q"),
            new AutofillCandidateModel("item-qq-work", Loc.IsEnglish ? "QQ Work" : "QQ 工作号", "mio.work.design@example.test", "QQ", false, "Q"),
            new AutofillCandidateModel("item-steam", Loc.IsEnglish ? "Steam Main" : "Steam 主账号", "kagimio_player@example.test", "Steam", true, "S")
        };

        LoadCandidates("QQ", "QQ.exe", defaults, isVerified: true, executionMode: AutofillExecutionMode.DirectFill);
    }

    public void ShowCopyFeedback(string message)
    {
        CopyFeedbackText = message;
        StatusText = message;
    }

    [RelayCommand]
    public void MoveUp()
    {
        if (Candidates.Count == 0)
        {
            return;
        }

        IsDismissed = false;
        SelectedIndex = SelectedIndex <= 0 ? Candidates.Count - 1 : SelectedIndex - 1;
    }

    [RelayCommand]
    public void MoveDown()
    {
        if (Candidates.Count == 0)
        {
            return;
        }

        IsDismissed = false;
        SelectedIndex = (SelectedIndex + 1) % Candidates.Count;
    }

    [RelayCommand]
    public void ConfirmSelection()
    {
        var candidate = SelectedCandidate;
        if (candidate is null)
        {
            return;
        }

        IsDismissed = false;

        if (IsProtectedCopyAssistMode)
        {
            IsCopyAssistExpanded = true;
            CopyFeedbackText = null;
            OnPropertyChanged(nameof(ShowCopyAssistBar));
            return;
        }

        StatusText = $"{Loc["popup.filledStatus"]}{candidate.DisplayName} ({candidate.Username})";
        CandidateConfirmed?.Invoke(this, candidate);
    }

    [RelayCommand]
    public void SelectCandidate(AutofillCandidateModel? candidate)
    {
        if (candidate is null)
        {
            return;
        }

        int idx = Candidates.IndexOf(candidate);
        if (idx >= 0)
        {
            bool wasSame = SelectedIndex == idx;
            SelectedIndex = idx;
            if (IsProtectedCopyAssistMode)
            {
                IsCopyAssistExpanded = !wasSame || !IsCopyAssistExpanded;
                CopyFeedbackText = null;
                OnPropertyChanged(nameof(ShowCopyAssistBar));
                return;
            }

            ConfirmSelection();
        }
    }

    [RelayCommand]
    public void CopySelectedUsername()
    {
        RequestCopyField(AutofillCopyFieldKind.Username);
    }

    [RelayCommand]
    public void CopySelectedPassword()
    {
        RequestCopyField(AutofillCopyFieldKind.Password);
    }

    [RelayCommand]
    public void CopySelectedTotp()
    {
        RequestCopyField(AutofillCopyFieldKind.Totp);
    }

    [RelayCommand]
    public void BindSuggestedCandidate(AutofillCandidateModel? candidate)
    {
        if (candidate is null)
        {
            return;
        }

        SuggestionBindRequested?.Invoke(this, candidate);
    }

    [RelayCommand]
    public void LinkAccount()
    {
        string appRuleId = ActiveTarget?.AppRuleId ?? string.Empty;
        LinkAccountRequested?.Invoke(this, appRuleId);
    }

    [RelayCommand]
    public void Cancel()
    {
        IsDismissed = true;
        IsCopyAssistExpanded = false;
        CopyFeedbackText = null;
        StatusText = Loc["popup.dismissedStatus"];
        Dismissed?.Invoke(this, EventArgs.Empty);
    }

    partial void OnSelectedIndexChanged(int value)
    {
        CopyFeedbackText = null;
        OnPropertyChanged(nameof(SelectedCandidate));
        OnPropertyChanged(nameof(ShowCopyAssistBar));
        UpdateIdleStatus();
    }

    private void RequestCopyField(AutofillCopyFieldKind field)
    {
        var candidate = SelectedCandidate;
        if (candidate is null)
        {
            return;
        }

        CopyFieldRequested?.Invoke(this, new AutofillCopyRequest(candidate, field));
    }

    private void UpdateIdleStatus()
    {
        if (IsDismissed)
        {
            StatusText = Loc["popup.dismissedStatus"];
            return;
        }

        var candidate = SelectedCandidate;
        StatusText = candidate is null
            ? string.Empty
            : $"{Loc["popup.idleStatus"]}{candidate.DisplayName}";
    }
}
