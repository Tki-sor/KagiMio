using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using KagiMio.Desktop.Models;
using KagiMio.Desktop.Services;

namespace KagiMio.Desktop.ViewModels;

public sealed partial class AuthViewModel : ObservableObject
{
    private readonly VaultSessionService _session;
    private ActiveKdfInfo? _discoveredChallengeKdf;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsUnlockMode))]
    private bool _isLoginMode;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowServerUrlField))]
    private ServerType _selectedServerType = ServerType.BitwardenOfficialUs;

    [ObservableProperty]
    private string _serverUrl = "https://vault.example.com";

    [ObservableProperty]
    private string _email = string.Empty;

    [ObservableProperty]
    private string _masterPassword = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowArgon2Fields))]
    [NotifyPropertyChangedFor(nameof(ShowPbkdf2Fields))]
    private KdfAlgorithmOption _selectedKdfAlgorithm = KdfAlgorithmOption.Auto;

    [ObservableProperty]
    private string _argon2MemoryMibInput = "32";

    [ObservableProperty]
    private string _argon2IterationsInput = "6";

    [ObservableProperty]
    private string _argon2ParallelismInput = "4";

    [ObservableProperty]
    private string _pbkdf2IterationsInput = "600000";

    [ObservableProperty]
    private string _twoFactorCode = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TwoFactorLabelText))]
    private bool _isTwoFactorRequired;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TwoFactorLabelText))]
    private bool _isDeviceVerificationRequired;

    [ObservableProperty]
    private bool _canSendEmailCode;

    [ObservableProperty]
    private bool _emailCodeRequested;

    [ObservableProperty]
    private string? _infoMessage;

    [ObservableProperty]
    private bool _isPasswordVisible;

    [ObservableProperty]
    private bool _isBusy;

    [ObservableProperty]
    private string? _errorMessage;

    public AuthViewModel(VaultSessionService session, LocalizationService loc)
    {
        _session = session;
        Loc = loc;

        Email = session.CurrentEmail;
        if (string.Equals(session.CurrentServerUrl, VaultSessionService.OfficialBitwardenEuUrl, StringComparison.OrdinalIgnoreCase))
        {
            SelectedServerType = ServerType.BitwardenOfficialEu;
        }
        else if (!string.IsNullOrWhiteSpace(session.CurrentServerUrl)
            && !string.Equals(session.CurrentServerUrl, VaultSessionService.OfficialBitwardenUsUrl, StringComparison.OrdinalIgnoreCase))
        {
            SelectedServerType = ServerType.SelfHostedVaultwarden;
            ServerUrl = session.CurrentServerUrl;
        }
        else
        {
            SelectedServerType = ServerType.BitwardenOfficialUs;
        }

        // Default to Login view when logged out; Unlock view when a local locked account exists.
        _isLoginMode = session.SessionState == CoreVaultState.LoggedOut;

        _session.Settings.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(AppSettingsModel.VisualStyle)
                or nameof(AppSettingsModel.EnableGorgeousDecorations)
                or nameof(AppSettingsModel.EnableMicroAnimations)
                or nameof(AppSettingsModel.ShowMascot)
                or nameof(AppSettingsModel.LauncherPanelOpacity)
                or nameof(AppSettingsModel.EnableWindowsHello))
            {
                OnPropertyChanged(nameof(IsGorgeousMode));
                OnPropertyChanged(nameof(IsLauncherMode));
                OnPropertyChanged(nameof(IsPureFluentMode));
                OnPropertyChanged(nameof(IsAnyAnimeMode));
                OnPropertyChanged(nameof(ShowGorgeousDecorations));
                OnPropertyChanged(nameof(ShowLauncherDecorations));
                OnPropertyChanged(nameof(ShowAnyDecorations));
                OnPropertyChanged(nameof(EnableMicroAnimations));
                OnPropertyChanged(nameof(LauncherPanelOpacity));
                OnPropertyChanged(nameof(ShowHeroArtwork));
                OnPropertyChanged(nameof(ShowHeroAbstract));
                OnPropertyChanged(nameof(ShowFluentWatermark));
                OnPropertyChanged(nameof(ShowMascot));
                OnPropertyChanged(nameof(EnableWindowsHello));
                OnPropertyChanged(nameof(ShowWindowsHelloButton));
            }
        };

        Loc.PropertyChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(TwoFactorLabelText));
        };
    }

    public event EventHandler? Authenticated;

    public Func<nint>? OwnerWindowHandleProvider { get; set; }

    internal ActiveKdfInfo? DiscoveredChallengeKdf => _discoveredChallengeKdf;

    internal Func<string, string, string, string?, KdfLoginConfig?, Task<CoreOperationResult>>? LoginExecutorForTest { get; set; }

    internal Func<string, string, string, KdfLoginConfig?, Task<CoreOperationResult>>? EmailCodeExecutorForTest { get; set; }

    public LocalizationService Loc { get; }

    public bool IsUnlockMode => !IsLoginMode;

    public bool ShowServerUrlField => SelectedServerType == ServerType.SelfHostedVaultwarden;

    public bool ShowArgon2Fields => SelectedKdfAlgorithm == KdfAlgorithmOption.Argon2id;

    public bool ShowPbkdf2Fields => SelectedKdfAlgorithm == KdfAlgorithmOption.Pbkdf2Sha256;

    public string ResolveEffectiveServerUrl() => SelectedServerType switch
    {
        ServerType.BitwardenOfficialUs => VaultSessionService.OfficialBitwardenUsUrl,
        ServerType.BitwardenOfficialEu => VaultSessionService.OfficialBitwardenEuUrl,
        _ => ServerUrl.Trim()
    };

    public bool CanReturnToUnlock => _session.SessionState == CoreVaultState.Locked;

    public string CurrentAccountEmail => _session.CurrentEmail;

    public string UserInitial => _session.UserInitial;

    public bool HasUserInitial => _session.HasUserInitial;

    public bool IsGorgeousMode => _session.Settings.VisualStyle == VisualStyle.StarlightMio;

    public bool IsLauncherMode => _session.Settings.VisualStyle == VisualStyle.LauncherAstral;

    public bool IsPureFluentMode => _session.Settings.VisualStyle == VisualStyle.Fluent;

    public bool IsAnyAnimeMode => IsGorgeousMode || IsLauncherMode;

    public bool ShowGorgeousDecorations => IsGorgeousMode && _session.Settings.EnableGorgeousDecorations;

    public bool ShowLauncherDecorations => IsLauncherMode && _session.Settings.EnableGorgeousDecorations;

    public bool ShowAnyDecorations => IsAnyAnimeMode && _session.Settings.EnableGorgeousDecorations;

    public bool EnableMicroAnimations => IsAnyAnimeMode && _session.Settings.EnableMicroAnimations;

    public double LauncherPanelOpacity => _session.Settings.LauncherPanelOpacity;

    public bool ShowHeroArtwork => IsGorgeousMode && _session.Settings.ShowMascot;

    public bool ShowHeroAbstract => IsGorgeousMode && !_session.Settings.ShowMascot;

    public bool ShowFluentWatermark => IsPureFluentMode && _session.Settings.ShowMascot;

    public bool ShowMascot => _session.Settings.ShowMascot;

    public bool EnableWindowsHello => _session.Settings.EnableWindowsHello;

    public bool ShowWindowsHelloButton =>
        _session.IsWindowsHelloEnrolled && _session.IsWindowsHelloAvailable;

    public string TwoFactorLabelText =>
        IsDeviceVerificationRequired ? Loc["auth.deviceCodeLabel"] : Loc["auth.twoFactorLabel"];

    public async Task RefreshHelloAvailabilityAsync()
    {
        await _session.RefreshWindowsHelloAvailabilityAsync();
        OnPropertyChanged(nameof(ShowWindowsHelloButton));
    }

    public void RefreshAccountSummary()
    {
        if (!string.IsNullOrWhiteSpace(_session.CurrentEmail))
        {
            Email = _session.CurrentEmail;
        }

        OnPropertyChanged(nameof(CurrentAccountEmail));
        OnPropertyChanged(nameof(UserInitial));
        OnPropertyChanged(nameof(HasUserInitial));
        OnPropertyChanged(nameof(IsGorgeousMode));
        OnPropertyChanged(nameof(IsLauncherMode));
        OnPropertyChanged(nameof(IsPureFluentMode));
        OnPropertyChanged(nameof(IsAnyAnimeMode));
        OnPropertyChanged(nameof(ShowGorgeousDecorations));
        OnPropertyChanged(nameof(ShowLauncherDecorations));
        OnPropertyChanged(nameof(ShowAnyDecorations));
        OnPropertyChanged(nameof(EnableMicroAnimations));
        OnPropertyChanged(nameof(LauncherPanelOpacity));
        OnPropertyChanged(nameof(ShowHeroArtwork));
        OnPropertyChanged(nameof(ShowHeroAbstract));
        OnPropertyChanged(nameof(ShowFluentWatermark));
        OnPropertyChanged(nameof(ShowMascot));
        OnPropertyChanged(nameof(EnableWindowsHello));
        OnPropertyChanged(nameof(ShowWindowsHelloButton));
        OnPropertyChanged(nameof(CanReturnToUnlock));
    }

    public void ResetSensitiveInputs()
    {
        MasterPassword = string.Empty;
        TwoFactorCode = string.Empty;
        IsTwoFactorRequired = false;
        IsDeviceVerificationRequired = false;
        CanSendEmailCode = false;
        EmailCodeRequested = false;
        IsPasswordVisible = false;
        ErrorMessage = null;
        InfoMessage = null;
        _discoveredChallengeKdf = null;
    }

    partial void OnEmailChanged(string value) => _discoveredChallengeKdf = null;

    partial void OnSelectedServerTypeChanged(ServerType value) => _discoveredChallengeKdf = null;

    partial void OnServerUrlChanged(string value) => _discoveredChallengeKdf = null;

    partial void OnSelectedKdfAlgorithmChanged(KdfAlgorithmOption value)
    {
        if (value != KdfAlgorithmOption.Auto)
        {
            _discoveredChallengeKdf = null;
        }
    }

    [RelayCommand]
    private void TogglePasswordVisibility()
    {
        IsPasswordVisible = !IsPasswordVisible;
    }

    [RelayCommand]
    private void SwitchToLogin()
    {
        ErrorMessage = null;
        InfoMessage = null;
        MasterPassword = string.Empty;
        TwoFactorCode = string.Empty;
        IsTwoFactorRequired = false;
        IsDeviceVerificationRequired = false;
        CanSendEmailCode = false;
        EmailCodeRequested = false;
        IsPasswordVisible = false;
        _discoveredChallengeKdf = null;
        IsLoginMode = true;
    }

    [RelayCommand]
    private void BackToUnlock()
    {
        ErrorMessage = null;
        InfoMessage = null;
        MasterPassword = string.Empty;
        TwoFactorCode = string.Empty;
        IsTwoFactorRequired = false;
        IsDeviceVerificationRequired = false;
        CanSendEmailCode = false;
        EmailCodeRequested = false;
        IsPasswordVisible = false;
        _discoveredChallengeKdf = null;
        IsLoginMode = false;
    }

    [RelayCommand]
    private async Task UnlockWithPasswordAsync()
    {
        if (IsBusy)
        {
            return;
        }

        ErrorMessage = null;
        InfoMessage = null;
        if (string.IsNullOrWhiteSpace(MasterPassword))
        {
            ErrorMessage = Loc["auth.errEmptyPw"];
            return;
        }

        IsBusy = true;
        try
        {
            var result = await _session.UnlockWithMasterPasswordAsync(MasterPassword);
            MasterPassword = string.Empty;
            IsPasswordVisible = false;

            if (!result.Ok)
            {
                ErrorMessage = MapCoreError(result.ErrorCode);
                return;
            }

            RefreshAccountSummary();
            Authenticated?.Invoke(this, EventArgs.Empty);
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task UnlockWithHelloAsync()
    {
        if (IsBusy)
        {
            return;
        }

        ErrorMessage = null;
        InfoMessage = null;
        IsBusy = true;
        try
        {
            nint ownerHwnd = OwnerWindowHandleProvider?.Invoke() ?? 0;
            var result = await _session.UnlockWithWindowsHelloAsync(ownerHwnd);
            MasterPassword = string.Empty;
            if (result.Ok)
            {
                RefreshAccountSummary();
                Authenticated?.Invoke(this, EventArgs.Empty);
            }
            else
            {
                ErrorMessage = MapCoreError(result.ErrorCode);
            }
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task SendEmailCodeAsync()
    {
        if (IsBusy)
        {
            return;
        }

        ErrorMessage = null;
        InfoMessage = null;

        string trimmedEmail = Email.Trim();
        string effectiveServer = ResolveEffectiveServerUrl();

        if (string.IsNullOrWhiteSpace(trimmedEmail) || string.IsNullOrWhiteSpace(MasterPassword) || string.IsNullOrWhiteSpace(effectiveServer))
        {
            ErrorMessage = Loc["auth.errEmptyPw"];
            return;
        }

        if (!TryBuildKdfConfig(out var kdfConfig, out var kdfError))
        {
            ErrorMessage = kdfError;
            return;
        }

        IsBusy = true;
        try
        {
            var result = EmailCodeExecutorForTest is not null
                ? await EmailCodeExecutorForTest(effectiveServer, trimmedEmail, MasterPassword, kdfConfig)
                : await _session.RequestEmailCodeAsync(effectiveServer, trimmedEmail, MasterPassword, kdfConfig);
            if (result.Ok)
            {
                EmailCodeRequested = true;
                InfoMessage = Loc["auth.emailCodeSent"];
            }
            else
            {
                ErrorMessage = MapCoreError(result.ErrorCode);
            }
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task LoginAndSyncAsync()
    {
        if (IsBusy)
        {
            return;
        }

        ErrorMessage = null;
        InfoMessage = null;
        string trimmedEmail = Email.Trim();
        if (string.IsNullOrWhiteSpace(trimmedEmail) || !trimmedEmail.Contains('@', StringComparison.Ordinal))
        {
            ErrorMessage = Loc["auth.errEmptyEmail"];
            return;
        }

        if (string.IsNullOrWhiteSpace(MasterPassword))
        {
            ErrorMessage = Loc["auth.errEmptyPw"];
            return;
        }

        string effectiveServer = ResolveEffectiveServerUrl();

        if (string.IsNullOrWhiteSpace(effectiveServer))
        {
            ErrorMessage = Loc["auth.errEmptyServerUrl"];
            return;
        }

        if (!TryBuildKdfConfig(out var kdfConfig, out var kdfError))
        {
            ErrorMessage = kdfError;
            return;
        }

        string? formattedCode = FormatTwoFactorSubmission(TwoFactorCode);

        IsBusy = true;
        try
        {
            var result = LoginExecutorForTest is not null
                ? await LoginExecutorForTest(effectiveServer, trimmedEmail, MasterPassword, formattedCode, kdfConfig)
                : await _session.LoginAndSyncAsync(
                    effectiveServer,
                    trimmedEmail,
                    MasterPassword,
                    formattedCode,
                    kdfConfig);

            if (!result.Ok)
            {
                bool isChallenge = result.ErrorCode is "KM-TWO-FACTOR-REQUIRED" or "KM-DEVICE-VERIFICATION-REQUIRED";
                if (isChallenge)
                {
                    IsTwoFactorRequired = true;
                    IsDeviceVerificationRequired = result.ErrorCode == "KM-DEVICE-VERIFICATION-REQUIRED";
                    CanSendEmailCode = result.TwoFactorProviders.Any(p => string.Equals(p, "email", StringComparison.OrdinalIgnoreCase));
                    if (result.MatchedKdf is not null)
                    {
                        _discoveredChallengeKdf = result.MatchedKdf;
                    }
                    // Keep MasterPassword during active 2FA step so user only enters verification code.
                }
                else
                {
                    MasterPassword = string.Empty;
                    IsPasswordVisible = false;
                }

                ErrorMessage = MapCoreError(result.ErrorCode);
                return;
            }

            ResetSensitiveInputs();
            RefreshAccountSummary();
            Authenticated?.Invoke(this, EventArgs.Empty);
        }
        finally
        {
            IsBusy = false;
        }
    }

    internal static KdfLoginConfig? ToKdfLoginConfig(ActiveKdfInfo? info)
    {
        if (info is null || string.IsNullOrWhiteSpace(info.Algorithm) || info.Iterations <= 0)
        {
            return null;
        }

        if (string.Equals(info.Algorithm, "argon2id", StringComparison.OrdinalIgnoreCase) &&
            info.MemoryMib is > 0 &&
            info.Parallelism is > 0)
        {
            return new KdfLoginConfig(
                KdfAlgorithmOption.Argon2id,
                info.Iterations,
                info.MemoryMib.Value,
                info.Parallelism.Value);
        }

        if (string.Equals(info.Algorithm, "pbkdf2", StringComparison.OrdinalIgnoreCase))
        {
            return new KdfLoginConfig(KdfAlgorithmOption.Pbkdf2Sha256, info.Iterations);
        }

        return null;
    }

    internal bool TryBuildKdfConfig(out KdfLoginConfig? kdfConfig, out string? validationError)
    {
        validationError = null;
        switch (SelectedKdfAlgorithm)
        {
            case KdfAlgorithmOption.Auto:
                kdfConfig = ToKdfLoginConfig(_discoveredChallengeKdf);
                return true;

            case KdfAlgorithmOption.Argon2id:
            {
                bool memOk = TryParseWholeInt(Argon2MemoryMibInput, out int memoryMib) && memoryMib is >= 16 and <= 1024;
                bool iterOk = TryParseWholeInt(Argon2IterationsInput, out int iterations) && iterations is >= 2 and <= 100;
                bool parOk = TryParseWholeInt(Argon2ParallelismInput, out int parallelism) && parallelism is >= 1 and <= 16;
                if (!memOk || !iterOk || !parOk)
                {
                    kdfConfig = null;
                    validationError = Loc["auth.errInvalidKdfArgon2"];
                    return false;
                }

                kdfConfig = new KdfLoginConfig(KdfAlgorithmOption.Argon2id, iterations, memoryMib, parallelism);
                return true;
            }

            case KdfAlgorithmOption.Pbkdf2Sha256:
            {
                bool iterOk = TryParseWholeInt(Pbkdf2IterationsInput, out int iterations) && iterations is >= 5000 and <= 100_000_000;
                if (!iterOk)
                {
                    kdfConfig = null;
                    validationError = Loc["auth.errInvalidKdfPbkdf2"];
                    return false;
                }

                kdfConfig = new KdfLoginConfig(KdfAlgorithmOption.Pbkdf2Sha256, iterations);
                return true;
            }

            default:
                kdfConfig = null;
                return true;
        }
    }

    private static bool TryParseWholeInt(string? raw, out int value)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            value = 0;
            return false;
        }

        string cleaned = raw.Trim().Replace(",", string.Empty, StringComparison.Ordinal).Replace("_", string.Empty, StringComparison.Ordinal);
        return int.TryParse(cleaned, NumberStyles.None, CultureInfo.InvariantCulture, out value);
    }

    private string? FormatTwoFactorSubmission(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        string trimmed = raw.Trim();
        if (trimmed.Contains(':', StringComparison.Ordinal))
        {
            return trimmed;
        }

        if (IsDeviceVerificationRequired)
        {
            return "device:" + trimmed;
        }

        if (EmailCodeRequested)
        {
            return "email:" + trimmed;
        }

        return trimmed;
    }

    internal string MapCoreError(string? errorCode)
    {
        if (string.IsNullOrWhiteSpace(errorCode))
        {
            return Loc["auth.errGeneric"];
        }

        string normalized = errorCode.Trim();

        if (normalized.EndsWith("-LFP", StringComparison.OrdinalIgnoreCase)
            && SelectedKdfAlgorithm == KdfAlgorithmOption.Auto)
        {
            return Loc["auth.errKdfPreloginHint"];
        }

        if (normalized.StartsWith("KM-400-", StringComparison.OrdinalIgnoreCase)
            || normalized.StartsWith("KM-401-", StringComparison.OrdinalIgnoreCase)
            || string.Equals(normalized, "KM-INVALID-CREDENTIALS", StringComparison.OrdinalIgnoreCase))
        {
            return SelectedKdfAlgorithm == KdfAlgorithmOption.Auto
                ? Loc["auth.errInvalidCredentials"]
                : Loc["auth.errInvalidCredentialsKdf"];
        }

        if (string.Equals(normalized, "KM-INVALID-KDF", StringComparison.OrdinalIgnoreCase))
        {
            return Loc["auth.errInvalidKdf"];
        }

        if (normalized.StartsWith("KM-5", StringComparison.OrdinalIgnoreCase)
            || string.Equals(normalized, "KM-SERVER", StringComparison.OrdinalIgnoreCase))
        {
            return Loc["auth.errServer"];
        }

        return normalized.ToUpperInvariant() switch
        {
            "KM-WRONG-PASSWORD" => Loc["auth.errWrongPassword"],
            "KM-TWO-FACTOR-REQUIRED" or "KM-DEVICE-VERIFICATION-REQUIRED" => Loc["auth.errTwoFactorRequired"],
            "KM-INVALID-CODE" => Loc["auth.errInvalidCode"],
            "KM-CLIENT-VERSION" => Loc["auth.errClientVersion"],
            "KM-HELLO-CANCELED" => Loc["auth.errHelloCanceled"],
            "KM-HELLO-UNAVAILABLE" => Loc["auth.errHelloUnavailable"],
            "KM-DEVICE-UNLOCK-INVALID" or "KM-DEVICE-UNLOCK-NOT-CONFIGURED" => Loc["auth.errHelloInvalidated"],
            "KM-INSECURE-URL" => Loc["auth.errInsecureUrl"],
            "KM-NETWORK" => Loc["auth.errNetwork"],
            "KM-CRYPTO" => Loc["auth.errCrypto"],
            "KM-SESSION-EXPIRED" => Loc["auth.errSessionExpired"],
            _ => Loc["auth.errGeneric"]
        };
    }
}
