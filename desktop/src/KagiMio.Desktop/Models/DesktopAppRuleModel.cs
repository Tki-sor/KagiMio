using System.Collections.ObjectModel;
using System.Collections.Specialized;
using CommunityToolkit.Mvvm.ComponentModel;
using KagiMio.Desktop.Services;

namespace KagiMio.Desktop.Models;

public enum AppRuleTarget
{
    ProcessName,
    WindowTitle
}

public sealed partial class AppMatchRuleItem : ObservableObject
{
    private static readonly MatchingRuleEngine SharedValidator = new();

    [ObservableProperty]
    private AppRuleTarget _target = AppRuleTarget.ProcessName;

    [ObservableProperty]
    private string _pattern = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsRegexMode))]
    private MatchMode _matchMode = MatchMode.Exact;

    [ObservableProperty]
    private bool _isRegexValid = true;

    [ObservableProperty]
    private string? _regexFeedback;

    public AppMatchRuleItem()
    {
    }

    public AppMatchRuleItem(AppRuleTarget target, string pattern, MatchMode matchMode = MatchMode.Exact)
    {
        _target = target;
        _pattern = pattern ?? string.Empty;
        _matchMode = matchMode;
        Revalidate(SharedValidator, null);
    }

    public bool IsRegexMode => MatchMode == MatchMode.Regex;

    public void Revalidate(MatchingRuleEngine? engine = null, LocalizationService? loc = null)
    {
        if (MatchMode != MatchMode.Regex)
        {
            IsRegexValid = true;
            RegexFeedback = null;
            return;
        }

        var validator = engine ?? SharedValidator;
        var res = validator.ValidateRegex(Pattern);
        IsRegexValid = res.IsValid;
        if (loc is not null)
        {
            RegexFeedback = res.IsEmpty
                ? loc["vault.rxEmpty"]
                : res.IsValid
                    ? loc["vault.rxValid"]
                    : loc["vault.rxInvalidPrefix"] + res.ErrorMessage;
        }
        else
        {
            RegexFeedback = res.IsValid ? null : res.ErrorMessage;
        }
    }

    partial void OnPatternChanged(string value) => Revalidate(SharedValidator, null);

    partial void OnMatchModeChanged(MatchMode value) => Revalidate(SharedValidator, null);
}

public sealed partial class DesktopAppRuleModel : ObservableObject
{
    private bool _hasExplicitMatchRules;

    [ObservableProperty]
    private string _id = string.Empty;

