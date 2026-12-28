using Avalonia;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Rendering.Composition;

namespace KagiMio.Desktop.Controls;

/// <summary>One-shot transitions for pages, popovers, and feedback toasts.</summary>
public static class UiMotion
{
    private static readonly CubicEaseOut EaseOut = new();

    public static void PlayEnter(Control? target, double offsetY = 10, double startOpacity = 0.0, int durationMs = 200)
    {
        if (target is null || ElementComposition.GetElementVisual(target) is not { } visual)
        {
            return;
        }

        // A newly shown panel may have no bounds until this layout pass finishes.
        // Commit both animations with its first frame, without changing its layout or bindings.
        visual.Compositor.RequestCompositionUpdate(() =>
        {
            if (!target.IsEffectivelyVisible || ElementComposition.GetElementVisual(target) != visual)
            {
                return;
            }

            var duration = TimeSpan.FromMilliseconds(durationMs);
            var opacity = visual.Compositor.CreateScalarKeyFrameAnimation();
            opacity.Duration = duration;
            opacity.InsertKeyFrame(0, (float)startOpacity);
            opacity.InsertKeyFrame(1, (float)target.Opacity, EaseOut);
            visual.StartAnimation(nameof(CompositionVisual.Opacity), opacity);

            // Layout owns Offset. A relative anchor translates the rendered content
            // independently, so resizing or repositioning a popup cannot move it back.
            if (offsetY != 0 && target.Bounds.Height > 0)
            {
                var move = visual.Compositor.CreateVectorKeyFrameAnimation();
                move.Duration = duration;
                move.InsertKeyFrame(0, visual.AnchorPoint - new Vector(0, offsetY / target.Bounds.Height));
                move.InsertKeyFrame(1, visual.AnchorPoint, EaseOut);
                visual.StartAnimation(nameof(CompositionVisual.AnchorPoint), move);
            }
        });
    }

    public static void PlayFade(Control? target, double startOpacity = 0.55, int durationMs = 150)
        => PlayEnter(target, 0, startOpacity, durationMs);
}
