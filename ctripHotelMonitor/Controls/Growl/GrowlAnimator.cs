using System;
using System.Numerics;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Hosting;

namespace ctripHotelMonitor.Controls;

internal static class GrowlAnimator
{
    private const float Distance = 24f;

    public static void Show(FrameworkElement element, GrowlShowAnimation kind, TimeSpan duration)
    {
        if (kind == GrowlShowAnimation.None)
            return;

        var visual = ElementCompositionPreview.GetElementVisual(element);
        var compositor = visual.Compositor;
        var easing = compositor.CreateCubicBezierEasingFunction(new Vector2(0.16f, 1f), new Vector2(0.3f, 1f));

        var fade = compositor.CreateScalarKeyFrameAnimation();
        fade.Duration = kind == GrowlShowAnimation.Fade ? TimeSpan.FromTicks(duration.Ticks * 2) : duration;
        fade.InsertKeyFrame(0f, 0f);
        fade.InsertKeyFrame(1f, (float)element.Opacity, FadeEasing(compositor));
        visual.StartAnimation("Opacity", fade);

        if (kind == GrowlShowAnimation.Slide)
        {
            float width = (float)element.ActualWidth + Distance;
            Translate(element, visual, compositor, new Vector3(width, 0, 0), Vector3.Zero, duration, easing);
        }
    }

    public static void Close(FrameworkElement element, GrowlCloseAnimation kind, TimeSpan duration, Action completed)
    {
        if (kind == GrowlCloseAnimation.None)
        {
            completed();
            return;
        }

        var visual = ElementCompositionPreview.GetElementVisual(element);
        var compositor = visual.Compositor;
        var easing = compositor.CreateCubicBezierEasingFunction(new Vector2(0.4f, 0f), new Vector2(1f, 1f));
        var batch = compositor.CreateScopedBatch(CompositionBatchTypes.Animation);

        var fade = compositor.CreateScalarKeyFrameAnimation();
        fade.Duration = kind == GrowlCloseAnimation.Fade ? TimeSpan.FromTicks(duration.Ticks * 2) : duration;
        fade.InsertKeyFrame(1f, 0f, FadeEasing(compositor));
        visual.StartAnimation("Opacity", fade);

        if (kind == GrowlCloseAnimation.Slide)
        {
            float width = (float)element.ActualWidth + Distance;
            Translate(element, visual, compositor, Vector3.Zero, new Vector3(width, 0, 0), duration, easing);
        }

        batch.Completed += (_, _) => element.DispatcherQueue.TryEnqueue(() => completed());
        batch.End();
    }

    public static void Shift(FrameworkElement element, Vector2 delta, TimeSpan duration)
    {
        var visual = ElementCompositionPreview.GetElementVisual(element);
        var compositor = visual.Compositor;
        var easing = compositor.CreateCubicBezierEasingFunction(new Vector2(0.16f, 1f), new Vector2(0.3f, 1f));
        Translate(element, visual, compositor, new Vector3(delta, 0), Vector3.Zero, duration, easing);
    }

    private static CompositionEasingFunction FadeEasing(Compositor compositor)
        => compositor.CreateCubicBezierEasingFunction(new Vector2(0.4f, 0f), new Vector2(0.2f, 1f));

    private static void Translate(FrameworkElement element, Visual visual, Compositor compositor, Vector3 from, Vector3 to, TimeSpan duration, CompositionEasingFunction easing)
    {
        ElementCompositionPreview.SetIsTranslationEnabled(element, true);
        visual.Properties.InsertVector3("Translation", from);

        var animation = compositor.CreateVector3KeyFrameAnimation();
        animation.Duration = duration;
        animation.InsertKeyFrame(0f, from);
        animation.InsertKeyFrame(1f, to, easing);
        visual.StartAnimation("Translation", animation);
    }
}
