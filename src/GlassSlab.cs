using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace OpenDock
{
    // A floating rectangle of Liquid Glass you can drag anywhere on screen: it hovers over its own shadow, bobbing very
    // gently, lifts when you pick it up and settles when you let go. It bends whatever is behind it, live, through the
    // same lens as the Dock. (Settings > Desktop & Dock > "Show a floating Liquid Glass rectangle".)
    static class GlassSlabHost
    {
        static GlassSlab slab;

        public static void Start() { Settings.Changed += Apply; Apply(); }

        static void Apply()
        {
            try
            {
                if (Settings.GlassSlab) { if (slab == null) { slab = new GlassSlab(); slab.Show(); } }
                else if (slab != null) { var s = slab; slab = null; s.Close(); }
            }
            catch (Exception ex) { App.Log(ex); }
        }
    }

    class GlassSlab : Window
    {
        const double W = 360, H = 220, Pad = 70, Radius = 44, Float = 3.5;
        readonly GlassTile tile = new GlassTile(new Rect(0, 0, W, H), Radius) { Interactive = false };
        readonly TranslateTransform lift = new TranslateTransform(), bob = new TranslateTransform();
        readonly DispatcherTimer watch = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        bool live, capturing, dragging, light;
        long sum;
        Point grab;   // where the pointer took hold, inside the window (DIPs)

        public GlassSlab()
        {
            WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = null;   // (nothing behind the glass blocks clicks)
            ShowInTaskbar = false; Topmost = true; ResizeMode = ResizeMode.NoResize; ShowActivated = false;
            Width = W + 2 * Pad; Height = H + 2 * Pad;
            Title = "GlassDock Glass";
            Palette(false);

            // the shadow it floats above: still, a little smaller than the glass and lower, so it peeks out underneath
            var shadow = new Image { Source = ShadowPicture(), Stretch = Stretch.None, IsHitTestVisible = false, Margin = new Thickness(0, 46, 0, 0), Opacity = 0.42 };
            var floater = new Grid { Width = W, Height = H, RenderTransformOrigin = new Point(0.5, 0.5) };
            var group = new TransformGroup(); group.Children.Add(lift); group.Children.Add(bob);
            floater.RenderTransform = group;
            floater.Children.Add(tile);
            tile.Cursor = Cursors.SizeAll;
            var root = new Grid();
            root.Children.Add(shadow); root.Children.Add(floater);
            Content = root;

            // hovering: up and down a few points, slowly, at 30 frames a second (a still window costs nothing)
            var sway = new DoubleAnimation(-Float, Float, TimeSpan.FromSeconds(2.4)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } };
            Timeline.SetDesiredFrameRate(sway, 30);
            bob.BeginAnimation(TranslateTransform.YProperty, sway);

            tile.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e) { PickUp(); e.Handled = true; };
            tile.MouseMove += delegate { if (dragging) DragTo(); };
            tile.MouseLeftButtonUp += delegate { PutDown(); };
            tile.LostMouseCapture += delegate { PutDown(); };

            SourceInitialized += delegate
            {
                var h = new WindowInteropHelper(this).Handle;
                Native.MakeToolWindow(h, false);
                live = Glass.Exclude(h);
                Place();
            };
            Loaded += delegate { Refresh(); watch.Start(); };
            LocationChanged += delegate { if (IsLoaded) Refresh(); };
            watch.Tick += delegate { Refresh(); };
            Closed += delegate { watch.Stop(); Theme.Changed -= Again; Settings.Changed -= Again; Wallpaper.Changed -= Again; };
            Theme.Changed += Again; Settings.Changed += Again; Wallpaper.Changed += Again;
        }

        // The shadow is drawn once and blurred once, then it's only a picture: a live blur effect on a window that is
        // animating (the hovering) is redone in software every frame, which costs a great deal.
        static BitmapSource ShadowPicture()
        {
            double w = W * 0.86, h = H * 0.8; const int m = 48;
            int pw = (int)w + 2 * m, ph = (int)h + 2 * m;
            var dv = new DrawingVisual();
            using (var dc = dv.RenderOpen()) dc.DrawRoundedRectangle(Brushes.Black, null, new Rect(m, m, w, h), Radius, Radius);
            var rtb = new RenderTargetBitmap(pw, ph, 96, 96, PixelFormats.Pbgra32);
            rtb.Render(dv);
            var px = new byte[pw * ph * 4]; rtb.CopyPixels(px, pw * 4, 0);
            Icons.BoxBlur(px, pw, ph, 14, 3);
            var pic = BitmapSource.Create(pw, ph, 96, 96, PixelFormats.Pbgra32, null, px, pw * 4);
            pic.Freeze();
            return pic;
        }

        void Again() { Dispatcher.BeginInvoke(new Action(() => { sum = 0; var h = new WindowInteropHelper(this).Handle; if (h != IntPtr.Zero) live = Glass.Exclude(h); Refresh(); })); }

        void Place()
        {
            var screen = DisplayLayout.Dip(DisplayLayout.Selected.Bounds);
            double x = Settings.GlassSlabX, y = Settings.GlassSlabY;
            if (x < -5000 || y < -5000) { x = screen.Left + (screen.Width - Width) / 2; y = screen.Top + (screen.Height - Height) / 2 - 60; }
            var all = new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop, SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
            Left = Math.Max(all.Left - Pad, Math.Min(all.Right - Width + Pad, x));
            Top = Math.Max(all.Top - Pad, Math.Min(all.Bottom - Height + Pad, y));
        }

        // Picked up: it rises and swells a little (the library's spring); put down, it settles back.
        void PickUp()
        {
            if (dragging) return;
            dragging = true;
            Native.POINT p; Native.GetCursorPos(out p);
            grab = new Point(p.X / App.Dpi - Left, p.Y / App.Dpi - Top);
            tile.CaptureMouse();
            tile.ScaleTo(1.045, 600, true);
            lift.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(-14, TimeSpan.FromMilliseconds(600)) { EasingFunction = new Spring() });
        }

        void DragTo()
        {
            Native.POINT p; Native.GetCursorPos(out p);
            Left = p.X / App.Dpi - grab.X; Top = p.Y / App.Dpi - grab.Y;
        }

        void PutDown()
        {
            if (!dragging) return;
            dragging = false;
            tile.ReleaseMouseCapture();
            tile.ScaleTo(1, 600, true);
            lift.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(600)) { EasingFunction = new Spring() });
            Settings.GlassSlabX = (int)Math.Round(Left); Settings.GlassSlabY = (int)Math.Round(Top);
            Settings.Save();
        }

        // ---------- the glass ----------

        void Palette(bool bright)
        {
            light = bright;
            Resources["CcTint"] = Theme.Tint(bright ? "#26000000" : "#38000000");
            Resources["CcHover"] = Theme.B(bright ? "#0D000000" : "#14FFFFFF");
            Resources["CcRim"] = Rim(bright
                ? new[] { "#E6FFFFFF", "#66FFFFFF", "#0AFFFFFF", "#66FFFFFF", "#D9FFFFFF" }
                : new[] { "#B3FFFFFF", "#40FFFFFF", "#05FFFFFF", "#40FFFFFF", "#A6FFFFFF" });
            Resources["CcSheen"] = Sheen(bright ? new[] { "#33FFFFFF", "#0DFFFFFF", "#00FFFFFF" } : new[] { "#14FFFFFF", "#06FFFFFF", "#00FFFFFF" });
        }

        static Brush Rim(string[] colors)
        {
            var g = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 1) };
            double[] at = { 0, 0.22, 0.5, 0.78, 1 };
            for (int i = 0; i < colors.Length; i++) g.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString(colors[i]), at[i]));
            g.Freeze(); return g;
        }

        static Brush Sheen(string[] colors)
        {
            var g = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
            double[] at = { 0, 0.4, 1 };
            for (int i = 0; i < colors.Length; i++) g.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString(colors[i]), at[i]));
            g.Freeze(); return g;
        }

        // What's behind it is captured (off the UI thread, and only when it changed), bent at the rim by the lens, and shown
        // under a light tint. While it is being dragged this runs as often as the pointer moves, never more than one at a time.
        void Refresh()
        {
            if (capturing || !IsVisible) return;
            double d = App.Dpi;
            if (!live || Glass.Lifted)
            {
                tile.Glass = Glass.WallpaperPane((Brush)Resources["CcTint"], new Rect(Left + Pad, Top + Pad, W, H));
                tile.Paint(light);
                return;
            }
            int x = (int)Math.Round((Left + Pad) * d), y = (int)Math.Round((Top + Pad) * d), w = (int)Math.Round(W * d), h = (int)Math.Round(H * d);
            const int scale = 2;   // half resolution: crisp enough to see it bend
            long seen = sum;
            capturing = true;
            Task.Run(() =>
            {
                long s = seen;
                var shot = Glass.Behind(x, y, w, h, 1, ref s, scale);
                byte[] px = null; int pw = 0, ph = 0;
                if (shot != null) { pw = shot.PixelWidth; ph = shot.PixelHeight; px = new byte[pw * ph * 4]; shot.CopyPixels(px, pw * 4, 0); }
                return new { px, pw, ph, s };
            }).ContinueWith(t =>
            {
                capturing = false;
                if (t.IsFaulted || t.Result.px == null) return;
                sum = t.Result.s;
                bool bright = GlassPanel.Bright(t.Result.px);
                if (bright != light) Palette(bright);
                tile.Glass = GlassPanel.TileGlass(t.Result.px, t.Result.pw, t.Result.ph, new Rect(0, 0, W, H), Radius, d / scale, (Brush)Resources["CcTint"]);
                tile.Paint(light);
            }, TaskScheduler.FromCurrentSynchronizationContext());
        }
    }
}
