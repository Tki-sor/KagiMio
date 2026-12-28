using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Rendering.Composition;
using Avalonia.Rendering.Composition.Animations;
using Avalonia.Styling;
using KagiMio.Desktop.Models;
using KagiMio.Desktop.Services;
using System.Diagnostics;

namespace KagiMio.Desktop.Controls;

public sealed partial class MioLauncherBackdrop : UserControl
{
    private static readonly LinearEasing Linear = new();
    private readonly Stopwatch _effectsClock = new();
    private readonly MoteAnim[] _motes;
    private readonly WallpaperImage.RecentFrames _recentFrames = new();

    private string? _displayedUri;
    private int _requestVersion;
    private CancellationTokenSource? _fade;
    private bool _isAttached;
    private Window? _hostWindow;

    public static readonly StyledProperty<string> SceneProperty =
        AvaloniaProperty.Register<MioLauncherBackdrop, string>(nameof(Scene), "Main");

    public static readonly StyledProperty<string?> ActiveSceneIdProperty =
        AvaloniaProperty.Register<MioLauncherBackdrop, string?>(nameof(ActiveSceneId));

    public static readonly StyledProperty<bool> ShowCharacterProperty =
        AvaloniaProperty.Register<MioLauncherBackdrop, bool>(nameof(ShowCharacter), true);

    public static readonly StyledProperty<bool> ShowDecorationsProperty =
        AvaloniaProperty.Register<MioLauncherBackdrop, bool>(nameof(ShowDecorations), true);

    public static readonly StyledProperty<bool> EnableAnimationsProperty =
        AvaloniaProperty.Register<MioLauncherBackdrop, bool>(nameof(EnableAnimations), true);

    static MioLauncherBackdrop()
    {
        SceneProperty.Changed.AddClassHandler<MioLauncherBackdrop>((c, _) => c.OnDynamicPropertyChanged(allowCrossfade: false));
        ActiveSceneIdProperty.Changed.AddClassHandler<MioLauncherBackdrop>((c, _) => c.OnDynamicPropertyChanged(allowCrossfade: true));
        ShowCharacterProperty.Changed.AddClassHandler<MioLauncherBackdrop>((c, _) => c.OnDynamicPropertyChanged(allowCrossfade: false));
        ShowDecorationsProperty.Changed.AddClassHandler<MioLauncherBackdrop>((c, _) => c.OnDynamicPropertyChanged(allowCrossfade: false));
        EnableAnimationsProperty.Changed.AddClassHandler<MioLauncherBackdrop>((c, _) =>
        {
            if (!c.EnableAnimations)
            {
                c.FinishFade();
            }

            c.SyncEffects();
        });
        IsVisibleProperty.Changed.AddClassHandler<MioLauncherBackdrop>((c, _) =>
        {
            if (c._isAttached)
            {
                if (c.IsVisible)
                {
                    c.ApplyScene(allowCrossfade: false);
                }
                else
                {
                    c._requestVersion++;
                    c.FinishFade();
                    c._recentFrames.Clear();
                }

                c.SyncEffects();
            }
        });
    }

