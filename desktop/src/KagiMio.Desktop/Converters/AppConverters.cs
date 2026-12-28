using System.Globalization;
using Avalonia;
using Avalonia.Data.Converters;
using Avalonia.Media;
using KagiMio.Desktop.Models;
using KagiMio.Desktop.Services;

namespace KagiMio.Desktop.Converters;

public sealed class EnumEqualsConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is null || parameter is null)
        {
            return false;
        }

        if (value.Equals(parameter))
        {
            return true;
        }

        return string.Equals(value.ToString(), parameter.ToString(), StringComparison.OrdinalIgnoreCase);
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is true && parameter is not null)
        {
            if (parameter.GetType() == targetType)
            {
                return parameter;
            }

            if (targetType.IsEnum && Enum.TryParse(targetType, parameter.ToString(), ignoreCase: true, out var parsed))
            {
                return parsed;
            }
        }

        return AvaloniaProperty.UnsetValue;
    }
}

public sealed class EnumNotEqualsConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is null || parameter is null)
        {
            return true;
        }

        if (value.Equals(parameter))
        {
            return false;
        }

        return !string.Equals(value.ToString(), parameter.ToString(), StringComparison.OrdinalIgnoreCase);
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => AvaloniaProperty.UnsetValue;
}

public sealed class BoolNotConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        return value is bool b ? !b : true;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        return value is bool b ? !b : false;
    }
}

public sealed class IntGreaterOrEqualConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is int n && parameter is not null && int.TryParse(parameter.ToString(), out int threshold))
        {
            return n >= threshold;
        }

        return false;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => AvaloniaProperty.UnsetValue;
}

public sealed class NullableBoolEqualsConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        string target = parameter?.ToString() ?? string.Empty;
        if (string.Equals(target, "null", StringComparison.OrdinalIgnoreCase))
        {
            return value is null;
        }

        if (bool.TryParse(target, out bool expected))
        {
            return value is bool actual && actual == expected;
        }

        return false;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => AvaloniaProperty.UnsetValue;
}

public sealed class TotpFormatConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is string code && code.Length == 6 && !code.Contains(' ', StringComparison.Ordinal))
        {
            return $"{code[..3]} {code[3..]}";
        }

        return value?.ToString() ?? "--- ---";
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => AvaloniaProperty.UnsetValue;
}

public sealed class TotpSweepAngleConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is int remaining)
        {
            double clamped = Math.Clamp(remaining, 0, TotpService.PeriodSeconds);
            return (clamped / TotpService.PeriodSeconds) * 360.0;
        }

        return 360.0;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => AvaloniaProperty.UnsetValue;
}

public sealed class StrengthSegmentBrushConverter : IMultiValueConverter
{
    public object? Convert(IList<object?> values, Type targetType, object? parameter, CultureInfo culture)
    {
        int level = values.Count > 0 && values[0] is int lv ? lv : 0;
        int segmentIndex = parameter is not null && int.TryParse(parameter.ToString(), out int idx) ? idx : 1;

        var app = Application.Current;
        var theme = app?.ActualThemeVariant;

        if (level < segmentIndex)
        {
            if (app is not null && app.TryGetResource("DividerBrush", theme, out var inactiveObj) && inactiveObj is IBrush inactive)
            {
                return inactive;
            }

            return Brushes.Gray;
        }

        string key = level switch
        {
            >= 4 => "OkDotBrush",
            3 => "StrengthGoodBrush",
            2 => "WarnBrush",
            _ => "DangerBrush"
        };

        if (app is not null && app.TryGetResource(key, theme, out var activeObj) && activeObj is IBrush active)
        {
            return active;
        }

        return Brushes.DodgerBlue;
    }
}

public sealed class StrengthLabelBrushConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        int level = value is int lv ? lv : 0;
        string key = level switch
        {
            >= 4 => "OkBrush",
            3 => "StrengthGoodBrush",
            2 => "WarnBrush",
            _ => "DangerBrush"
        };

        var app = Application.Current;
        if (app is not null && app.TryGetResource(key, app.ActualThemeVariant, out var obj) && obj is IBrush brush)
        {
            return brush;
        }

        return Brushes.DodgerBlue;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => AvaloniaProperty.UnsetValue;
}

public sealed class DateShortConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        return value is DateTimeOffset dto
            ? dto.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)
            : string.Empty;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => AvaloniaProperty.UnsetValue;
}

