using System.Collections.Specialized;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Media.Immutable;
using KagiMio.Desktop.Controls;
using KagiMio.Desktop.Models;
using KagiMio.Desktop.Services;
using KagiMio.Desktop.Services.Platform;
using KagiMio.Desktop.ViewModels;
using KagiMio.Rendering;
using Xunit;

namespace KagiMio.Desktop.Tests;

public sealed class RenderingAndMotionTests
{
    [Theory]
    [InlineData(1160, 740, 2, 1)]
    [InlineData(400, 320, 20, 1)]
    [InlineData(1160, 740, 4, 2)]
    [InlineData(1740, 1111, 20, 6)]
    [InlineData(3840, 2160, 12, 6)]
    public void ParallelWorkIsBoundedAndCoversEveryRowOnce(int width, int height, int cores, int expected)
    {
        int count = ParallelRasterizer.BandCount(new PixelSize(width, height), cores);
        Assert.Equal(expected, count);
        int end = 0;
        for (int i = 0; i < count; i++)
        {
            var (top, bottom) = ParallelRasterizer.BandBounds(height, count, i);
            Assert.Equal(end, top);
            Assert.True(bottom > top);
            end = bottom;
        }
        Assert.Equal(height, end);
    }

    [Fact]
    public void RasterWorkersPreserveClipsAndNeverReuseAStaleFrame()
    {
        if (!OperatingSystem.IsWindows()) return;
        Assert.True(ParallelRasterizer.Supported);
        var size = new PixelSize(96, 103);
        byte[] pixels = GC.AllocateArray<byte>(size.Width * size.Height * 4, pinned: true);
        using var raster = new ParallelRasterizer(pixels, size, 4);
        using var shadows = new ShadowCache();
        using var backgrounds = new BackdropCache();
        for (int i = 0; i < 12; i++)
        {
            var context = raster.Begin(new Vector(96, 96));
            using (var canvas = new SoftwareDrawingContext(context, shadows, backgrounds, size, null))
            {
                canvas.Clear(Colors.Transparent);
                canvas.DrawRectangle(new ImmutableSolidColorBrush(Colors.White), null,
                    new RoundedRect(new Rect(0, 0, size.Width, size.Height)));
                canvas.DrawRectangle(new ImmutableSolidColorBrush(Colors.Black), null,
                    new RoundedRect(new Rect(0, 0, size.Width, size.Height)));
                canvas.PushClip(new Rect(5, 2, 80, size.Height - 4));
                canvas.DrawRectangle(new ImmutableSolidColorBrush(i % 2 == 0 ? Colors.Red : Colors.Blue),
                    null, new RoundedRect(new Rect(0, 0, size.Width, size.Height)));
                canvas.PopClip();
            }
            Assert.True(raster.Finish(context));
            for (int row = 0; row < size.Height; row++)
            {
                int offset = row * size.Width * 4;
                Assert.Equal(0, pixels[offset + 2]);
                bool inside = row >= 2 && row < size.Height - 2;
                Assert.Equal(inside && i % 2 == 0 ? 255 : 0, pixels[offset + 22]);
                Assert.Equal(inside && i % 2 != 0 ? 255 : 0, pixels[offset + 20]);
                Assert.Equal(255, pixels[offset + 23]);
            }
        }
    }

    [Theory]
    [InlineData(1740, 1110, 4)]
    [InlineData(2560, 1440, 2)]
    [InlineData(3840, 2160, 1)]
    public void DormantSceneCacheStaysWithinThePixelBudget(int width, int height, int count)
    {
        var spec = new WallpaperImage.FrameSpec(default, new PixelSize(width, height),
            BitmapInterpolationMode.MediumQuality, 1.5);
        Assert.Equal(count, WallpaperImage.RecentFrames.Capacity(spec));
    }

    [Theory]
    [InlineData(60, 165, false, 60)]
    [InlineData(90, 165, true, 90)]
    [InlineData(120, 60, false, 120)]
    [InlineData(120, 60, true, 60)]
    [InlineData(0, 165, false, 165)]
    [InlineData(0, 144, true, 144)]
    [InlineData(0, 0, true, 60)]
    public void ClockRespectsTheLiveDisplayAndSyncPreference(int limit, int hz, bool sync, int expected)
        => Assert.Equal(expected, FrameClock.ResolveLimit(limit, hz, sync));

    [Fact]
    public void GpuFailureUpdatesLiveModeOnceAndAllowsRetry()
    {
        var mode = new RenderMode(AppSettingsModel.DefaultUseCpuRendering);
        int fallbacks = 0;
        mode.GpuUnavailable += () => fallbacks++;
        Assert.True(mode.UseCpu);
        mode.FallBack();
        Assert.Equal(0, fallbacks);
        mode.UseCpu = false;
        mode.FallBack();
        mode.FallBack();
        Assert.True(mode.UseCpu);
        Assert.Equal(1, fallbacks);
        mode.UseCpu = false;
        Assert.False(mode.UseCpu);
    }

    [Theory]
    [InlineData(100, 105, 116)]
    [InlineData(100, 116, 116)]
    [InlineData(100, 117, 117)]
    [InlineData(100, 230, 230)]
    public void FrameClockWaitsOnlyForTheRemainingBudget(long scheduled, long finished, long expected)
        => Assert.Equal(expected, FrameClock.NextDeadline(scheduled, finished, 16));