    public MioLauncherBackdrop()
    {
        InitializeComponent();
        FrontKvImage.History = BackKvImage.History = _recentFrames;

        _motes =
        [
            CreateMote(Dust1, driftY: -18, minOpacity: 0.25, maxOpacity: 0.95, periodSec: 6.2, phaseSec: 0.0),
            CreateMote(Dust2, driftY: -22, minOpacity: 0.20, maxOpacity: 0.88, periodSec: 7.4, phaseSec: 1.4),
            CreateMote(Dust3, driftY: -16, minOpacity: 0.28, maxOpacity: 0.96, periodSec: 5.8, phaseSec: 0.7),
            CreateMote(Dust4, driftY: -20, minOpacity: 0.22, maxOpacity: 0.92, periodSec: 6.8, phaseSec: 2.1),
            CreateMote(Dust5, driftY: -18, minOpacity: 0.20, maxOpacity: 0.90, periodSec: 7.0, phaseSec: 1.0),
            CreateMote(Dust6, driftY: -24, minOpacity: 0.15, maxOpacity: 0.82, periodSec: 8.2, phaseSec: 0.4),
            CreateMote(Dust7, driftY: -15, minOpacity: 0.22, maxOpacity: 0.90, periodSec: 6.5, phaseSec: 1.7),
            CreateMote(Dust8, driftY: -22, minOpacity: 0.18, maxOpacity: 0.84, periodSec: 7.8, phaseSec: 2.5)
        ];

        Loaded += (_, _) => SyncEffects();
        ActualThemeVariantChanged += (_, _) =>
        {
            if (_isAttached && IsVisible)
            {
                ApplyScene(allowCrossfade: _displayedUri is not null);
            }
        };
        AttachedToVisualTree += (_, _) =>
        {
            _isAttached = true;
            HookHostWindow();
            if (IsVisible)
            {
                ApplyScene(allowCrossfade: false);
            }
            SyncEffects();
        };
        DetachedFromVisualTree += (_, _) =>
        {
            _isAttached = false;
            _requestVersion++;
            FinishFade();
            _recentFrames.Clear();
            UnhookHostWindow();
            SyncEffects();
        };
    }

    public string Scene
    {
        get => GetValue(SceneProperty);
        set => SetValue(SceneProperty, value);
    }

    public string? ActiveSceneId
    {
        get => GetValue(ActiveSceneIdProperty);
        set => SetValue(ActiveSceneIdProperty, value);
    }

    public bool ShowCharacter
    {
        get => GetValue(ShowCharacterProperty);
        set => SetValue(ShowCharacterProperty, value);
    }

    public bool ShowDecorations
    {
        get => GetValue(ShowDecorationsProperty);
        set => SetValue(ShowDecorationsProperty, value);
    }

    public bool EnableAnimations
    {
        get => GetValue(EnableAnimationsProperty);
        set => SetValue(EnableAnimationsProperty, value);
    }

    private void HookHostWindow()
    {
        UnhookHostWindow();
        if (TopLevel.GetTopLevel(this) is Window win)
        {
            _hostWindow = win;
            _hostWindow.PropertyChanged += OnHostWindowPropertyChanged;
        }
    }

    private void UnhookHostWindow()
    {
        if (_hostWindow is not null)
        {
            _hostWindow.PropertyChanged -= OnHostWindowPropertyChanged;
            _hostWindow = null;
        }
    }

