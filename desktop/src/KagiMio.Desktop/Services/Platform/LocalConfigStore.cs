using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using KagiMio.Desktop.Models;

namespace KagiMio.Desktop.Services.Platform;

/// <summary>
/// Persists strictly non-secret desktop preferences, custom desktop autofill rules,
/// and per-item local binding overlays into desktop-config.json inside the KagiMio data directory.
/// </summary>
public sealed class LocalConfigStore
{
    public const string ConfigFileName = "desktop-config.json";
    public const int CurrentSchemaVersion = 1;

    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters =
        {
            new JsonStringEnumConverter(JsonNamingPolicy.CamelCase)
        }
    };

    public LocalConfigStore(string dataDirectory)
    {
        if (string.IsNullOrWhiteSpace(dataDirectory))
        {
            throw new ArgumentException("Data directory must not be empty.", nameof(dataDirectory));
        }

        DataDirectory = Path.GetFullPath(dataDirectory);
        ConfigFilePath = Path.Combine(DataDirectory, ConfigFileName);
    }

    public string DataDirectory { get; }

    public string ConfigFilePath { get; }

    public bool LastLoadRecoveredFromCorruption { get; private set; }

    public string? LastCorruptBackupPath { get; private set; }

    public static string GetDefaultKagiMioDataDirectory()
    {
        string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return Path.Combine(localAppData, "KagiMio");
    }

    public DesktopConfigData Load()
    {
        LastLoadRecoveredFromCorruption = false;
        LastCorruptBackupPath = null;

        if (!File.Exists(ConfigFilePath))
        {
            return DesktopConfigData.CreateDefault();
        }

        try
        {
            string json = File.ReadAllText(ConfigFilePath, Encoding.UTF8);
            if (string.IsNullOrWhiteSpace(json))
            {
                BackupCorruptFile();
                return DesktopConfigData.CreateDefault();
            }

            DesktopConfigData? parsed = JsonSerializer.Deserialize<DesktopConfigData>(json, SerializerOptions);
            if (parsed is null)
            {
                BackupCorruptFile();
                return DesktopConfigData.CreateDefault();
            }

            return Normalize(parsed);
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            BackupCorruptFile();
            return DesktopConfigData.CreateDefault();
        }
    }

    public void Save(DesktopConfigData config)
    {
        ArgumentNullException.ThrowIfNull(config);

        Directory.CreateDirectory(DataDirectory);

        DesktopConfigData sanitized = Normalize(config);
        sanitized.SchemaVersion = CurrentSchemaVersion;
        sanitized.UpdatedAtUtc = DateTimeOffset.UtcNow;

        string json = JsonSerializer.Serialize(sanitized, SerializerOptions);
        string tempPath = Path.Combine(
            DataDirectory,
            $"{ConfigFileName}.{Guid.NewGuid():N}.tmp");

        try
        {
            using (var stream = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            using (var writer = new StreamWriter(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false)))
            {
                writer.Write(json);
                writer.Flush();
                stream.Flush(flushToDisk: true);
            }

            File.Move(tempPath, ConfigFilePath, overwrite: true);
        }
        finally
        {
            if (File.Exists(tempPath))
            {
                try
                {
                    File.Delete(tempPath);
                }
                catch
                {
                    // Best-effort cleanup of temp file on failure.
                }
            }
        }
    }

    private void BackupCorruptFile()
    {
        LastLoadRecoveredFromCorruption = true;
        try
        {
            if (!File.Exists(ConfigFilePath))
            {
                return;
            }

            string stamp = DateTimeOffset.UtcNow.ToString("yyyyMMddHHmmssfff");
            string backupPath = Path.Combine(DataDirectory, $"{ConfigFileName}.corrupt.{stamp}.bak");
            File.Move(ConfigFilePath, backupPath, overwrite: true);
            LastCorruptBackupPath = backupPath;
        }
        catch
        {
            // Never crash on backup failure.
        }
    }

    private static DesktopConfigData Normalize(DesktopConfigData source)
    {
        AppSettingsSnapshot settings = source.Settings ?? new AppSettingsSnapshot();
        var normalizedSettings = new AppSettingsSnapshot
        {
            ThemePreference = Enum.IsDefined(settings.ThemePreference) ? settings.ThemePreference : ThemePreference.System,
            VisualStyle = Enum.IsDefined(settings.VisualStyle) ? settings.VisualStyle : AppSettingsModel.DefaultVisualStyle,
            UseCpuRendering = settings.UseCpuRendering,
            FrameRateLimit = AppSettingsModel.NormalizeFrameRateLimit(settings.FrameRateLimit),
            EnableVSync = settings.EnableVSync,
            BackgroundAmbienceOpacity = NormalizeOpacity(settings.BackgroundAmbienceOpacity),
            LauncherPanelOpacity = NormalizeLauncherOpacity(settings.LauncherPanelOpacity),
            LauncherSceneId = LauncherSceneCatalog.NormalizeSceneId(settings.LauncherSceneId),
            EnableGorgeousDecorations = settings.EnableGorgeousDecorations,
            EnableMicroAnimations = settings.EnableMicroAnimations,
            Language = string.IsNullOrWhiteSpace(settings.Language) ? "zh-CN" : settings.Language.Trim(),
            ShowMascot = settings.ShowMascot,
            LaunchAtStartup = settings.LaunchAtStartup,
            LockShortcut = string.IsNullOrWhiteSpace(settings.LockShortcut)
                ? AppSettingsModel.DefaultLockShortcut
                : settings.LockShortcut.Trim(),
            AutoLockMinutes = Math.Max(0, settings.AutoLockMinutes),
            LockOnScreenLock = settings.LockOnScreenLock,
            EnableWindowsHello = settings.EnableWindowsHello,
            ClipboardClearSeconds = Math.Max(0, settings.ClipboardClearSeconds),
            ExcludeClipboardHistory = settings.ExcludeClipboardHistory,
            AutoSync = settings.AutoSync,
            EnableDesktopAutofill = settings.EnableDesktopAutofill
        };

        var normalizedRules = new List<DesktopAppRuleSnapshot>();
        if (source.DesktopAppRules is not null)
        {
            var seenIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (DesktopAppRuleSnapshot rule in source.DesktopAppRules)
            {
                if (rule is null || string.IsNullOrWhiteSpace(rule.Id))
                {
                    continue;
                }

                string id = rule.Id.Trim();
                if (!seenIds.Add(id))
                {
                    continue;
                }

                string legacyProc = (rule.ProcessName ?? string.Empty).Trim();
                MatchMode legacyProcMode = Enum.IsDefined(rule.ProcessMatchMode) ? rule.ProcessMatchMode : MatchMode.Exact;
                string legacyTitle = (rule.WindowTitlePattern ?? string.Empty).Trim();
                MatchMode legacyTitleMode = Enum.IsDefined(rule.WindowTitleMatchMode) ? rule.WindowTitleMatchMode : MatchMode.Contains;

                List<AppMatchRuleSnapshot> normalizedMatchRules;
                if (rule.MatchRules is not null)
                {
                    normalizedMatchRules = new List<AppMatchRuleSnapshot>(rule.MatchRules.Count);
                    foreach (AppMatchRuleSnapshot item in rule.MatchRules)
                    {
                        if (item is null)
                        {
                            continue;
                        }

                        string pattern = (item.Pattern ?? string.Empty).Trim();
                        if (string.IsNullOrWhiteSpace(pattern))
                        {
                            continue;
                        }

                        AppRuleTarget target = Enum.IsDefined(item.Target) ? item.Target : AppRuleTarget.ProcessName;
                        MatchMode mode = Enum.IsDefined(item.MatchMode)
                            ? DesktopAppRuleModel.NormalizeAppRuleMode(item.MatchMode)
                            : MatchMode.Exact;
                        normalizedMatchRules.Add(new AppMatchRuleSnapshot
                        {
                            Target = target,
                            Pattern = pattern,
                            MatchMode = mode
                        });
                    }
                }
                else
                {
                    // Backward-compatible migration from older desktop-config.json without MatchRules:
                    // migrate ProcessName; skip old broken seeded QQ "^QQ.*登录$" default and empty title patterns,
                    // while preserving any custom non-default window title rule.
                    normalizedMatchRules = new List<AppMatchRuleSnapshot>(2);
                    if (legacyProcMode != MatchMode.Never && !string.IsNullOrWhiteSpace(legacyProc))
                    {
                        normalizedMatchRules.Add(new AppMatchRuleSnapshot
                        {
                            Target = AppRuleTarget.ProcessName,
                            Pattern = legacyProc,
                            MatchMode = DesktopAppRuleModel.NormalizeAppRuleMode(legacyProcMode)
                        });
                    }

                    bool isLegacyBrokenQqTitle =
                        string.Equals(id, "qq", StringComparison.OrdinalIgnoreCase) &&
                        string.Equals(legacyTitle, "^QQ.*登录$", StringComparison.Ordinal);

                    if (!isLegacyBrokenQqTitle &&
                        legacyTitleMode != MatchMode.Never &&
                        !string.IsNullOrWhiteSpace(legacyTitle))
                    {
                        normalizedMatchRules.Add(new AppMatchRuleSnapshot
                        {
                            Target = AppRuleTarget.WindowTitle,
                            Pattern = legacyTitle,
                            MatchMode = DesktopAppRuleModel.NormalizeAppRuleMode(legacyTitleMode)
                        });
                    }
                }

                AppMatchRuleSnapshot? primaryProc = normalizedMatchRules.FirstOrDefault(r => r.Target == AppRuleTarget.ProcessName);
                AppMatchRuleSnapshot? primaryTitle = normalizedMatchRules.FirstOrDefault(r => r.Target == AppRuleTarget.WindowTitle);

                normalizedRules.Add(new DesktopAppRuleSnapshot
                {
                    Id = id,
                    Name = (rule.Name ?? string.Empty).Trim(),
                    ProcessName = primaryProc?.Pattern ?? string.Empty,
                    ProcessMatchMode = primaryProc?.MatchMode ?? MatchMode.Exact,
                    WindowTitlePattern = primaryTitle?.Pattern ?? string.Empty,
                    WindowTitleMatchMode = primaryTitle?.MatchMode ?? MatchMode.Contains,
                    MatchRules = normalizedMatchRules,
                    IsEnabled = rule.IsEnabled,
                    FillStrategy = Enum.IsDefined(rule.FillStrategy) ? rule.FillStrategy : AutofillStrategy.SmartAutofill,
                    IconGlyph = string.IsNullOrWhiteSpace(rule.IconGlyph) ? "A" : rule.IconGlyph.Trim(),
                    IsCustom = rule.IsCustom
                });
            }
        }

        var normalizedBindings = new Dictionary<string, ItemLocalBindingOverlay>(StringComparer.Ordinal);
        if (source.ItemBindings is not null)
        {
            foreach (var (rawItemId, overlay) in source.ItemBindings)
            {
                if (string.IsNullOrWhiteSpace(rawItemId) || overlay is null)
                {
                    continue;
                }

                string itemId = rawItemId.Trim();
                var appIds = new List<string>();
                if (overlay.BoundAppIds is not null)
                {
                    var seenApps = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    foreach (string appId in overlay.BoundAppIds)
                    {
                        if (!string.IsNullOrWhiteSpace(appId))
                        {
                            string trimmedApp = appId.Trim();
                            if (seenApps.Add(trimmedApp))
                            {
                                appIds.Add(trimmedApp);
                            }
                        }
                    }
                }

                var uriRules = new List<UriRuleSnapshot>();
                if (overlay.UriRules is not null)
                {
                    foreach (UriRuleSnapshot uriRule in overlay.UriRules)
                    {
                        if (uriRule is null || string.IsNullOrWhiteSpace(uriRule.Pattern))
                        {
                            continue;
                        }

                        uriRules.Add(new UriRuleSnapshot
                        {
                            Pattern = uriRule.Pattern.Trim(),
                            MatchMode = Enum.IsDefined(uriRule.MatchMode) ? uriRule.MatchMode : MatchMode.Standard
                        });
                    }
                }

                if (appIds.Count > 0 || uriRules.Count > 0)
                {
                    normalizedBindings[itemId] = new ItemLocalBindingOverlay
                    {
                        BoundAppIds = appIds,
                        UriRules = uriRules
                    };
                }
            }
        }

        return new DesktopConfigData
        {
            SchemaVersion = source.SchemaVersion > 0 ? source.SchemaVersion : CurrentSchemaVersion,
            UpdatedAtUtc = source.UpdatedAtUtc,
            Settings = normalizedSettings,
            DesktopAppRules = normalizedRules,
            ItemBindings = normalizedBindings
        };
    }

    private static double NormalizeOpacity(double value)
    {
        return double.IsFinite(value) ? Math.Clamp(value, 0.0, 1.0) : 0.72;
    }

    private static double NormalizeLauncherOpacity(double value)
    {
        return double.IsFinite(value) ? Math.Clamp(value, 0.25, 0.94) : 0.62;
    }
}

