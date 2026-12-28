using KagiMio.Desktop.Services;
using KagiMio.Desktop.ViewModels;
using Xunit;

namespace KagiMio.Desktop.Tests;

public sealed class OpacityPersistenceTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), $"kagimio-opacity-{Guid.NewGuid():N}");
    private readonly VaultSessionService _session;

    public OpacityPersistenceTests()
    {
        _session = new VaultSessionService(new MatchingRuleEngine(), new TotpService(), _directory);
    }

    [Fact]
    public async Task SliderChanges_UpdatePreviewOncePerValue_ThenPersistBothFinalValues()
    {
        var settings = new SettingsViewModel(_session, new LocalizationService());
        var notifications = new List<string?>();
        settings.PropertyChanged += (_, e) => notifications.Add(e.PropertyName);

        settings.BackgroundAmbienceOpacity = 0.31;
        settings.LauncherPanelOpacity = 0.53;
        settings.BackgroundAmbienceOpacity = 0.49;
        settings.LauncherPanelOpacity = 0.87;

        Assert.False(File.Exists(_session.ConfigStore.ConfigFilePath));
        Assert.Equal("49%", settings.BackgroundAmbienceOpacityText);
        Assert.Equal("87%", settings.LauncherPanelOpacityText);
        string?[] expected =
        [
            nameof(settings.BackgroundAmbienceOpacity), nameof(settings.BackgroundAmbienceOpacityText),
            nameof(settings.LauncherPanelOpacity), nameof(settings.LauncherPanelOpacityText)
        ];
        Assert.Equal(expected.Concat(expected), notifications);

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        while (!File.Exists(_session.ConfigStore.ConfigFilePath))
        {
            await Task.Delay(20, timeout.Token);
        }

        var saved = _session.ConfigStore.Load().Settings;
        Assert.Equal(0.49, saved.BackgroundAmbienceOpacity);
        Assert.Equal(0.87, saved.LauncherPanelOpacity);
    }

    [Fact]
    public void AnotherSetting_SavesImmediatelyAndIncludesPendingOpacity()
    {
        _session.Settings.LauncherPanelOpacity = 0.82;
        _session.Settings.ShowMascot = false;

        var saved = _session.ConfigStore.Load().Settings;
        Assert.False(saved.ShowMascot);
        Assert.Equal(0.82, saved.LauncherPanelOpacity);
    }

    [Fact]
    public void Dispose_FlushesPendingOpacityAfterExplicitSave()
    {
        _session.Settings.BackgroundAmbienceOpacity = 0.41;
        _session.SaveConfig();
        Assert.Equal(0.41, _session.ConfigStore.Load().Settings.BackgroundAmbienceOpacity);

        _session.Settings.LauncherPanelOpacity = 0.76;
        _session.Settings.BackgroundAmbienceOpacity = 0.88;
        _session.Dispose();

        var saved = _session.ConfigStore.Load().Settings;
        Assert.Equal(0.76, saved.LauncherPanelOpacity);
        Assert.Equal(0.88, saved.BackgroundAmbienceOpacity);
    }

    public void Dispose()
    {
        _session.Dispose();
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }
}
