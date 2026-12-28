using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using KagiMio.Desktop.Models;
using KagiMio.Desktop.Services;
using KagiMio.Desktop.Services.Platform;

namespace KagiMio.Desktop.ViewModels;

public sealed partial class GeneratorViewModel : ObservableObject
{
    private readonly PasswordGeneratorService _generator;
    private readonly IProtectedClipboardService? _protectedClipboard;
    private readonly AppSettingsModel? _settings;
    private bool _suppressAutoGenerate;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsRandomMode))]
    [NotifyPropertyChangedFor(nameof(IsPassphraseMode))]
    private PasswordGeneratorMode _mode = PasswordGeneratorMode.RandomPassword;

    [ObservableProperty]
    private string _currentPassword = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StrengthLabel))]
    private int _strengthLevel = 4;

    [ObservableProperty]
    private int _length = 20;

    [ObservableProperty]
    private bool _includeUppercase = true;

    [ObservableProperty]
    private bool _includeLowercase = true;

    [ObservableProperty]
    private bool _includeDigits = true;

    [ObservableProperty]
    private bool _includeSymbols = true;

    [ObservableProperty]
    private string _customSymbols = PasswordGeneratorService.DefaultSymbols;

    [ObservableProperty]
    private bool _avoidAmbiguous = true;

    [ObservableProperty]
    private int _wordCount = 5;

    [ObservableProperty]
    private string _separator = "-";

    [ObservableProperty]
    private bool _capitalizeWords = true;

    [ObservableProperty]
    private bool _includeNumberInPassphrase = true;

    public GeneratorViewModel(
        PasswordGeneratorService generator,
        LocalizationService loc,
        IProtectedClipboardService? protectedClipboard = null,
        AppSettingsModel? settings = null)
    {
        _generator = generator;
        _protectedClipboard = protectedClipboard;
        _settings = settings;
        Loc = loc;

        if (_settings is not null)
        {
            _settings.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(AppSettingsModel.VisualStyle))
                {
                    OnPropertyChanged(nameof(IsGorgeousMode));
                    OnPropertyChanged(nameof(IsLauncherMode));
                    OnPropertyChanged(nameof(IsAnyAnimeMode));
                    OnPropertyChanged(nameof(ShowGorgeousDecorations));
                    OnPropertyChanged(nameof(ShowAnyDecorations));
                    OnPropertyChanged(nameof(EnableMicroAnimations));
                }
                else if (e.PropertyName == nameof(AppSettingsModel.EnableGorgeousDecorations))
                {
                    OnPropertyChanged(nameof(ShowGorgeousDecorations));
                    OnPropertyChanged(nameof(ShowAnyDecorations));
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
        }

        Loc.PropertyChanged += (_, _) => OnPropertyChanged(nameof(StrengthLabel));
        Regenerate();
    }

    public event EventHandler<string>? ToastRequested;

    public LocalizationService Loc { get; }

    public bool IsRandomMode => Mode == PasswordGeneratorMode.RandomPassword;

    public bool IsPassphraseMode => Mode == PasswordGeneratorMode.Passphrase;

    public bool IsGorgeousMode => (_settings?.VisualStyle ?? AppSettingsModel.DefaultVisualStyle) == VisualStyle.StarlightMio;

    public bool IsLauncherMode => (_settings?.VisualStyle ?? AppSettingsModel.DefaultVisualStyle) == VisualStyle.LauncherAstral;

    public bool IsAnyAnimeMode => IsGorgeousMode || IsLauncherMode;

    public bool ShowGorgeousDecorations => IsGorgeousMode && (_settings?.EnableGorgeousDecorations ?? true);

    public bool ShowAnyDecorations => IsAnyAnimeMode && (_settings?.EnableGorgeousDecorations ?? true);

    public bool EnableMicroAnimations => IsAnyAnimeMode && (_settings?.EnableMicroAnimations ?? true);

    public double LauncherPanelOpacity => _settings?.LauncherPanelOpacity ?? 0.62;

    public BulkObservableCollection<PasswordToken> CurrentTokens { get; } = [];

    public ObservableCollection<PasswordHistoryEntry> History { get; } = [];

    public bool HasHistory => History.Count > 0;

    public void NotifyToast(string message)
    {
        ToastRequested?.Invoke(this, message);
    }

    public bool CopyProtectedPassword(string? password)
    {
        if (string.IsNullOrEmpty(password) || _protectedClipboard is null)
        {
            return false;
        }

        int clearSeconds = _settings?.ClipboardClearSeconds ?? 30;
        bool excludeHistory = _settings?.ExcludeClipboardHistory ?? true;
        bool copied = _protectedClipboard.CopyText(
            password,
            isSensitive: true,
            excludeFromHistory: excludeHistory,
            autoClearSeconds: clearSeconds);

        if (copied)
        {
            string msg = clearSeconds > 0
                ? Loc.Format("vault.copiedSensitiveFmt", Loc["vault.passLabel"], clearSeconds)
                : Loc.Format("vault.copiedFieldFmt", Loc["vault.passLabel"]);
            NotifyToast(msg);
        }

        return copied;
    }

    public string StrengthLabel => StrengthLevel switch
    {
        >= 4 => Loc["gen.strengthVeryStrong"],
        3 => Loc["gen.strengthStrong"],
        2 => Loc["gen.strengthMedium"],
        _ => Loc["gen.strengthWeak"]
    };

    [RelayCommand]
    public void Regenerate()
    {
        var options = new PasswordGenerationOptions(
            Mode: Mode,
            Length: Length,
            IncludeUppercase: IncludeUppercase,
            IncludeLowercase: IncludeLowercase,
            IncludeDigits: IncludeDigits,
            IncludeSymbols: IncludeSymbols,
            CustomSymbols: CustomSymbols,
            AvoidAmbiguous: AvoidAmbiguous,
            WordCount: WordCount,
            Separator: Separator,
            CapitalizeWords: CapitalizeWords,
            IncludeNumberInPassphrase: IncludeNumberInPassphrase);

        var result = _generator.Generate(options);
        CurrentPassword = result.Value;
        StrengthLevel = result.StrengthLevel;

        // TokenizedPasswordText rebuilds its inlines on each collection notification.
        CurrentTokens.ReplaceAll(result.Tokens);
        SyncHistoryFromService();
    }

    [RelayCommand]
    private void SetMode(PasswordGeneratorMode targetMode)
    {
        Mode = targetMode;
    }

    [RelayCommand]
    private void ResetCustomSymbols()
    {
        CustomSymbols = PasswordGeneratorService.DefaultSymbols;
    }

    [RelayCommand]
    public void ClearHistory()
    {
        _generator.ClearHistory();
        SyncHistoryFromService();
        ToastRequested?.Invoke(this, Loc["gen.historyCleared"]);
    }

    public void ClearAll()
    {
        _generator.ClearAll();
        CurrentPassword = string.Empty;
        StrengthLevel = 0;
        CurrentTokens.Clear();
        History.Clear();
        OnPropertyChanged(nameof(HasHistory));
    }

    public void EnsureInitialValueAfterUnlock()
    {
        if (string.IsNullOrEmpty(CurrentPassword))
        {
            _suppressAutoGenerate = true;
            try
            {
                _generator.ClearAll();
            }
            finally
            {
                _suppressAutoGenerate = false;
            }

            Regenerate();
        }
    }

    private void SyncHistoryFromService()
    {
        bool hadHistory = HasHistory;
        var entries = _generator.History;
        if (entries.Count == 0)
        {
            if (hadHistory)
            {
                History.Clear();
            }
        }
        else
        {
            // Generation only prepends a new entry and removes duplicates or expired rows.
            // Keep the controls for surviving rows, including their selection and inline runs.
            int next = entries.Count - 1;
            for (int i = History.Count - 1; i >= 0; i--)
            {
                if (next >= 0 && ReferenceEquals(History[i], entries[next]))
                {
                    next--;
                }
                else
                {
                    History.RemoveAt(i);
                }
            }

            for (; next >= 0; next--)
            {
                History.Insert(0, entries[next]);
            }
        }

        if (hadHistory != HasHistory)
        {
            OnPropertyChanged(nameof(HasHistory));
        }
    }

    private void RegenerateIfActive()
    {
        if (!_suppressAutoGenerate)
        {
            Regenerate();
        }
    }

    partial void OnModeChanged(PasswordGeneratorMode value) => RegenerateIfActive();

    partial void OnLengthChanged(int value) => RegenerateIfActive();

    partial void OnIncludeUppercaseChanged(bool value) => RegenerateIfActive();

    partial void OnIncludeLowercaseChanged(bool value) => RegenerateIfActive();

    partial void OnIncludeDigitsChanged(bool value) => RegenerateIfActive();

    partial void OnIncludeSymbolsChanged(bool value) => RegenerateIfActive();

    partial void OnCustomSymbolsChanged(string value) => RegenerateIfActive();

    partial void OnAvoidAmbiguousChanged(bool value) => RegenerateIfActive();

    partial void OnWordCountChanged(int value) => RegenerateIfActive();

    partial void OnSeparatorChanged(string value) => RegenerateIfActive();

    partial void OnCapitalizeWordsChanged(bool value) => RegenerateIfActive();

    partial void OnIncludeNumberInPassphraseChanged(bool value) => RegenerateIfActive();
}