    private void OnHostWindowPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == Window.WindowStateProperty || e.Property == IsVisibleProperty)
        {
            SyncEffects();
        }
    }

    private void OnDynamicPropertyChanged(bool allowCrossfade)
    {
        if (!_isAttached || !IsVisible)
        {
            return;
        }

        ApplyScene(allowCrossfade: allowCrossfade && _displayedUri is not null);
        SyncEffects();
    }

    private void ApplyScene(bool allowCrossfade)
    {
        bool isAuth = string.Equals(Scene, "Auth", StringComparison.OrdinalIgnoreCase);
        bool isDark = ActualThemeVariant == ThemeVariant.Dark;

        if (EffectsLayer is not null)
        {
            EffectsLayer.IsVisible = ShowDecorations;
        }

        if (OrbitHost is not null)
        {
            if (isAuth)
            {
                OrbitHost.HorizontalAlignment = HorizontalAlignment.Left;
                OrbitHost.Margin = new Thickness(-8, 0, 0, 0);
            }
            else
            {
                OrbitHost.HorizontalAlignment = HorizontalAlignment.Right;
                OrbitHost.Margin = new Thickness(0, -18, 22, 0);
            }
        }

        if (LeftScrim is not null)
        {
            LeftScrim.IsVisible = !isAuth;
        }

        if (RightScrim is not null)
        {
            RightScrim.IsVisible = isAuth;
        }

        if (ShowCharacter)
        {
            LauncherSceneDefinition sceneDef = isAuth
                ? LauncherSceneCatalog.ResolveForAuth()
                : LauncherSceneCatalog.ResolveForMainNav(ActiveSceneId, MainNavSection.Vault);

            string targetUri = sceneDef.ResolveAssetUri(isDark);
            _ = TransitionToImageAsync(targetUri, LauncherBitmapCache.Backgrounds, allowCrossfade);
        }
        else
        {
            string targetUri = isDark
                ? "avares://KagiMio.Desktop/Assets/mio_bg_starlight_dark.png"
                : "avares://KagiMio.Desktop/Assets/mio_bg_starlight_light.png";
            _ = TransitionToImageAsync(targetUri, LauncherBitmapCache.Originals, allowCrossfade: false);
        }
    }

    private async Task TransitionToImageAsync(string assetUri, LauncherBitmapCache cache, bool allowCrossfade)
    {
        // Returning to the current scene must also supersede a slower, pending decode.
        int version = ++_requestVersion;
        if (_displayedUri == assetUri && FrontKvImage.OriginalSource is not null)
        {
            return;
        }

        var nextBitmap = await cache.LoadAsync(assetUri);
        if (version != _requestVersion || nextBitmap is null || !_isAttached || !IsVisible)
        {
            return;
        }

        if (allowCrossfade && EnableAnimations && BackKvImage.OriginalSource != nextBitmap)
        {
            await FrontKvImage.PrepareNextAsync(nextBitmap);
            if (version != _requestVersion || !_isAttached || !IsVisible)
            {
                return;
            }
        }

        // Preserve the current blend on a reversal. For a third scene retain the
        // more visible layer, so a barely started fade never flashes at full opacity.
        var previous = FrontKvImage.OriginalSource;
        double startOpacity = 0;
        if (BackKvImage.OriginalSource is { } back)
        {
            if (back == nextBitmap)
            {
                startOpacity = 1 - FrontKvImage.Opacity;
            }
            else if (FrontKvImage.Opacity < 0.5)
            {
                previous = back;
            }
        }

        bool crossfade = allowCrossfade && EnableAnimations && previous is not null && startOpacity < 1;
        FinishFade(keepBack: crossfade);
        if (crossfade && previous == FrontKvImage.OriginalSource)
        {
            FrontKvImage.SwapWith(BackKvImage);
        }

        _displayedUri = assetUri;
        FrontKvImage.OriginalSource = nextBitmap;
        // JPEG scenes fill the complete panel. Retain the underlying gradient for
        // first paint, transparent artwork and a fade from transparent artwork.
        bool opaque = assetUri.EndsWith(".jpeg", StringComparison.OrdinalIgnoreCase)
            || assetUri.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase);
        BackdropGradient.IsVisible = !opaque || (crossfade && BackdropGradient.IsVisible);
        if (!crossfade)
        {
            return;
        }

        using var fade = new CancellationTokenSource();
        _fade = fade;
        var animation = new Animation
        {
            Duration = TimeSpan.FromMilliseconds(280),
            Easing = new CubicEaseOut(),
            FillMode = FillMode.Backward,
            Children =
            {
                new KeyFrame { Cue = new Cue(0), Setters = { new Setter(OpacityProperty, startOpacity) } },
                new KeyFrame { Cue = new Cue(1), Setters = { new Setter(OpacityProperty, 1.0) } }
            }
        };
        try
        {
            await animation.RunAsync(FrontKvImage, fade.Token);
        }
        catch (OperationCanceledException) when (fade.IsCancellationRequested)
        {
            // Superseded by a new scene, hidden, or animations turned off.
        }
        finally
        {
            if (_fade == fade)
            {
                _fade = null;
                BackKvImage.OriginalSource = null;
                BackdropGradient.IsVisible = !opaque;
            }
        }
    }

    private void FinishFade(bool keepBack = false)
    {
        if (_fade is { } fade)
        {
            _fade = null;
            fade.Cancel();
            if (!keepBack)
            {
                BackKvImage.OriginalSource = null;
            }
        }
    }

    private void SyncEffects()
    {
        bool windowActive = _hostWindow is null || (_hostWindow.IsVisible && _hostWindow.WindowState != WindowState.Minimized);
        bool run = _isAttached && IsLoaded && IsVisible && windowActive && ShowDecorations && EnableAnimations;
        if (run == _effectsClock.IsRunning)
        {
            return;
        }

        // Only sample the clock when starting or pausing. The compositor advances
        // the rings and motes together, independently of UI layout and input.
        if (run)
        {
            _effectsClock.Start();
        }
        else
        {
            _effectsClock.Stop();
        }

        double seconds = _effectsClock.Elapsed.TotalSeconds;
        SetOrbitMotion(OrbitOuter, run, seconds, 56, MathF.Tau);
        SetOrbitMotion(OrbitInner, run, seconds, 38, -MathF.Tau);
        foreach (var mote in _motes)
        {
            mote.SetMotion(run, seconds);
        }
    }

    private static void SetOrbitMotion(Control ring, bool run, double seconds, double period, float turn)
    {
        if (ElementComposition.GetElementVisual(ring) is not { } visual)
        {
            return;
        }

        float angle = (float)(seconds % period / period * turn);
        if (!run)
        {
            visual.RotationAngle = angle;
            return;
        }

        visual.CenterPoint = new Vector3D(ring.Width / 2, ring.Height / 2, 0);
        var rotation = visual.Compositor.CreateScalarKeyFrameAnimation();
        rotation.Duration = TimeSpan.FromSeconds(period);
        rotation.IterationBehavior = AnimationIterationBehavior.Forever;
        rotation.InsertKeyFrame(0, angle);
        rotation.InsertKeyFrame(1, angle + turn, Linear);
        visual.StartAnimation(nameof(CompositionVisual.RotationAngle), rotation);
    }

    private static MoteAnim CreateMote(
        Control target, double driftY, double minOpacity, double maxOpacity, double periodSec, double phaseSec)
    {
        target.Opacity = (minOpacity + maxOpacity) * 0.5;
        return new MoteAnim(target, driftY, minOpacity, maxOpacity, periodSec, phaseSec);
    }

    // A single cosine cycle with the original per-particle phase, reused by both tracks.
    internal sealed class MoteWave(double phase) : Easing
    {
        public override double Ease(double progress) => 0.5 - 0.5 * Math.Cos((progress + phase) * Math.Tau);
    }

    private sealed class MoteAnim(
        Control target, double driftY, double minOpacity, double maxOpacity, double periodSec, double phaseSec)
    {
        public void SetMotion(bool run, double seconds)
        {
            if (ElementComposition.GetElementVisual(target) is not { } visual)
            {
                return;
            }

            var wave = new MoteWave((seconds + phaseSec) % periodSec / periodSec);
            // Bounds stay under layout control even when resizing the window.
            var travel = new Vector(0, -driftY / target.Height);
            if (!run)
            {
                double fraction = wave.Ease(0);
                visual.AnchorPoint = travel * fraction;
                target.Opacity = minOpacity + fraction * (maxOpacity - minOpacity);
                visual.Opacity = (float)target.Opacity;
                return;
            }

            var drift = visual.Compositor.CreateVectorKeyFrameAnimation();
            var glow = visual.Compositor.CreateScalarKeyFrameAnimation();
            drift.Duration = glow.Duration = TimeSpan.FromSeconds(periodSec);
            drift.IterationBehavior = glow.IterationBehavior = AnimationIterationBehavior.Forever;
            drift.InsertKeyFrame(0, default);
            drift.InsertKeyFrame(1, travel, wave);
            glow.InsertKeyFrame(0, (float)minOpacity);
            glow.InsertKeyFrame(1, (float)maxOpacity, wave);
            visual.Opacity = (float)target.Opacity;
            visual.StartAnimation(nameof(CompositionVisual.AnchorPoint), drift);
            visual.StartAnimation(nameof(CompositionVisual.Opacity), glow);
        }
    }
}
