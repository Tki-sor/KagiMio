using System.Globalization;
using System.Xml.Linq;
using KagiMio.Desktop.Converters;
using KagiMio.Desktop.Models;
using Xunit;

namespace KagiMio.Desktop.Tests;

public sealed class DesktopUiContractTests
{
    private static readonly string DesktopSrcRoot = Path.GetFullPath(
        Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "KagiMio.Desktop"));

    private static readonly string[] ForbiddenEngineerJargon =
    [
        "NotLoginForm",
        "零误触",
        "5维硬证据",
        "UIA标准密码框",
        "Win32 Edit",
        "ES_PASSWORD",
        "Argon2id",
        "AES-256-GCM",
        "Zeroize",
        "Web Crypto",
        "CSPRNG",
        "刷新即销毁",
        "qq-nt-p0.9-r2",
        "安全红线",
        "强制启用"
    ];

    [Fact]
    public void ThemeResources_LightAndDarkDictionaries_AreSymmetric()
    {
        string themePath = Path.Combine(DesktopSrcRoot, "Styles", "ThemeResources.axaml");
        Assert.True(File.Exists(themePath), $"Missing {themePath}");

        var doc = XDocument.Load(themePath);
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";

        var dictionaries = doc.Descendants()
            .Where(e => e.Name.LocalName == "ResourceDictionary" && e.Attribute(x + "Key") is not null)
            .ToDictionary(e => e.Attribute(x + "Key")!.Value, e => e, StringComparer.Ordinal);

        Assert.Contains("Light", dictionaries.Keys);
        Assert.Contains("Dark", dictionaries.Keys);

        var lightKeys = dictionaries["Light"].Elements()
            .Select(e => e.Attribute(x + "Key")?.Value)
            .Where(k => !string.IsNullOrEmpty(k))
            .OrderBy(k => k, StringComparer.Ordinal)
            .ToArray();

        var darkKeys = dictionaries["Dark"].Elements()
            .Select(e => e.Attribute(x + "Key")?.Value)
            .Where(k => !string.IsNullOrEmpty(k))
            .OrderBy(k => k, StringComparer.Ordinal)
            .ToArray();

        Assert.Equal(lightKeys, darkKeys);
        Assert.Contains("WindowBgBrush", lightKeys);
        Assert.Contains("CardBgBrush", lightKeys);
        Assert.Contains("SidebarBgBrush", lightKeys);
        Assert.Contains("AccentBrush", lightKeys);
        Assert.Contains("TokenDigitBrush", lightKeys);
        Assert.Contains("TokenSymbolBrush", lightKeys);
        Assert.Contains("StrengthGoodBrush", lightKeys);
        Assert.Contains("TotpUrgentBrush", lightKeys);
        Assert.Contains("PopupBgBrush", lightKeys);
        Assert.Contains("ComboBoxDropDownBackground", lightKeys);
        Assert.Contains("ComboBoxDropDownBorderBrush", lightKeys);
        Assert.Contains("ComboBoxItemBackgroundPointerOver", lightKeys);
        Assert.Contains("ComboBoxItemBackgroundSelected", lightKeys);
        Assert.Contains("ComboBoxItemBackgroundSelectedPointerOver", lightKeys);
        Assert.Contains("ComboBoxItemBackgroundSelectedPressed", lightKeys);
        Assert.Contains("ComboBoxItemForegroundSelected", lightKeys);
        Assert.Contains("ComboBoxItemForegroundSelectedPointerOver", lightKeys);
        Assert.Contains("OverlayCornerRadius", lightKeys);
        Assert.Contains("IsLightTheme", lightKeys);
        Assert.Contains("IsDarkTheme", lightKeys);
    }

    [Fact]
    public void IconsDictionary_DefinesAllRequiredSemanticVectorIcons()
    {
        string iconsPath = Path.Combine(DesktopSrcRoot, "Styles", "Icons.axaml");
        Assert.True(File.Exists(iconsPath), $"Missing {iconsPath}");

        var doc = XDocument.Load(iconsPath);
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";

        var icons = doc.Descendants()
            .Where(e => e.Name.LocalName == "StreamGeometry")
            .ToDictionary(e => e.Attribute(x + "Key")!.Value, e => e.Value.Trim(), StringComparer.Ordinal);

        string[] requiredKeys =
        [
            "IconKeyLogo",
            "IconVault",
            "IconDice",
            "IconAutofill",
            "IconSettings",
            "IconSliders",
            "IconInfo",
            "IconLock",
            "IconSync",
            "IconShieldCheck",
            "IconEye",
            "IconEyeOff",
            "IconCopy",
            "IconStar",
            "IconStarFilled",
            "IconTrash",
            "IconHello",
            "IconUser",
            "IconFolder",
            "IconSharedFolder",
            "IconOrg",
            "IconTransfer",
            "IconUsers"
        ];

        foreach (string key in requiredKeys)
        {
            Assert.True(icons.TryGetValue(key, out string? data), $"Missing icon '{key}'");
            Assert.False(string.IsNullOrWhiteSpace(data), $"Empty geometry for icon '{key}'");
            Assert.Contains("M ", data, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void AllAxamlFiles_AreValidXml_AndContainZeroForbiddenEngineerJargon()
    {
        var axamlFiles = Directory.GetFiles(DesktopSrcRoot, "*.axaml", SearchOption.AllDirectories);
        Assert.True(axamlFiles.Length >= 10, "Expected all styles, windows, and views to exist");

        foreach (string file in axamlFiles)
        {
            string content = File.ReadAllText(file);
            var parsed = XDocument.Parse(content);
            Assert.NotNull(parsed.Root);

            foreach (string banned in ForbiddenEngineerJargon)
            {
                Assert.DoesNotContain(banned, content, StringComparison.OrdinalIgnoreCase);
            }
        }
    }

    [Fact]
    public void WindowAndViewContracts_MatchDesktopFinishedSpecification()
    {
        string authAxaml = File.ReadAllText(Path.Combine(DesktopSrcRoot, "Views", "AuthWindow.axaml"));
        var authDoc = XDocument.Parse(authAxaml);
        Assert.Equal("420", authDoc.Root?.Attribute("Width")?.Value);
        Assert.Equal("Height", authDoc.Root?.Attribute("SizeToContent")?.Value);
        Assert.Null(authDoc.Root?.Attribute("Height"));
        Assert.Equal("False", authDoc.Root?.Attribute("CanResize")?.Value);
        Assert.Contains("mio_watermark_light.png", authAxaml, StringComparison.Ordinal);
        Assert.Contains("mio_watermark_dark.png", authAxaml, StringComparison.Ordinal);
        Assert.Contains("IconUser", authAxaml, StringComparison.Ordinal);
        Assert.DoesNotContain("IconWinMax", authAxaml, StringComparison.Ordinal);
        Assert.DoesNotContain("IconSync", authAxaml, StringComparison.Ordinal);
        Assert.DoesNotContain("IsKdfSettingsExpanded", authAxaml, StringComparison.Ordinal);
        Assert.DoesNotContain("kdfSectionTitle", authAxaml, StringComparison.Ordinal);
        Assert.DoesNotContain("tryDemoVault", authAxaml, StringComparison.Ordinal);
        Assert.DoesNotContain("EnterDemoVault", authAxaml, StringComparison.Ordinal);
        Assert.Contains("RevealPassword=\"{Binding IsPasswordVisible, Mode=TwoWay}\"", authAxaml, StringComparison.Ordinal);
        Assert.Equal(2, authDoc.Descendants()
            .Count(e => e.Name.LocalName == "TextBox" && e.Attribute("RevealPassword")?.Value == "{Binding IsPasswordVisible, Mode=TwoWay}"));
        Assert.Equal(2, authDoc.Descendants()
            .Count(e => e.Name.LocalName == "Button"
                        && e.Attribute("Command")?.Value == "{Binding TogglePasswordVisibilityCommand}"
                        && e.Attribute("Focusable")?.Value == "False"));

        string mainAxaml = File.ReadAllText(Path.Combine(DesktopSrcRoot, "Views", "MainWindow.axaml"));
        Assert.Contains("Width=\"1160\"", mainAxaml, StringComparison.Ordinal);
        Assert.Contains("Height=\"740\"", mainAxaml, StringComparison.Ordinal);
        Assert.Contains("IconDice", mainAxaml, StringComparison.Ordinal);
        Assert.Contains("IconUser", mainAxaml, StringComparison.Ordinal);
        Assert.Contains("SyncCommand", mainAxaml, StringComparison.Ordinal);
        Assert.Contains("LockVaultCommand", mainAxaml, StringComparison.Ordinal);

        string popupAxaml = File.ReadAllText(Path.Combine(DesktopSrcRoot, "Views", "AutofillPopupWindow.axaml"));
        Assert.Contains("Width=\"340\"", popupAxaml, StringComparison.Ordinal);
        Assert.Contains("SystemDecorations=\"None\"", popupAxaml, StringComparison.Ordinal);
        Assert.Contains("Topmost=\"True\"", popupAxaml, StringComparison.Ordinal);
        Assert.Contains("ShowInTaskbar=\"False\"", popupAxaml, StringComparison.Ordinal);
        Assert.Contains("IconShieldCheck", popupAxaml, StringComparison.Ordinal);
        Assert.Contains("ShowSuggestionsState", popupAxaml, StringComparison.Ordinal);
        Assert.Contains("ShowNoAccountsEmptyState", popupAxaml, StringComparison.Ordinal);

        var popupDoc = XDocument.Parse(popupAxaml);
        XElement? footerText = popupDoc.Descendants()
            .FirstOrDefault(e => e.Name.LocalName == "TextBlock" && e.Attribute("Text")?.Value == "{Binding FooterHintText}");
        Assert.NotNull(footerText);
        Assert.Equal("Border", footerText!.Parent?.Name.LocalName);
        Assert.Equal("{Binding HasCandidates}", footerText.Parent?.Attribute("IsVisible")?.Value);

        string settingsAxaml = File.ReadAllText(Path.Combine(DesktopSrcRoot, "Views", "SettingsView.axaml"));
        Assert.Contains("IconSliders", settingsAxaml, StringComparison.Ordinal);
        Assert.Contains("IconInfo", settingsAxaml, StringComparison.Ordinal);
        Assert.Contains("IconKeyLogo", settingsAxaml, StringComparison.Ordinal);
        Assert.Contains("set.groupAppearance", settingsAxaml, StringComparison.Ordinal);
        Assert.Contains("set.groupSystem", settingsAxaml, StringComparison.Ordinal);

        string vaultAxaml = File.ReadAllText(Path.Combine(DesktopSrcRoot, "Views", "VaultView.axaml"));
        Assert.Contains("ItemEditorOverlay", vaultAxaml, StringComparison.Ordinal);
        Assert.Contains("MoreActionsOverlay", vaultAxaml, StringComparison.Ordinal);
        Assert.Contains("FolderDialogOverlay", vaultAxaml, StringComparison.Ordinal);
        Assert.Contains("TransferWizardOverlay", vaultAxaml, StringComparison.Ordinal);
        Assert.Contains("CollectionAdminOverlay", vaultAxaml, StringComparison.Ordinal);
        Assert.Contains("TreeContextMenuOverlay", vaultAxaml, StringComparison.Ordinal);
        Assert.Contains("mio-modal-card", vaultAxaml, StringComparison.Ordinal);
        Assert.Contains("menu-popup-card", vaultAxaml, StringComparison.Ordinal);
        Assert.Contains("mio_empty.png", vaultAxaml, StringComparison.Ordinal);
        Assert.Contains("RevealPassword=\"{Binding IsDraftPasswordVisible, Mode=TwoWay}\"", vaultAxaml, StringComparison.Ordinal);
        var vaultDoc = XDocument.Parse(vaultAxaml);
        Assert.Single(vaultDoc.Descendants(),
            e => e.Name.LocalName == "Button"
                 && e.Attribute("Command")?.Value == "{Binding ToggleDraftPasswordVisibilityCommand}"
                 && e.Attribute("Focusable")?.Value == "False");
        Assert.Contains("AccountMenuOverlay", mainAxaml, StringComparison.Ordinal);

        Assert.True(File.Exists(Path.Combine(DesktopSrcRoot, "Assets", "kagimio.ico")));
        Assert.True(File.Exists(Path.Combine(DesktopSrcRoot, "Assets", "kagimio.png")));
        Assert.True(File.Exists(Path.Combine(DesktopSrcRoot, "Assets", "mio_empty.png")));
        Assert.True(File.Exists(Path.Combine(DesktopSrcRoot, "Assets", "mio_watermark_light.png")));
        Assert.True(File.Exists(Path.Combine(DesktopSrcRoot, "Assets", "mio_watermark_dark.png")));
        Assert.True(File.Exists(Path.Combine(DesktopSrcRoot, "Assets", "mio_kv_auth_dark.png")));
        Assert.True(File.Exists(Path.Combine(DesktopSrcRoot, "Assets", "mio_kv_auth_light.png")));
        Assert.True(File.Exists(Path.Combine(DesktopSrcRoot, "Assets", "mio_kv_main_dark.png")));
        Assert.True(File.Exists(Path.Combine(DesktopSrcRoot, "Assets", "mio_kv_main_light.png")));
        Assert.True(File.Exists(Path.Combine(DesktopSrcRoot, "Assets", "mio_popup_accent.png")));
    }

    [Fact]
    public void LauncherTheme_LightAndDarkDictionaries_AreSymmetric_AndZeroBlurEffects()
    {
        string themePath = Path.Combine(DesktopSrcRoot, "Styles", "KagiMioLauncherTheme.axaml");
        Assert.True(File.Exists(themePath), $"Missing {themePath}");

        string content = File.ReadAllText(themePath);
        Assert.DoesNotContain("BlurEffect", content, StringComparison.OrdinalIgnoreCase);

        var doc = XDocument.Load(themePath);
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";

        var dictionaries = doc.Descendants()
            .Where(e => e.Name.LocalName == "ResourceDictionary" && e.Attribute(x + "Key") is not null)
            .ToDictionary(e => e.Attribute(x + "Key")!.Value, e => e, StringComparer.Ordinal);

        Assert.Contains("Light", dictionaries.Keys);
        Assert.Contains("Dark", dictionaries.Keys);

        var lightKeys = dictionaries["Light"].Elements()
            .Select(e => e.Attribute(x + "Key")?.Value)
            .Where(k => !string.IsNullOrEmpty(k))
            .OrderBy(k => k, StringComparer.Ordinal)
            .ToArray();

        var darkKeys = dictionaries["Dark"].Elements()
            .Select(e => e.Attribute(x + "Key")?.Value)
            .Where(k => !string.IsNullOrEmpty(k))
            .OrderBy(k => k, StringComparer.Ordinal)
            .ToArray();

        Assert.Equal(lightKeys, darkKeys);
        Assert.Contains("LauncherWindowBgBrush", lightKeys);
        Assert.Contains("LauncherHudTintBrush", lightKeys);
        Assert.Contains("LauncherGlassBorderBrush", lightKeys);
        Assert.Contains("LauncherHoloBorderBrush", lightKeys);
        Assert.Contains("LauncherPrimaryBtnBrush", lightKeys);
        Assert.Contains("LauncherRailPillBrush", lightKeys);
        Assert.Contains("LauncherScrimLeftBrush", lightKeys);
        Assert.Contains("LauncherScrimRightBrush", lightKeys);

        // Verify zero BlurEffect across all desktop axaml files.
        foreach (string file in Directory.GetFiles(DesktopSrcRoot, "*.axaml", SearchOption.AllDirectories))
        {
            string axaml = File.ReadAllText(file);
            Assert.DoesNotContain("BlurEffect", axaml, StringComparison.OrdinalIgnoreCase);
        }

        // Verify LauncherAstral, StarlightMio, and Fluent options all appear in SettingsView.
        string settingsAxaml = File.ReadAllText(Path.Combine(DesktopSrcRoot, "Views", "SettingsView.axaml"));
        Assert.Contains("VisualStyle.Fluent", settingsAxaml, StringComparison.Ordinal);
        Assert.Contains("VisualStyle.StarlightMio", settingsAxaml, StringComparison.Ordinal);
        Assert.Contains("VisualStyle.LauncherAstral", settingsAxaml, StringComparison.Ordinal);
        Assert.Contains("LauncherPanelOpacity", settingsAxaml, StringComparison.Ordinal);
        Assert.Contains("IsChecked=\"{Binding UseGpuRendering, Mode=TwoWay}\"", settingsAxaml, StringComparison.Ordinal);
        Assert.DoesNotContain("IsChecked=\"{Binding UseCpuRendering", settingsAxaml, StringComparison.Ordinal);
        Assert.Contains("LauncherSceneOptions", settingsAxaml, StringComparison.Ordinal);
        Assert.Contains("SelectLauncherSceneCommand", settingsAxaml, StringComparison.Ordinal);

        string mainAxaml = File.ReadAllText(Path.Combine(DesktopSrcRoot, "Views", "MainWindow.axaml"));
        Assert.Contains("ActiveLauncherSceneId", mainAxaml, StringComparison.Ordinal);
        Assert.Contains("ScenePickerOverlay", mainAxaml, StringComparison.Ordinal);
        Assert.Contains("IconScenes", mainAxaml, StringComparison.Ordinal);
        Assert.DoesNotContain("launcher-ken-burns", content, StringComparison.Ordinal);
        Assert.Contains("Border.menu-popup-card", content, StringComparison.Ordinal);
        string gorgeousAxaml = File.ReadAllText(Path.Combine(DesktopSrcRoot, "Styles", "KagiMioGorgeousTheme.axaml"));
        Assert.Contains("Border.menu-popup-card", gorgeousAxaml, StringComparison.Ordinal);
        Assert.Contains("AccountDisplayName", mainAxaml, StringComparison.Ordinal);
        Assert.Contains("Border.mio-editor-drawer", content, StringComparison.Ordinal);
        Assert.Contains("Border.mio-modal-card", content, StringComparison.Ordinal);
        Assert.Contains("mio-scroll-thumb", content, StringComparison.Ordinal);
        Assert.Contains("Border.mio-editor-drawer", gorgeousAxaml, StringComparison.Ordinal);
        Assert.Contains("Border.mio-modal-card", gorgeousAxaml, StringComparison.Ordinal);
    }

    [Fact]
    public void Converters_RoundTripEnumsAndFormatValuesAccurately()
    {
        var culture = CultureInfo.InvariantCulture;

        var totpFormat = new TotpFormatConverter();
        Assert.Equal("123 456", totpFormat.Convert("123456", typeof(string), null, culture));

        var sweep = new TotpSweepAngleConverter();
        Assert.Equal(360.0, (double)sweep.Convert(30, typeof(double), null, culture), 2);
        Assert.Equal(180.0, (double)sweep.Convert(15, typeof(double), null, culture), 2);
        Assert.Equal(60.0, (double)sweep.Convert(5, typeof(double), null, culture), 2);

        var uriMode = new UriMatchModeIndexConverter();
        foreach (var mode in new[] { MatchMode.Standard, MatchMode.StartsWith, MatchMode.Exact, MatchMode.Regex, MatchMode.Never })
        {
            int idx = Assert.IsType<int>(uriMode.Convert(mode, typeof(int), null, culture));
            Assert.Equal(mode, uriMode.ConvertBack(idx, typeof(MatchMode), null, culture));
        }

        var procMode = new ProcessMatchModeIndexConverter();
        Assert.Equal(0, procMode.Convert(MatchMode.Exact, typeof(int), null, culture));
        Assert.Equal(1, procMode.Convert(MatchMode.Regex, typeof(int), null, culture));
        Assert.Equal(MatchMode.Regex, procMode.ConvertBack(1, typeof(MatchMode), null, culture));

        var titleMode = new WindowTitleMatchModeIndexConverter();
        foreach (var mode in new[] { MatchMode.Contains, MatchMode.Exact, MatchMode.Regex })
        {
            int idx = Assert.IsType<int>(titleMode.Convert(mode, typeof(int), null, culture));
            Assert.Equal(mode, titleMode.ConvertBack(idx, typeof(MatchMode), null, culture));
        }

        var ruleTarget = new AppRuleTargetIndexConverter();
        Assert.Equal(0, ruleTarget.Convert(AppRuleTarget.ProcessName, typeof(int), null, culture));
        Assert.Equal(1, ruleTarget.Convert(AppRuleTarget.WindowTitle, typeof(int), null, culture));
        Assert.Equal(AppRuleTarget.ProcessName, ruleTarget.ConvertBack(0, typeof(AppRuleTarget), null, culture));
        Assert.Equal(AppRuleTarget.WindowTitle, ruleTarget.ConvertBack(1, typeof(AppRuleTarget), null, culture));

        var ruleMode = new AppRuleMatchModeIndexConverter();
        foreach (var mode in new[] { MatchMode.Exact, MatchMode.Contains, MatchMode.Regex })
        {
            int idx = Assert.IsType<int>(ruleMode.Convert(mode, typeof(int), null, culture));
            Assert.Equal(mode, ruleMode.ConvertBack(idx, typeof(MatchMode), null, culture));
        }

        var autoLock = new AutoLockMinutesIndexConverter();
        foreach (int mins in new[] { 5, 15, 30, 60, 0 })
        {
            int idx = Assert.IsType<int>(autoLock.Convert(mins, typeof(int), null, culture));
            Assert.Equal(mins, autoLock.ConvertBack(idx, typeof(int), null, culture));
        }

        var clipClear = new ClipboardClearIndexConverter();
        foreach (int secs in new[] { 15, 30, 60, 120, 0 })
        {
            int idx = Assert.IsType<int>(clipClear.Convert(secs, typeof(int), null, culture));
            Assert.Equal(secs, clipClear.ConvertBack(idx, typeof(int), null, culture));
        }

        var lang = new LanguageIndexConverter();
        Assert.Equal(0, lang.Convert("zh-CN", typeof(int), null, culture));
        Assert.Equal(1, lang.Convert("en-US", typeof(int), null, culture));
        Assert.Equal("en-US", lang.ConvertBack(1, typeof(string), null, culture));
        Assert.Equal("zh-CN", lang.ConvertBack(0, typeof(string), null, culture));
    }
}