public sealed class TimeShortConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        return value is DateTimeOffset dto
            ? dto.ToLocalTime().ToString("HH:mm:ss", CultureInfo.InvariantCulture)
            : string.Empty;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => AvaloniaProperty.UnsetValue;
}

public sealed class EqualsMultiConverter : IMultiValueConverter
{
    public object Convert(IList<object?> values, Type targetType, object? parameter, CultureInfo culture)
    {
        if (values.Count < 2)
        {
            return false;
        }

        return Equals(values[0], values[1]);
    }
}

public sealed class MatchModeLabelMultiConverter : IMultiValueConverter
{
    public object Convert(IList<object?> values, Type targetType, object? parameter, CultureInfo culture)
    {
        if (values.Count < 1 || values[0] is not MatchMode mode)
        {
            return string.Empty;
        }

        string lang = values.Count > 1 && values[1] is string l ? l : LocalizationService.ZhCn;
        var dict = LocalizationService.GetDictionaryStatic(lang);
        string key = mode switch
        {
            MatchMode.Standard => "vault.matchDefault",
            MatchMode.StartsWith => "vault.matchStartsWith",
            MatchMode.Exact => "vault.matchExact",
            MatchMode.Contains => "vault.matchContains",
            MatchMode.Regex => "vault.matchRegex",
            MatchMode.Never => "vault.matchNever",
            _ => "vault.matchDefault"
        };

        return dict.TryGetValue(key, out var text) ? text : mode.ToString();
    }
}

public sealed class AutofillStrategyLabelMultiConverter : IMultiValueConverter
{
    public object Convert(IList<object?> values, Type targetType, object? parameter, CultureInfo culture)
    {
        if (values.Count < 1 || values[0] is not AutofillStrategy strategy)
        {
            return string.Empty;
        }

        string lang = values.Count > 1 && values[1] is string l ? l : LocalizationService.ZhCn;
        var dict = LocalizationService.GetDictionaryStatic(lang);
        string key = strategy switch
        {
            AutofillStrategy.SmartAutofill => "af.stratSmart",
            AutofillStrategy.ProtectedCopy => "af.stratCopy",
            AutofillStrategy.ManualOnly => "af.stratManual",
            _ => "af.stratSmart"
        };

        return dict.TryGetValue(key, out var text) ? text : strategy.ToString();
    }
}

public sealed class VaultCategoryLabelMultiConverter : IMultiValueConverter
{
    public object Convert(IList<object?> values, Type targetType, object? parameter, CultureInfo culture)
    {
        if (values.Count < 1 || values[0] is not VaultItemCategory category)
        {
            return string.Empty;
        }

        string lang = values.Count > 1 && values[1] is string l ? l : LocalizationService.ZhCn;
        var dict = LocalizationService.GetDictionaryStatic(lang);
        string key = category switch
        {
            VaultItemCategory.Card => "vault.catCard",
            VaultItemCategory.Note => "vault.catNote",
            _ => "vault.catLogin"
        };

        return dict.TryGetValue(key, out var text) ? text : category.ToString();
    }
}

public sealed class LocalizedItemNameMultiConverter : IMultiValueConverter
{
    public object Convert(IList<object?> values, Type targetType, object? parameter, CultureInfo culture)
    {
        if (values.Count < 1 || values[0] is not VaultItemModel item)
        {
            return string.Empty;
        }

        string lang = values.Count > 1 && values[1] is string l ? l : LocalizationService.ZhCn;
        return item.GetDisplayName(lang);
    }
}

public sealed class LocalizedItemNotesMultiConverter : IMultiValueConverter
{
    public object Convert(IList<object?> values, Type targetType, object? parameter, CultureInfo culture)
    {
        if (values.Count < 1 || values[0] is not VaultItemModel item)
        {
            return string.Empty;
        }

        string lang = values.Count > 1 && values[1] is string l ? l : LocalizationService.ZhCn;
        return item.GetDisplayNotes(lang);
    }
}

public sealed class ServerTypeIndexConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        return value is ServerType st ? (int)st : 0;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        return value is int i && Enum.IsDefined(typeof(ServerType), i)
            ? (ServerType)i
            : ServerType.BitwardenOfficialUs;
    }
}

public sealed class KdfAlgorithmIndexConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        return value is KdfAlgorithmOption opt ? (int)opt : 0;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        return value is int i && Enum.IsDefined(typeof(KdfAlgorithmOption), i)
            ? (KdfAlgorithmOption)i
            : KdfAlgorithmOption.Auto;
    }
}

public sealed class VaultItemCategoryIndexConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        return value is VaultItemCategory cat ? (int)cat : 0;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        return value is int i && Enum.IsDefined(typeof(VaultItemCategory), i)
            ? (VaultItemCategory)i
            : VaultItemCategory.Login;
    }
}

public sealed class AutofillStrategyIndexConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        return value is AutofillStrategy s ? (int)s : 0;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        return value is int i && Enum.IsDefined(typeof(AutofillStrategy), i)
            ? (AutofillStrategy)i
            : AutofillStrategy.SmartAutofill;
    }
}

public sealed class UriMatchModeIndexConverter : IValueConverter
{
    private static readonly MatchMode[] Modes =
    [
        MatchMode.Standard,
        MatchMode.StartsWith,
        MatchMode.Exact,
        MatchMode.Regex,
        MatchMode.Never
    ];

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is MatchMode m)
        {
            int idx = Array.IndexOf(Modes, m);
            return idx >= 0 ? idx : 0;
        }

        return 0;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        return value is int i && i >= 0 && i < Modes.Length ? Modes[i] : MatchMode.Standard;
    }
}

public sealed class ProcessMatchModeIndexConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        return value is MatchMode m && m == MatchMode.Regex ? 1 : 0;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        return value is int i && i == 1 ? MatchMode.Regex : MatchMode.Exact;
    }
}

public sealed class WindowTitleMatchModeIndexConverter : IValueConverter
{
    private static readonly MatchMode[] Modes =
    [
        MatchMode.Contains,
        MatchMode.Exact,
        MatchMode.Regex
    ];

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is MatchMode m)
        {
            int idx = Array.IndexOf(Modes, m);
            return idx >= 0 ? idx : 0;
        }

        return 0;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        return value is int i && i >= 0 && i < Modes.Length ? Modes[i] : MatchMode.Contains;
    }
}

public sealed class AppRuleTargetIndexConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        return value is AppRuleTarget target && target == AppRuleTarget.WindowTitle ? 1 : 0;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        return value is int i && i == 1 ? AppRuleTarget.WindowTitle : AppRuleTarget.ProcessName;
    }
}

public sealed class AppRuleMatchModeIndexConverter : IValueConverter
{
    private static readonly MatchMode[] Modes =
    [
        MatchMode.Exact,
        MatchMode.Contains,
        MatchMode.Regex
    ];

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is MatchMode m)
        {
            int idx = Array.IndexOf(Modes, m);
            return idx >= 0 ? idx : 0;
        }

        return 0;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        return value is int i && i >= 0 && i < Modes.Length ? Modes[i] : MatchMode.Exact;
    }
}

public sealed class SeparatorIndexConverter : IValueConverter
{
    private static readonly string[] Separators = ["-", ".", "_", " "];

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is string s)
        {
            int idx = Array.IndexOf(Separators, s);
            return idx >= 0 ? idx : 0;
        }

        return 0;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        return value is int i && i >= 0 && i < Separators.Length ? Separators[i] : "-";
    }
}

public sealed class LanguageIndexConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        return value is string s && s.StartsWith("en", StringComparison.OrdinalIgnoreCase) ? 1 : 0;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        return value is int i && i == 1 ? LocalizationService.EnUs : LocalizationService.ZhCn;
    }
}

public sealed class AutoLockMinutesIndexConverter : IValueConverter
{
    private static readonly int[] Values = [5, 15, 30, 60, 0];

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is int mins)
        {
            int idx = Array.IndexOf(Values, mins);
            return idx >= 0 ? idx : 1;
        }

        return 1;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        return value is int i && i >= 0 && i < Values.Length ? Values[i] : 15;
    }
}

public sealed class ClipboardClearIndexConverter : IValueConverter
{
    private static readonly int[] Values = [15, 30, 60, 120, 0];

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is int secs)
        {
            int idx = Array.IndexOf(Values, secs);
            return idx >= 0 ? idx : 1;
        }

        return 1;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        return value is int i && i >= 0 && i < Values.Length ? Values[i] : 30;
    }
}

public sealed class PasswordRevealTextMultiConverter : IMultiValueConverter
{
    public object Convert(IList<object?> values, Type targetType, object? parameter, CultureInfo culture)
    {
        bool revealed = values.Count > 0 && values[0] is true;
        string? password = values.Count > 1 ? values[1]?.ToString() : null;
        return revealed && !string.IsNullOrEmpty(password) ? password : "••••••••••••••••";
    }
}
