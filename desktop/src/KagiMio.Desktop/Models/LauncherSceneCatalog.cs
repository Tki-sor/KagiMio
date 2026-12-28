using Avalonia.Platform;

namespace KagiMio.Desktop.Models;

/// <summary>
/// Metadata entry describing one full-bleed Launcher Astral wallpaper scene slot.
/// Automatically prefers dedicated newly drawn CG files under Assets/Scenes/ once present,
/// and falls back cleanly without repeating the same pose across main views while pending.
/// </summary>
public sealed record LauncherSceneDefinition(
    string Id,
    string TitleKey,
    string DescKey,
    string DedicatedDarkAssetUri,
    string DedicatedLightAssetUri,
    string FallbackDarkAssetUri,
    string FallbackLightAssetUri,
    bool IsDedicatedForAuth = false)
{
    public bool HasDedicatedDarkAsset => LauncherSceneCatalog.ResolveExistingUri(DedicatedDarkAssetUri) is not null;

    public bool HasDedicatedLightAsset => LauncherSceneCatalog.ResolveExistingUri(DedicatedLightAssetUri) is not null;

    public bool HasAnyDedicatedAsset => HasDedicatedDarkAsset || HasDedicatedLightAsset;

    public string ResolveAssetUri(bool isDark)
    {
        string? darkUri = LauncherSceneCatalog.ResolveExistingUri(DedicatedDarkAssetUri);
        string? lightUri = LauncherSceneCatalog.ResolveExistingUri(DedicatedLightAssetUri);

        if (isDark)
        {
            return darkUri ?? lightUri ?? FallbackDarkAssetUri;
        }

        return lightUri ?? darkUri ?? FallbackLightAssetUri;
    }

    public string ResolvePreviewThumbnailUri(bool isDark) => ResolveAssetUri(isDark);
}

public static class LauncherSceneCatalog
{
    public const string AutoSceneId = "auto";
    public const string AuthSceneId = "auth-gate";
    public const string VaultSanctuaryId = "vault-sanctuary";
    public const string GeneratorForgeId = "generator-forge";
    public const string AutofillMatrixId = "autofill-matrix";
    public const string SettingsLoungeId = "settings-lounge";
    public const string VaultAuroraId = "vault-aurora";

    private const string AssetsBase = "avares://KagiMio.Desktop/Assets/";
    private const string ScenesBase = "avares://KagiMio.Desktop/Assets/Scenes/";

    public static IReadOnlyList<LauncherSceneDefinition> AllScenes { get; } =
    [
        new(
            Id: VaultSanctuaryId,
            TitleKey: "scene.vaultSanctuary.title",
            DescKey: "scene.vaultSanctuary.desc",
            DedicatedDarkAssetUri: ScenesBase + "scene_vault_sanctuary_dark.png",
            DedicatedLightAssetUri: ScenesBase + "scene_vault_sanctuary_light.png",
            FallbackDarkAssetUri: AssetsBase + "mio_kv_main_dark.png",
            FallbackLightAssetUri: AssetsBase + "mio_kv_main_light.png"),
        new(
            Id: GeneratorForgeId,
            TitleKey: "scene.generatorForge.title",
            DescKey: "scene.generatorForge.desc",
            DedicatedDarkAssetUri: ScenesBase + "scene_generator_forge_dark.png",
            DedicatedLightAssetUri: ScenesBase + "scene_generator_forge.png",
            FallbackDarkAssetUri: AssetsBase + "mio_bg_starlight_dark.png",
            FallbackLightAssetUri: AssetsBase + "mio_bg_starlight_light.png"),
        new(
            Id: AutofillMatrixId,
            TitleKey: "scene.autofillMatrix.title",
            DescKey: "scene.autofillMatrix.desc",
            DedicatedDarkAssetUri: ScenesBase + "scene_autofill_matrix.png",
            DedicatedLightAssetUri: ScenesBase + "scene_autofill_matrix_light.png",
            FallbackDarkAssetUri: AssetsBase + "mio_kv_main_dark.png",
            FallbackLightAssetUri: AssetsBase + "mio_kv_main_light.png"),
        new(
            Id: SettingsLoungeId,
            TitleKey: "scene.settingsLounge.title",
            DescKey: "scene.settingsLounge.desc",
            DedicatedDarkAssetUri: ScenesBase + "scene_settings_lounge.png",
            DedicatedLightAssetUri: ScenesBase + "scene_settings_lounge_light.png",
            FallbackDarkAssetUri: AssetsBase + "mio_bg_starlight_dark.png",
            FallbackLightAssetUri: AssetsBase + "mio_bg_starlight_light.png"),
        new(
            Id: VaultAuroraId,
            TitleKey: "scene.vaultAurora.title",
            DescKey: "scene.vaultAurora.desc",
            DedicatedDarkAssetUri: ScenesBase + "scene_vault_aurora.png",
            DedicatedLightAssetUri: ScenesBase + "scene_vault_aurora_light.png",
            FallbackDarkAssetUri: AssetsBase + "mio_bg_starlight_dark.png",
            FallbackLightAssetUri: AssetsBase + "mio_bg_starlight_light.png"),
        new(
            Id: AuthSceneId,
            TitleKey: "scene.authGate.title",
            DescKey: "scene.authGate.desc",
            DedicatedDarkAssetUri: ScenesBase + "scene_auth_dark.png",
            DedicatedLightAssetUri: ScenesBase + "scene_auth_light.png",
            FallbackDarkAssetUri: AssetsBase + "mio_kv_auth_dark.png",
            FallbackLightAssetUri: AssetsBase + "mio_kv_auth_light.png",
            IsDedicatedForAuth: true)
    ];