    [ObservableProperty]
    private string _name = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RuleSummary))]
    private string _processName = string.Empty;

    [ObservableProperty]
    private MatchMode _processMatchMode = MatchMode.Exact;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RuleSummary))]
    private string _windowTitlePattern = string.Empty;

    [ObservableProperty]
    private MatchMode _windowTitleMatchMode = MatchMode.Contains;

    [ObservableProperty]
    private bool _isEnabled = true;

    [ObservableProperty]
    private AutofillStrategy _fillStrategy = AutofillStrategy.SmartAutofill;

    [ObservableProperty]
    private string _iconGlyph = "A";

    public DesktopAppRuleModel()
    {
        MatchRules.CollectionChanged += OnMatchRulesCollectionChanged;
    }

    public ObservableCollection<AppMatchRuleItem> MatchRules { get; } = [];

    public bool HasExplicitMatchRules => _hasExplicitMatchRules;

    /// <summary>
    /// Concise primary rule summary for the app header subtitle (e.g. "QQ.exe" or "QQ.exe (+1)").
    /// </summary>
    public string RuleSummary
    {
        get
        {
            var active = GetEffectiveMatchRules()
                .Where(r => r.MatchMode != MatchMode.Never && !string.IsNullOrWhiteSpace(r.Pattern))
                .ToList();

            if (active.Count == 0)
            {
                return ProcessName;
            }

            var primary = active.FirstOrDefault(r => r.Target == AppRuleTarget.ProcessName) ?? active[0];
            string primaryText = primary.Pattern.Trim();
            return active.Count > 1 ? $"{primaryText} (+{active.Count - 1})" : primaryText;
        }
    }

    public void MarkMatchRulesInitialized()
    {
        _hasExplicitMatchRules = true;
        OnPropertyChanged(nameof(RuleSummary));
    }

    public void EnsureMatchRulesInitialized()
    {
        if (_hasExplicitMatchRules)
        {
            SyncLegacyRuleFields();
            return;
        }

        if (MatchRules.Count == 0)
        {
            if (ProcessMatchMode != MatchMode.Never && !string.IsNullOrWhiteSpace(ProcessName))
            {
                MatchRules.Add(new AppMatchRuleItem(AppRuleTarget.ProcessName, ProcessName.Trim(), NormalizeAppRuleMode(ProcessMatchMode)));
            }

            if (WindowTitleMatchMode != MatchMode.Never && !string.IsNullOrWhiteSpace(WindowTitlePattern))
            {
                MatchRules.Add(new AppMatchRuleItem(AppRuleTarget.WindowTitle, WindowTitlePattern.Trim(), NormalizeAppRuleMode(WindowTitleMatchMode)));
            }
        }

        _hasExplicitMatchRules = true;
        SyncLegacyRuleFields();
    }

    public void SyncLegacyRuleFields()
    {
        if (!_hasExplicitMatchRules && MatchRules.Count == 0)
        {
            OnPropertyChanged(nameof(RuleSummary));
            return;
        }

        var firstProc = MatchRules.FirstOrDefault(r =>
            r.Target == AppRuleTarget.ProcessName &&
            r.MatchMode != MatchMode.Never &&
            !string.IsNullOrWhiteSpace(r.Pattern));

        if (firstProc is not null)
        {
            ProcessName = firstProc.Pattern.Trim();
            ProcessMatchMode = firstProc.MatchMode;
        }
        else
        {
            ProcessName = string.Empty;
            ProcessMatchMode = MatchMode.Exact;
        }

        var firstTitle = MatchRules.FirstOrDefault(r =>
            r.Target == AppRuleTarget.WindowTitle &&
            r.MatchMode != MatchMode.Never &&
            !string.IsNullOrWhiteSpace(r.Pattern));

        if (firstTitle is not null)
        {
            WindowTitlePattern = firstTitle.Pattern.Trim();
            WindowTitleMatchMode = firstTitle.MatchMode;
        }
        else
        {
            WindowTitlePattern = string.Empty;
            WindowTitleMatchMode = MatchMode.Contains;
        }

        OnPropertyChanged(nameof(RuleSummary));
    }

    public IReadOnlyList<AppMatchRuleItem> GetEffectiveMatchRules()
    {
        if (_hasExplicitMatchRules || MatchRules.Count > 0)
        {
            return MatchRules;
        }

        var list = new List<AppMatchRuleItem>(2);
        if (ProcessMatchMode != MatchMode.Never && !string.IsNullOrWhiteSpace(ProcessName))
        {
            list.Add(new AppMatchRuleItem(AppRuleTarget.ProcessName, ProcessName.Trim(), ProcessMatchMode));
        }

        if (WindowTitleMatchMode != MatchMode.Never && !string.IsNullOrWhiteSpace(WindowTitlePattern))
        {
            list.Add(new AppMatchRuleItem(AppRuleTarget.WindowTitle, WindowTitlePattern.Trim(), WindowTitleMatchMode));
        }

        return list;
    }

    public static MatchMode NormalizeAppRuleMode(MatchMode mode)
    {
        return mode switch
        {
            MatchMode.Exact => MatchMode.Exact,
            MatchMode.Contains => MatchMode.Contains,
            MatchMode.Regex => MatchMode.Regex,
            _ => MatchMode.Exact
        };
    }

    private void OnMatchRulesCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        _hasExplicitMatchRules = true;
        OnPropertyChanged(nameof(RuleSummary));
    }
}
