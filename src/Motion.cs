using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace OpenDock
{
    // One way for things to come and go, everywhere: a card springs up from slightly smaller as it fades in (the
    // library's spring: quick, one soft overshoot), and shrinks a touch as it fades out. `origin` is where it grows
    // from, as a fraction of its size (0.5, 0 = from the top middle, under a menu; 0.5, 1 = from the bottom, over the Dock).
    static class Motion
    {
        public static void Appear(UIElement e, Point origin, double from = 0.9)
        {
            if (e == null) return;
            var s = new ScaleTransform(from, from);
            e.RenderTransformOrigin = origin;
            e.RenderTransform = s;
            var spring = new Spring();
            var grow = new DoubleAnimation(from, 1, TimeSpan.FromSeconds(spring.Seconds)) { EasingFunction = spring };
            s.BeginAnimation(ScaleTransform.ScaleXProperty, grow);
            s.BeginAnimation(ScaleTransform.ScaleYProperty, grow);
            e.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(170)));
        }

        // New content arriving in place (a Settings pane, a folder's files, a column): it fades in as it rises a few points
        // into place, quick enough never to be in the way.
        public static void Enter(UIElement e, double rise = 10, int ms = 240)
        {
            if (e == null) return;
            var move = e.RenderTransform as TranslateTransform;
            if (move == null || move.IsFrozen) { move = new TranslateTransform(); e.RenderTransform = move; }
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            move.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(rise, 0, TimeSpan.FromMilliseconds(ms)) { EasingFunction = ease });
            e.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(ms - 40)) { EasingFunction = ease });
        }

        // Something shown or hidden in a row or bar: it grows in / shrinks out and fades, then is collapsed once gone.
        public static void Toggle(FrameworkElement e, bool show)
        {
            if (e == null) return;
            if (show == (e.Visibility == Visibility.Visible) && e.Opacity > 0) return;
            if (show) { e.Visibility = Visibility.Visible; Enter(e, 4, 200); }
            else Disappear(e, delegate { e.Visibility = Visibility.Collapsed; e.BeginAnimation(UIElement.OpacityProperty, null); e.Opacity = 1; });
        }

        public static void Disappear(UIElement e, Action done, double to = 0.95)
        {
            if (e == null) { if (done != null) done(); return; }
            var s = e.RenderTransform as ScaleTransform;
            if (s == null || s.IsFrozen) { s = new ScaleTransform(1, 1); e.RenderTransform = s; }
            var t = TimeSpan.FromMilliseconds(140);
            var ease = new CubicEase { EasingMode = EasingMode.EaseIn };
            s.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(to, t) { EasingFunction = ease });
            s.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(to, t) { EasingFunction = ease });
            var fade = new DoubleAnimation(0, t);
            if (done != null) fade.Completed += delegate { done(); };
            e.BeginAnimation(UIElement.OpacityProperty, fade);
        }
    }
}