    public static IReadOnlyList<LauncherSceneDefinition> MainSelectableScenes { get; } =
        AllScenes.Where(s => !s.IsDedicatedForAuth).ToArray();

    public static string NormalizeSceneId(string? rawId)
    {
        if (string.IsNullOrWhiteSpace(rawId))
        {
            return AutoSceneId;
        }

        string trimmed = rawId.Trim();
        if (string.Equals(trimmed, AutoSceneId, StringComparison.OrdinalIgnoreCase))
        {
            return AutoSceneId;
        }

        LauncherSceneDefinition? found = AllScenes.FirstOrDefault(s =>
            string.Equals(s.Id, trimmed, StringComparison.OrdinalIgnoreCase));
        return found?.Id ?? AutoSceneId;
    }

    public static LauncherSceneDefinition ResolveForMainNav(string? configuredSceneId, MainNavSection activeSection)
    {
        string normalized = NormalizeSceneId(configuredSceneId);
        if (!string.Equals(normalized, AutoSceneId, StringComparison.Ordinal))
        {
            LauncherSceneDefinition? explicitScene = MainSelectableScenes.FirstOrDefault(s =>
                string.Equals(s.Id, normalized, StringComparison.Ordinal));
            if (explicitScene is not null)
            {
                return explicitScene;
            }
        }

        string targetId = activeSection switch
        {
            MainNavSection.Generator => GeneratorForgeId,
            MainNavSection.DesktopAutofill => AutofillMatrixId,
            MainNavSection.Settings => SettingsLoungeId,
            _ => VaultSanctuaryId
        };

        return MainSelectableScenes.First(s => string.Equals(s.Id, targetId, StringComparison.Ordinal));
    }

    public static LauncherSceneDefinition ResolveForAuth()
    {
        return AllScenes.First(s => string.Equals(s.Id, AuthSceneId, StringComparison.Ordinal));
    }

    private static readonly string[] SupportedImageExtensions = [".png", ".jpeg", ".jpg"];

    public static string? ResolveExistingUri(string? avaresUri)
    {
        if (string.IsNullOrWhiteSpace(avaresUri))
        {
            return null;
        }

        if (AssetExists(avaresUri))
        {
            return avaresUri;
        }

        int dotIndex = avaresUri.LastIndexOf('.');
        int slashIndex = avaresUri.LastIndexOf('/');
        string baseUri = dotIndex > slashIndex ? avaresUri[..dotIndex] : avaresUri;

        foreach (string ext in SupportedImageExtensions)
        {
            string candidate = baseUri + ext;
            if (!string.Equals(candidate, avaresUri, StringComparison.OrdinalIgnoreCase) && AssetExists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }

    public static bool AssetExists(string? avaresUri)
    {
        if (string.IsNullOrWhiteSpace(avaresUri))
        {
            return false;
        }

        try
        {
            return AssetLoader.Exists(new Uri(avaresUri, UriKind.Absolute));
        }
        catch
        {
            return false;
        }
    }
}