public sealed class DesktopConfigData
{
    public int SchemaVersion { get; set; } = LocalConfigStore.CurrentSchemaVersion;

    public DateTimeOffset UpdatedAtUtc { get; set; } = DateTimeOffset.UtcNow;

    public AppSettingsSnapshot Settings { get; set; } = new();

    public List<DesktopAppRuleSnapshot> DesktopAppRules { get; set; } = [];

    public Dictionary<string, ItemLocalBindingOverlay> ItemBindings { get; set; } = new(StringComparer.Ordinal);

    public static DesktopConfigData CreateDefault()
    {
        return new DesktopConfigData
        {
            SchemaVersion = LocalConfigStore.CurrentSchemaVersion,
            UpdatedAtUtc = DateTimeOffset.UtcNow,
            Settings = new AppSettingsSnapshot(),
            DesktopAppRules = [],
            ItemBindings = new Dictionary<string, ItemLocalBindingOverlay>(StringComparer.Ordinal)
        };
    }

    public static ItemLocalBindingOverlay CaptureOverlayFrom(VaultItemModel item)
    {
        ArgumentNullException.ThrowIfNull(item);

        // Explicitly copies ONLY non-secret local bindings and URI rules.
        // Never reads Password, TotpSecret, CardNumber, CardCvv, or Notes.
        return new ItemLocalBindingOverlay
        {
            BoundAppIds = item.BoundAppIds
                .Where(id => !string.IsNullOrWhiteSpace(id))
                .Select(id => id.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList(),
            UriRules = item.UriRules
                .Where(r => !string.IsNullOrWhiteSpace(r.Pattern))
                .Select(r => new UriRuleSnapshot
                {
                    Pattern = r.Pattern.Trim(),
                    MatchMode = r.MatchMode
                })
                .ToList()
        };
    }

    public void ApplyOverlayTo(VaultItemModel item)
    {
        ArgumentNullException.ThrowIfNull(item);

        if (string.IsNullOrWhiteSpace(item.Id) ||
            !ItemBindings.TryGetValue(item.Id, out ItemLocalBindingOverlay? overlay))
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

        foreach (UriRuleSnapshot rule in overlay.UriRules)
        {
            bool exists = item.UriRules.Any(existing =>
                existing.MatchMode == rule.MatchMode &&
                string.Equals(existing.Pattern, rule.Pattern, StringComparison.OrdinalIgnoreCase));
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
}

public sealed class AppSettingsSnapshot
{
    public ThemePreference ThemePreference { get; set; } = ThemePreference.System;

    public VisualStyle VisualStyle { get; set; } = AppSettingsModel.DefaultVisualStyle;

    public bool UseCpuRendering { get; set; } = AppSettingsModel.DefaultUseCpuRendering;

    public int FrameRateLimit { get; set; } = AppSettingsModel.DefaultFrameRateLimit;

    public bool EnableVSync { get; set; }

    public double BackgroundAmbienceOpacity { get; set; } = 0.72;

    public double LauncherPanelOpacity { get; set; } = 0.62;

    public string LauncherSceneId { get; set; } = LauncherSceneCatalog.AutoSceneId;

    public bool EnableGorgeousDecorations { get; set; } = true;

    public bool EnableMicroAnimations { get; set; } = true;

    public string Language { get; set; } = "zh-CN";

    public bool ShowMascot { get; set; } = true;

    public bool LaunchAtStartup { get; set; } = true;

    public string LockShortcut { get; set; } = AppSettingsModel.DefaultLockShortcut;

    public int AutoLockMinutes { get; set; } = 15;

    public bool LockOnScreenLock { get; set; } = true;

    public bool EnableWindowsHello { get; set; } = true;

    public int ClipboardClearSeconds { get; set; } = 30;

    public bool ExcludeClipboardHistory { get; set; } = true;

    public bool AutoSync { get; set; } = true;

    public bool EnableDesktopAutofill { get; set; } = true;

    public static AppSettingsSnapshot FromModel(AppSettingsModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        return new AppSettingsSnapshot
        {
            ThemePreference = model.ThemePreference,
            VisualStyle = model.VisualStyle,
            UseCpuRendering = model.UseCpuRendering,
            FrameRateLimit = model.FrameRateLimit,
            EnableVSync = model.EnableVSync,
            BackgroundAmbienceOpacity = model.BackgroundAmbienceOpacity,
            LauncherPanelOpacity = model.LauncherPanelOpacity,
            LauncherSceneId = model.LauncherSceneId,
            EnableGorgeousDecorations = model.EnableGorgeousDecorations,
            EnableMicroAnimations = model.EnableMicroAnimations,
            Language = model.Language,
            ShowMascot = model.ShowMascot,
            LaunchAtStartup = model.LaunchAtStartup,
            LockShortcut = model.LockShortcut,
            AutoLockMinutes = model.AutoLockMinutes,
            LockOnScreenLock = model.LockOnScreenLock,
            EnableWindowsHello = model.EnableWindowsHello,
            ClipboardClearSeconds = model.ClipboardClearSeconds,
            ExcludeClipboardHistory = model.ExcludeClipboardHistory,
            AutoSync = model.AutoSync,
            EnableDesktopAutofill = model.EnableDesktopAutofill
        };
    }

    public void ApplyTo(AppSettingsModel target)
    {
        ArgumentNullException.ThrowIfNull(target);
        target.ThemePreference = ThemePreference;
        target.VisualStyle = VisualStyle;
        target.UseCpuRendering = UseCpuRendering;
        target.FrameRateLimit = FrameRateLimit;
        target.EnableVSync = EnableVSync;
        target.BackgroundAmbienceOpacity = BackgroundAmbienceOpacity;
        target.LauncherPanelOpacity = LauncherPanelOpacity;
        target.LauncherSceneId = LauncherSceneId;
        target.EnableGorgeousDecorations = EnableGorgeousDecorations;
        target.EnableMicroAnimations = EnableMicroAnimations;
        target.Language = Language;
        target.ShowMascot = ShowMascot;
        target.LaunchAtStartup = LaunchAtStartup;
        target.LockShortcut = LockShortcut;
        target.AutoLockMinutes = AutoLockMinutes;
        target.LockOnScreenLock = LockOnScreenLock;
        target.EnableWindowsHello = EnableWindowsHello;
        target.ClipboardClearSeconds = ClipboardClearSeconds;
        target.ExcludeClipboardHistory = ExcludeClipboardHistory;
        target.AutoSync = AutoSync;
        target.EnableDesktopAutofill = EnableDesktopAutofill;
    }
}

public sealed class AppMatchRuleSnapshot
{
    public AppRuleTarget Target { get; set; } = AppRuleTarget.ProcessName;

    public string Pattern { get; set; } = string.Empty;

    public MatchMode MatchMode { get; set; } = MatchMode.Exact;
}

public sealed class DesktopAppRuleSnapshot
{
    public string Id { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public string ProcessName { get; set; } = string.Empty;

    public MatchMode ProcessMatchMode { get; set; } = MatchMode.Exact;

    public string WindowTitlePattern { get; set; } = string.Empty;

    public MatchMode WindowTitleMatchMode { get; set; } = MatchMode.Contains;

    public List<AppMatchRuleSnapshot>? MatchRules { get; set; }

    public bool IsEnabled { get; set; } = true;

    public AutofillStrategy FillStrategy { get; set; } = AutofillStrategy.SmartAutofill;

    public string IconGlyph { get; set; } = "A";

    public bool IsCustom { get; set; }

    public static DesktopAppRuleSnapshot FromModel(DesktopAppRuleModel model, bool isCustom = false)
    {
        ArgumentNullException.ThrowIfNull(model);
        var rules = model.GetEffectiveMatchRules()
            .Where(r => r is not null && r.MatchMode != MatchMode.Never && !string.IsNullOrWhiteSpace(r.Pattern))
            .Select(r => new AppMatchRuleSnapshot
            {
                Target = r.Target,
                Pattern = r.Pattern.Trim(),
                MatchMode = DesktopAppRuleModel.NormalizeAppRuleMode(r.MatchMode)
            })
            .ToList();

        var primaryProc = rules.FirstOrDefault(r => r.Target == AppRuleTarget.ProcessName);
        var primaryTitle = rules.FirstOrDefault(r => r.Target == AppRuleTarget.WindowTitle);

        return new DesktopAppRuleSnapshot
        {
            Id = model.Id,
            Name = model.Name,
            ProcessName = primaryProc?.Pattern ?? string.Empty,
            ProcessMatchMode = primaryProc?.MatchMode ?? MatchMode.Exact,
            WindowTitlePattern = primaryTitle?.Pattern ?? string.Empty,
            WindowTitleMatchMode = primaryTitle?.MatchMode ?? MatchMode.Contains,
            MatchRules = rules,
            IsEnabled = model.IsEnabled,
            FillStrategy = model.FillStrategy,
            IconGlyph = model.IconGlyph,
            IsCustom = isCustom
        };
    }

    public DesktopAppRuleModel ToModel()
    {
        var model = new DesktopAppRuleModel
        {
            Id = Id,
            Name = Name,
            ProcessName = ProcessName,
            ProcessMatchMode = ProcessMatchMode,
            WindowTitlePattern = WindowTitlePattern,
            WindowTitleMatchMode = WindowTitleMatchMode,
            IsEnabled = IsEnabled,
            FillStrategy = FillStrategy,
            IconGlyph = IconGlyph
        };

        if (MatchRules is not null)
        {
            foreach (var r in MatchRules)
            {
                if (r is not null && !string.IsNullOrWhiteSpace(r.Pattern))
                {
                    model.MatchRules.Add(new AppMatchRuleItem(r.Target, r.Pattern.Trim(), DesktopAppRuleModel.NormalizeAppRuleMode(r.MatchMode)));
                }
            }

            model.MarkMatchRulesInitialized();
            model.SyncLegacyRuleFields();
        }
        else
        {
            model.EnsureMatchRulesInitialized();
        }

        return model;
    }
}

public sealed class ItemLocalBindingOverlay
{
    public List<string> BoundAppIds { get; set; } = [];

    public List<UriRuleSnapshot> UriRules { get; set; } = [];
}

public sealed class UriRuleSnapshot
{
    public string Pattern { get; set; } = string.Empty;

    public MatchMode MatchMode { get; set; } = MatchMode.Standard;
}
