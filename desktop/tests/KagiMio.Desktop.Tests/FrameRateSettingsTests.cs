using KagiMio.Desktop.Models;
using KagiMio.Desktop.Services;
using KagiMio.Desktop.Services.Platform;
using KagiMio.Desktop.ViewModels;
using Xunit;

namespace KagiMio.Desktop.Tests;

public sealed class FrameRateSettingsTests : IDisposable
{
    private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("kagimio-framerate-");
    private readonly LocalConfigStore _store;

    public FrameRateSettingsTests()
    {
        _store = new LocalConfigStore(_directory.FullName);
    }

    private VaultSessionService OpenSession() =>
        new(new MatchingRuleEngine(), new TotpService(), _store, _store.Load());

    [Fact]
    public void ExistingProfilesDefaultTo60FpsWithVSyncOff()
    {
        File.WriteAllText(_store.ConfigFilePath, """{"settings":{"useCpuRendering":false}}""");
        using var session = OpenSession();
        var vm = new SettingsViewModel(session, new LocalizationService());
        Assert.True(vm.UseGpuRendering);
        Assert.Equal(OperatingSystem.IsWindows(), vm.SupportsFrameTiming);
        Assert.Equal(60, vm.FrameRateLimit);
        Assert.False(vm.EnableVSync);
        Assert.Equal("60 FPS", vm.SelectedFrameRateOption?.Label);
        Assert.Equal(new[] { "60 FPS", "90 FPS", "120 FPS" }, vm.FrameRateOptions.Select(option => option.Label));
    }

    [Fact]
    public void DisplayChangesUpdateTheFollowLabelWithoutOverwritingThePreference()
    {
        using var session = OpenSession();
        var vm = new SettingsViewModel(session, new LocalizationService());
        vm.DisplayRefreshRate = 120;
        Assert.DoesNotContain(vm.FrameRateOptions, item => item.Limit == 0);
        vm.DisplayRefreshRate = 121;
        var follow = Assert.Single(vm.FrameRateOptions, item => item.Limit == 0);
        Assert.Equal("跟随屏幕 (121 Hz)", follow.Label);
        Assert.False(File.Exists(_store.ConfigFilePath));

        vm.SelectedFrameRateOption = follow;
        vm.DisplayRefreshRate = 165;
        vm.Language = LocalizationService.EnUs;
        Assert.Equal("Follow display (165 Hz)", follow.Label);
        vm.DisplayRefreshRate = 75;
        Assert.Same(follow, vm.SelectedFrameRateOption);
        Assert.Equal("Follow display (75 Hz)", follow.Label);
        Assert.Equal(0, _store.Load().Settings.FrameRateLimit);

        vm.SelectedFrameRateOption = vm.FrameRateOptions.Single(item => item.Limit == 90);
        Assert.DoesNotContain(vm.FrameRateOptions, item => item.Limit == 0);
        Assert.Equal(90, _store.Load().Settings.FrameRateLimit);
    }

    [Theory]
    [InlineData(60)]
    [InlineData(90)]
    [InlineData(120)]
    [InlineData(0)]
    public void FrameRateAndVSyncRoundTripIndependentlyOfRenderingMode(int limit)
    {
        using (var session = OpenSession())
        {
            var vm = new SettingsViewModel(session, new LocalizationService()) { DisplayRefreshRate = 144 };
            vm.SelectedFrameRateOption = vm.FrameRateOptions.Single(item => item.Limit == limit);
            vm.EnableVSync = true;
            Assert.False(vm.UseGpuRendering);
        }

        using var reopened = OpenSession();
        var restored = new SettingsViewModel(reopened, new LocalizationService());
        Assert.Equal(60, restored.DisplayRefreshRate);
        Assert.Equal(limit, restored.SelectedFrameRateOption?.Limit);
        Assert.True(restored.EnableVSync);
        restored.EnableVSync = false;
        Assert.False(_store.Load().Settings.EnableVSync);
        Assert.Equal(limit, restored.FrameRateLimit);
    }

    [Fact]
    public void InvalidCapsAreNormalizedBeforeSavingOrNotifying()
    {
        File.WriteAllText(_store.ConfigFilePath, """{"settings":{"frameRateLimit":-1,"enableVSync":true}}""");
        using var session = OpenSession();
        Assert.Equal(60, session.Settings.FrameRateLimit);
        Assert.True(session.Settings.EnableVSync);
        session.Settings.FrameRateLimit = 90;
        session.Settings.FrameRateLimit = 144;
        Assert.Equal(60, session.Settings.FrameRateLimit);
        Assert.Equal(60, _store.Load().Settings.FrameRateLimit);
    }

    public void Dispose() => _directory.Delete(recursive: true);
}