    [Fact]
    public void FreshProfileUsesFluentWithSoftwareRenderingOffTheUiThread()
    {
        var settings = DesktopConfigData.CreateDefault().Settings;
        Assert.Equal(VisualStyle.Fluent, settings.VisualStyle);
        Assert.True(settings.UseCpuRendering);
        var options = Program.CreateWin32Options();
        Assert.Contains(Win32RenderingMode.Software, options.RenderingMode);
        Assert.Contains(Win32RenderingMode.AngleEgl, options.RenderingMode);
        Assert.Equal(Win32CompositionMode.RedirectionSurface, Assert.Single(options.CompositionMode));
        Assert.False(options.ShouldRenderOnUIThread);
    }

    [Theory]
    [InlineData(VisualStyle.Fluent)]
    [InlineData(VisualStyle.StarlightMio)]
    [InlineData(VisualStyle.LauncherAstral)]
    public void ExistingSkinSurvivesUpgradeAndRendererCanBeChangedIndependently(VisualStyle skin)
    {
        var directory = Directory.CreateTempSubdirectory("kagimio-render-");
        try
        {
            var store = new LocalConfigStore(directory.FullName);
            File.WriteAllText(store.ConfigFilePath, $$"""{"settings":{"visualStyle":"{{skin}}"} }""");
            var initial = store.Load();
            using (var session = new VaultSessionService(new MatchingRuleEngine(), new TotpService(), store, initial))
            {
                var settings = new SettingsViewModel(session, new LocalizationService());
                Assert.Equal(skin, session.Settings.VisualStyle);
                Assert.False(settings.UseGpuRendering);
                settings.UseGpuRendering = true;
            }

            var saved = store.Load().Settings;
            Assert.False(saved.UseCpuRendering);
            Assert.Equal(skin, saved.VisualStyle);
            var options = Program.CreateWin32Options();
            Assert.Equal(Win32RenderingMode.AngleEgl, options.RenderingMode[0]);
            Assert.Equal(Win32RenderingMode.Software, options.RenderingMode[^1]);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void GpuSwitchReflectsExistingCpuPreferenceAndNotifiesOncePerChange(bool cpu)
    {
        var directory = Directory.CreateTempSubdirectory("kagimio-render-");
        try
        {
            var store = new LocalConfigStore(directory.FullName);
            string value = cpu ? "true" : "false";
            File.WriteAllText(store.ConfigFilePath, $$"""{"settings":{"useCpuRendering":{{value}}} }""");
            using var session = new VaultSessionService(new MatchingRuleEngine(), new TotpService(), store, store.Load());
            var settings = new SettingsViewModel(session, new LocalizationService());
            Assert.Equal(!cpu, settings.UseGpuRendering);

            var changes = new List<bool>();
            settings.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(settings.UseGpuRendering))
                {
                    changes.Add(settings.UseGpuRendering);
                }
            };

            settings.UseGpuRendering = cpu;
            settings.UseGpuRendering = cpu;
            Assert.Equal(cpu, Assert.Single(changes));
            Assert.Equal(!cpu, session.Settings.UseCpuRendering);
            Assert.Equal(!cpu, store.Load().Settings.UseCpuRendering);
            Assert.DoesNotContain("useGpuRendering", File.ReadAllText(store.ConfigFilePath), StringComparison.OrdinalIgnoreCase);

            // If a backend is unavailable, restoring the model also restores the switch.
            session.Settings.UseCpuRendering = cpu;
            Assert.Equal(new[] { cpu, !cpu }, changes);
            Assert.Equal(cpu, store.Load().Settings.UseCpuRendering);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(0.25, 0.5)]
    [InlineData(0.5, 1)]
    [InlineData(0.75, 0.5)]
    [InlineData(1, 0)]
    public void MoteDriftAndBrightnessKeepTheirOriginalCycleWhenResumed(double elapsed, double expected)
    {
        var wave = new MioLauncherBackdrop.MoteWave(0);
        Assert.Equal(expected, wave.Ease(elapsed), 8);
        var resumed = new MioLauncherBackdrop.MoteWave(0.17);
        Assert.Equal(expected, resumed.Ease((elapsed + 1 - 0.17) % 1), 8);
    }

    [Fact]
    public void GeneratorSliderPublishesOneTokenUpdateAndKeepsSurvivingHistoryRows()
    {
        var service = new PasswordGeneratorService();
        var vm = new GeneratorViewModel(service, new LocalizationService());
        int tokenUpdates = 0;
        int historyResets = 0;
        vm.CurrentTokens.CollectionChanged += (_, _) => tokenUpdates++;
        vm.History.CollectionChanged += (_, e) =>
        {
            if (e.Action == NotifyCollectionChangedAction.Reset) historyResets++;
        };

        for (int length = 21; length <= 64; length++)
        {
            vm.Length = length;
            Assert.Equal(vm.CurrentPassword, string.Concat(vm.CurrentTokens.Select(t => t.Text)));
            Assert.Equal(service.History, vm.History);
            Assert.DoesNotContain(vm.History, h => h.Value == vm.CurrentPassword);
        }

        Assert.Equal(44, tokenUpdates);
        Assert.Equal(0, historyResets);
        Assert.Equal(PasswordGeneratorService.MaxHistoryItems, vm.History.Count);
        vm.ClearAll();
        Assert.Empty(vm.CurrentTokens);
        Assert.Empty(vm.History);
    }
}
