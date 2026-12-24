using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Shell;
using System.Windows.Threading;
using VB = Microsoft.VisualBasic.FileIO;

namespace OpenDock
{
    // Borderless window with macOS traffic lights; Windows 11 still supplies rounded corners, shadow and snapping.
    class MacWindow : Window
    {
        protected readonly Grid Layout = new Grid();
        readonly List<Ellipse> lights = new List<Ellipse>();
        readonly List<TextBlock> marks = new List<TextBlock>();
        static readonly string[] On = { "#FF5F57", "#FEBC2E", "#28C840" }, Rim = { "#E2463F", "#E1A116", "#14AE2C" };

        protected bool Dragging;   // a drag out of this window is in progress

        public MacWindow() : this(true) { }

        public MacWindow(bool glass)
        {
            WindowChrome.SetWindowChrome(this, new WindowChrome { CaptionHeight = 52, ResizeBorderThickness = new Thickness(6), GlassFrameThickness = new Thickness(0, 0, 0, 1), CornerRadius = new CornerRadius(0), UseAeroCaptionButtons = false });
            FontFamily = Theme.Font;
            SetResourceReference(BackgroundProperty, "WinBg");
            if (glass) Glass.Attach(this, "WinGlass");
            Loaded += delegate { App.QueueRefresh(); };
            Closed += delegate { App.QueueRefresh(); };
            Content = Layout;
            SourceInitialized += delegate
            {
                var h = new WindowInteropHelper(this).Handle;
                int round = 2; Native.DwmSetWindowAttribute(h, 33, ref round, 4);
                int dark = Theme.Dark ? 1 : 0; Native.DwmSetWindowAttribute(h, 20, ref dark, 4);
            };
            // macOS-sized corners on small windows (Windows 11 gives every window 8 px)
            SizeChanged += delegate { Round(); };
            StateChanged += delegate { Round(); };
            Settings.Changed += Round;
            Closed += delegate { Settings.Changed -= Round; };
            StateChanged += delegate { ChromeBody.Margin = WindowState == WindowState.Maximized ? new Thickness(7) : new Thickness(0); App.QueueRefresh(); };
            Activated += delegate { Paint(true); };
            Deactivated += delegate { Paint(false); };
            // OpenDock's own switch only: many PCs have Windows' animation effects off, which would leave it never playing
            SourceInitialized += delegate { if (Settings.OpenAnimation && WindowState == WindowState.Normal) zooming = Cloak(true); };
            ContentRendered += delegate { if (zooming) ZoomOpen(); };
            SourceInitialized += delegate
            {
                var h = new WindowInteropHelper(this).Handle;
                int off = 1; Native.DwmSetWindowAttribute(h, 3 /* DWMWA_TRANSITIONS_FORCEDISABLED */, ref off, 4);   // our effects replace Windows'
                HwndSource.FromHwnd(h).AddHook(WindowHook);
            };
            Closing += (s, e) => { if (!e.Cancel) CloseEffect(false); };
            Closed += delegate { CloseEffect(true); };
        }

        // Every window that isn't maximized gets the chosen corner. The window is clipped to a rounded region of the chosen radius (Settings > Desktop & Dock).
        string roundKey = ""; int roundTries;

        static void DwmOutline(IntPtr h, bool custom)
        {
            int round = custom ? 1 /* DWMWCP_DONOTROUND */ : 2 /* DWMWCP_ROUND */; Native.DwmSetWindowAttribute(h, 33, ref round, 4);
            int border = custom ? unchecked((int)0xFFFFFFFE) /* DWMWA_COLOR_NONE */ : unchecked((int)0xFFFFFFFF) /* DWMWA_COLOR_DEFAULT */; Native.DwmSetWindowAttribute(h, 34, ref border, 4);
        }
        public void Round()
        {
            try
            {
                var h = new WindowInteropHelper(this).Handle;
                if (h == IntPtr.Zero) return;
                int radius = Math.Max(8, Math.Min(40, Settings.WindowCorner));
                var work = DisplayLayout.ActiveWorkArea;
                bool small = WindowState == WindowState.Normal;   // every window that isn't maximized
                if (radius <= 8 || !small) { if (roundKey != "") { roundKey = ""; Native.SetWindowRgn(h, IntPtr.Zero, true); DwmOutline(h, false); } return; }
                Native.RECT wr, fr;
                if (!Native.GetWindowRect(h, out wr)) return;
                if (Native.DwmGetWindowAttribute(h, 9, out fr, 16) != 0) fr = wr;
                double k = App.Dpi;
                int d = (int)Math.Round(2 * radius * k);
                // only when something changed: setting a region sends the window a resize message of its own
                string key = (wr.Right - wr.Left) + "x" + (wr.Bottom - wr.Top) + "/" + (fr.Left - wr.Left) + "," + (fr.Top - wr.Top) + "/" + d;
                if (key == roundKey)
                {
                    // WPF can drop the shape without the size changing (a theme change): then it's put back, unless it keeps happening
                    if (WindowCorners.HasOurShape(h, fr.Right - fr.Left, fr.Bottom - fr.Top)) { roundTries = 0; return; }
                    if (++roundTries > 5) return;
                }
                else roundTries = 0;
                roundKey = key;
                DwmOutline(h, true);   // Windows' own 8 px rounding and outline would show as a fringe outside the new curve
                var rgn = CornerShape.Region(fr.Left - wr.Left, fr.Top - wr.Top, fr.Right - wr.Left, fr.Bottom - wr.Top, d / 2.0, 0.5);
                if (rgn != IntPtr.Zero && Native.SetWindowRgn(h, rgn, true) == 0) Native.DeleteObject(rgn);
            }
            catch (Exception ex) { App.Log(ex); }
        }

        bool zooming, minimized;
        BitmapSource closingShot; Rect closingFrame;

        // Closing: a picture taken as it closes sinks back and fades where the window was.
        void CloseEffect(bool closed)
        {
            if (!closed) { closingShot = Settings.CloseAnimation && IsVisible && WindowState == WindowState.Normal && !WindowFx.Busy ? WindowFx.Snapshot(this) : null; closingFrame = WindowFx.Frame(this); return; }
            if (closingShot != null) WindowFx.Close(closingShot, closingFrame);
            closingShot = null;
        }

        // Minimize / maximize from anywhere (the title bar, Win+Down, a double-click on the title) plays the macOS
        // effect; restoring from the Dock plays the Genie backwards.
        IntPtr WindowHook(IntPtr h, int msg, IntPtr w, IntPtr l, ref bool handled)
        {
            // WPF's window chrome resets the window's region on every move / resize; the corner goes back right after it
            if (msg == 0x0047 /* WM_WINDOWPOSCHANGED */ || msg == 0x0083 /* WM_NCCALCSIZE */) Dispatcher.BeginInvoke(new Action(Round), System.Windows.Threading.DispatcherPriority.Render);
            if (msg == 0x0112 /* WM_SYSCOMMAND */ && Settings.MinimizeAnimation)
            {
                int sc = (int)w.ToInt64() & 0xFFF0;
                if (sc == 0xF020 /* SC_MINIMIZE */) { handled = true; AnimatedMinimize(); }
                else if (sc == 0xF030 /* SC_MAXIMIZE */ || (sc == 0xF120 /* SC_RESTORE */ && WindowState == WindowState.Maximized)) { handled = true; AnimatedZoom(); }
            }
            else if (msg == 0x0005 /* WM_SIZE */)
            {
                int kind = (int)w.ToInt64();
                if (kind == 1 /* SIZE_MINIMIZED */) minimized = true;
                else if (minimized)
                {
                    minimized = false;
                    if (Settings.MinimizeAnimation && !WindowFx.Busy && Cloak(true)) Dispatcher.BeginInvoke(new Action(PlayRestore), DispatcherPriority.Loaded);
                }
            }
            return IntPtr.Zero;
        }

        Rect IconTarget()
        {
            var h = new WindowInteropHelper(this).Handle;
            var frame = WindowFx.Frame(this);
            var center = new Point(frame.Left + frame.Width / 2, frame.Top + frame.Height / 2);
            var dock = App.Docks.FirstOrDefault(d => d.MonitorBounds.Contains(center)) ?? App.Dock;
            var r = dock == null ? null : dock.IconRect(h, this is FinderWindow);
            if (r.HasValue) return r.Value;
            var screen = dock != null ? dock.MonitorBounds : DisplayLayout.Bounds;   // a hidden Dock: its middle, at the bottom
            return new Rect(screen.Left + screen.Width / 2 - 24, screen.Bottom - 56, 48, 48);
        }

        public void AnimatedMinimize()
        {
            if (WindowState == WindowState.Minimized) return;
            if (!Settings.MinimizeAnimation || WindowFx.Busy || !IsVisible) { WindowState = WindowState.Minimized; return; }
            var shot = WindowFx.Snapshot(this);
            var from = WindowFx.Frame(this);
            var icon = IconTarget();
            // The real window stays put until the effect's first frame covers it: no blink.
            WindowFx.Minimize(shot, from, icon, false, Settings.MinimizeEffect == 0, () => { Cloak(true); WindowState = WindowState.Minimized; }, () => Cloak(false));
        }

        void PlayRestore()
        {
            UpdateLayout();
            WindowFx.Minimize(WindowFx.Snapshot(this), WindowFx.Frame(this), IconTarget(), true, Settings.MinimizeEffect == 0, null, () => Cloak(false));
        }

        public void AnimatedZoom()
        {
            var target = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
            if (!Settings.MinimizeAnimation || WindowFx.Busy || !IsVisible) { WindowState = target; return; }
            var shot = WindowFx.Snapshot(this);
            var from = WindowFx.Frame(this);
            Cloak(true);
            WindowState = target;
            Dispatcher.BeginInvoke(new Action(() => { UpdateLayout(); WindowFx.Zoom(shot, from, WindowFx.Frame(this), () => Cloak(false)); }), DispatcherPriority.Loaded);
        }

        // Cloaked: Windows keeps drawing the window but doesn't show it.
        bool Cloak(bool on)
        {
            int v = on ? 1 : 0;
            return Native.DwmSetWindowAttribute(new WindowInteropHelper(this).Handle, 13 /* DWMWA_CLOAK */, ref v, 4) == 0;
        }

        // macOS-style opening: the window grows out of a slightly smaller, see-through copy of itself, with a touch
        // of overshoot. The real window stays cloaked while a snapshot of it plays the animation, then takes over.
        void ZoomOpen()
        {
            zooming = false;
            if (ActualWidth < 1 || ActualHeight < 1 || WindowFx.Busy) { Cloak(false); return; }
            WindowFx.Open(WindowFx.Snapshot(this), WindowFx.Frame(this), () => Cloak(false));
        }

        // macOS 27's window buttons are drops of Liquid Glass: a glossy bead with a highlight on top. Pressed, a
        // bead squishes; dragged, it stretches after the pointer like a drop on a rubber band; let go, it springs
        // back with a wobble. Releasing over it still clicks it.
        WindowLights ownLights;   // the macOS 27 buttons (null: the beads below)
        protected FrameworkElement TrafficLights()
        {
            if (WindowLights.On)
            {
                var own = ownLights = new WindowLights(WindowLights.Diameter, new[] { 0, 1, 2 }) { Margin = new Thickness(19, 19, 0, 0), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
                WindowChrome.SetIsHitTestVisibleInChrome(own, true);
                own.Press += which => { if (which == 0) CloseFromChrome(); else if (which == 1) MinimizeFromChrome(); else ZoomFromChrome(); };
                own.Tiles += () => TileMenu(own);
                own.Finger += () => GrowLights(own, true);
                own.RenderTransform = lightsScale; own.RenderTransformOrigin = new Point(0, 0);
                own.PreviewTouchDown += delegate { GrowLights(own, true); };
                own.TouchUp += delegate { lightsShrink.Stop(); lightsShrink.Start(); };
                own.TouchLeave += delegate { lightsShrink.Stop(); lightsShrink.Start(); };
                lightsShrink.Tick += delegate { lightsShrink.Stop(); GrowLights(own, false); };
                Action again = () => Paint(lightsActive);
                StateChanged += delegate { again(); };
                Theme.Changed += again;
                Closed += delegate { Theme.Changed -= again; };
                Paint(true);
                lightsRow = own; StartLightsProximity();
                return own;
            }
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(19, 19, 0, 0), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Background = Brushes.Transparent };
            WindowChrome.SetIsHitTestVisibleInChrome(row, true);
            string[] glyphs = { "×", "−", "+" };
            Action[] acts = { CloseFromChrome, MinimizeFromChrome, ZoomFromChrome };
            for (int i = 0; i < 3; i++)
            {
                var act = acts[i];
                var e = new Ellipse { Width = 13, Height = 13, StrokeThickness = 0.7 };
                // the classic Mac button: a flat colour with a thin darker rim and just a breath of light at the top (no glossy shine)
                var shine = new Ellipse { Width = 9, Height = 5, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 0.8, 0, 0), IsHitTestVisible = false,
                    Fill = new LinearGradientBrush(Color.FromArgb(0, 255, 255, 255), Color.FromArgb(0, 255, 255, 255), 90) };   // (no shine: a reflection)
                var edge = new Ellipse { Width = 13, Height = 13, StrokeThickness = 0.5, IsHitTestVisible = false,
                    Stroke = new LinearGradientBrush(Color.FromArgb(0x00, 255, 255, 255), Color.FromArgb(0x00, 255, 255, 255), 90) };
                var t = new TextBlock { Text = glyphs[i], FontSize = 10, FontWeight = FontWeights.Normal, Foreground = new SolidColorBrush(Color.FromArgb(135, 60, 20, 0)), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, -2, 0, 0), Opacity = 0, IsHitTestVisible = false };
                var squash = new ScaleTransform(1, 1); var move = new TranslateTransform();
                var g = new Grid { Width = 13, Height = 13, Margin = new Thickness(0, 0, 8, 0), Background = Brushes.Transparent, RenderTransformOrigin = new Point(0.5, 0.5) };
                var tg = new TransformGroup(); tg.Children.Add(squash); tg.Children.Add(move); g.RenderTransform = tg;
                g.Children.Add(e); g.Children.Add(edge); g.Children.Add(shine); g.Children.Add(t);
                bool pressed = false;
                var holdGreen = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(550) };
                if (i == 2) holdGreen.Tick += delegate
                {
                    // held down (finger or mouse): Move & Resize instead of a click
                    holdGreen.Stop();
                    if (!pressed) return;
                    pressed = false; g.ReleaseMouseCapture();
                    Bead(squash, move, 1, 1, 0, 0, 620, true);
                    TileMenu(g);
                };
                g.MouseLeftButtonDown += (s, a) =>
                {
                    pressed = true; g.CaptureMouse(); a.Handled = true;
                    Bead(squash, move, 0.84, 0.84, 0, 0, 90, false);
                    if (a.StylusDevice != null) GrowLights(row, true);   // a finger or pen: big lights, as on a Mac's touchscreen
                    if (i == 2) holdGreen.Start();
                };
                g.MouseMove += (s, a) =>
                {
                    if (!pressed) return;
                    var p = a.GetPosition(g); double dx = p.X - 6.5, dy = p.Y - 6.5, len = Math.Sqrt(dx * dx + dy * dy);
                    if (len < 0.01) return;
                    double pull = len / (1 + len / 14) * 0.55;   // rubber band: follows, then resists
                    double ox = dx / len * pull, oy = dy / len * pull;
                    Bead(squash, move, 0.88 + Math.Abs(ox) / 14, 0.88 + Math.Abs(oy) / 14, ox, oy, 0, false);
                };
                g.MouseLeftButtonUp += (s, a) =>
                {
                    holdGreen.Stop();
                    if (!pressed) return;
                    pressed = false; g.ReleaseMouseCapture();
                    var p = a.GetPosition(g);
                    Bead(squash, move, 1, 1, 0, 0, 620, true);
                    if (p.X > -4 && p.Y > -4 && p.X < 17 && p.Y < 17) act();
                };
                g.LostMouseCapture += delegate { if (pressed) { pressed = false; Bead(squash, move, 1, 1, 0, 0, 620, true); } };
                if (i == 2)
                {
                    // Resting on the green button offers macOS 15's tile layouts.
                    var wait = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(650) };
                    wait.Tick += delegate { wait.Stop(); if (g.IsMouseOver && !pressed) TileMenu(g); };
                    g.MouseEnter += delegate { wait.Start(); };
                    g.MouseLeave += delegate { wait.Stop(); };
                    g.PreviewMouseLeftButtonDown += delegate { wait.Stop(); };
                }
                lights.Add(e); marks.Add(t);
                row.Children.Add(g);
            }
            row.MouseEnter += delegate { foreach (var m in marks) m.Opacity = 1; };
            row.MouseLeave += delegate { if (!lightsGrown) foreach (var m in marks) m.Opacity = 0; };
            // touch: grow on the first touch, shrink a moment after the last finger lifts
            row.RenderTransform = lightsScale; row.RenderTransformOrigin = new Point(0, 0);
            row.PreviewTouchDown += delegate { GrowLights(row, true); };
            row.TouchUp += delegate { lightsShrink.Stop(); lightsShrink.Start(); };
            row.TouchLeave += delegate { lightsShrink.Stop(); lightsShrink.Start(); };
            lightsShrink.Tick += delegate { lightsShrink.Stop(); GrowLights(row, false); };
            Paint(true);
            lightsRow = row; StartLightsProximity();
            return row;
        }

        // Under a fingertip the lights swell (with their symbols showing) and spring back after it lifts.
        readonly ScaleTransform lightsScale = new ScaleTransform(1, 1);
        readonly DispatcherTimer lightsShrink = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1600) };
        bool lightsGrown;
        void GrowLights(FrameworkElement row, bool on)
        {
            if (on) lightsShrink.Stop();
            if (lightsGrown == on) return;
            lightsGrown = on;
            if (ownLights != null) Paint(lightsActive);
            foreach (var m in marks) m.Opacity = on || row.IsMouseOver ? 1 : 0;
            var a = new System.Windows.Media.Animation.DoubleAnimation(on ? 1.75 : 1, TimeSpan.FromMilliseconds(600)) { EasingFunction = new Spring() };
            lightsScale.BeginAnimation(ScaleTransform.ScaleXProperty, a);
            lightsScale.BeginAnimation(ScaleTransform.ScaleYProperty, a);
        }

        // Move & Resize: the finger-sized layout panel, under the green light.
        void TileMenu(FrameworkElement green)
        {
            var owner = Window.GetWindow(green) ?? this;
            var h = new WindowInteropHelper(owner).Handle;
            var p = ownLights != null ? ownLights.UnderGreen() : green.PointToScreen(new Point(0, green.ActualHeight));
            double k = VisualTreeHelper.GetDpi(green).DpiScaleX;
            TileChooser.Show(h, new Point(p.X / k, p.Y / k));
            if (lightsGrown) lightsShrink.Start();
        }

        // A tiny screen with the spot a layout fills.
        internal static FrameworkElement Diagram(Tiling.Spot s)
        {
            var c = new Grid { Width = 20, Height = 14 };
            var frame = new Border { CornerRadius = new CornerRadius(2.5), BorderThickness = new Thickness(1.1) };
            frame.SetResourceReference(Border.BorderBrushProperty, "MenuFg");
            c.Children.Add(frame);
            if (s == Tiling.Spot.Restore) return c;
            var r = Tiling.Area(new Rect(0, 0, 20, 14), s, 2.2, new Size(10, 7));
            var fill = new Border { CornerRadius = new CornerRadius(1), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(r.Left, r.Top, 0, 0), Width = r.Width, Height = r.Height };
            fill.SetResourceReference(Border.BackgroundProperty, "MenuFg");
            c.Children.Add(fill);
            return c;
        }

        static void Bead(ScaleTransform s, TranslateTransform m, double sx, double sy, double x, double y, int ms, bool spring)
        {
            if (ms == 0)
            {
                s.BeginAnimation(ScaleTransform.ScaleXProperty, null); s.BeginAnimation(ScaleTransform.ScaleYProperty, null);
                m.BeginAnimation(TranslateTransform.XProperty, null); m.BeginAnimation(TranslateTransform.YProperty, null);
                s.ScaleX = sx; s.ScaleY = sy; m.X = x; m.Y = y;
                return;
            }
            IEasingFunction ease = spring ? (IEasingFunction)new ElasticEase { Oscillations = 2, Springiness = 4, EasingMode = EasingMode.EaseOut } : new CubicEase { EasingMode = EasingMode.EaseOut };
            var time = TimeSpan.FromMilliseconds(ms);
            s.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(sx, time) { EasingFunction = ease });
            s.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(sy, time) { EasingFunction = ease });
            m.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(x, time) { EasingFunction = ease });
            m.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(y, time) { EasingFunction = ease });
        }

        protected virtual void CloseFromChrome() { Close(); }
        protected virtual FrameworkElement ChromeBody { get { return Layout; } }
        protected virtual void MinimizeFromChrome() { AnimatedMinimize(); }
        protected virtual void ZoomFromChrome() { AnimatedZoom(); }

        // The colours fade in when the pointer comes near: the beads light up one after another.
        bool lightsActive = true, lightsNear; int lightsLit; Native.POINT lightsCur;
        FrameworkElement lightsRow; DispatcherTimer lightsProx, lightsStep;

        void StartLightsProximity()
        {
            if (lightsProx != null) return;
            lightsProx = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(50) };
            lightsProx.Tick += delegate { LightsProximity(); };
            lightsStep = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(55) };
            lightsStep.Tick += delegate
            {
                if (lightsLit >= 3 || !lightsNear) { lightsStep.Stop(); return; }
                lightsLit++; Paint(lightsActive);
                if (lightsLit >= 3) lightsStep.Stop();
            };
            lightsProx.Start();
            Closed += delegate { lightsProx.Stop(); lightsStep.Stop(); };
        }

        void LightsProximity()
        {
            if (lightsRow == null || !IsVisible || WindowState == WindowState.Minimized || !lightsRow.IsVisible) { if (lightsNear) LightsLeave(); return; }
            Native.POINT p; if (!Native.GetCursorPos(out p)) return;
            if (p.X == lightsCur.X && p.Y == lightsCur.Y) return;
            lightsCur = p;
            var tl = lightsRow.PointToScreen(new Point(0, 0));
            double k = VisualTreeHelper.GetDpi(lightsRow).DpiScaleX, pad = 34 * k;
            bool near = p.X >= tl.X - pad && p.X <= tl.X + lightsRow.ActualWidth * k + pad && p.Y >= tl.Y - pad && p.Y <= tl.Y + lightsRow.ActualHeight * k + pad;
            if (near)   // not through another window sitting over this one
            {
                var mine = new WindowInteropHelper(Window.GetWindow(lightsRow) ?? this).Handle;
                if (Native.GetAncestor(Native.WindowFromPoint(p), 2) != mine) near = false;
            }
            if (near && !lightsNear) { lightsNear = true; lightsLit = 0; lightsStep.Stop(); lightsStep.Start(); }
            else if (!near && lightsNear) LightsLeave();
        }

        void LightsLeave() { lightsNear = false; lightsLit = 0; if (lightsStep != null) lightsStep.Stop(); Paint(lightsActive); }

        // Colours change smoothly: a bead's gradient and rim fade from grey to its colour (and back), not switch.
        internal static void FadeTo(GradientStop stop, Color to, bool animate)
        {
            if (animate) stop.BeginAnimation(GradientStop.ColorProperty, new ColorAnimation(to, TimeSpan.FromMilliseconds(320)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
            else { stop.BeginAnimation(GradientStop.ColorProperty, null); stop.Color = to; }
        }

        internal static void FadeTo(SolidColorBrush brush, Color to, bool animate)
        {
            if (animate) brush.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation(to, TimeSpan.FromMilliseconds(320)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
            else { brush.BeginAnimation(SolidColorBrush.ColorProperty, null); brush.Color = to; }
        }

        void Paint(bool active)
        {
            lightsActive = active;
            if (ownLights != null) ownLights.Show(active, Theme.Dark, lightsGrown, WindowState == WindowState.Maximized, lightsLit);
            for (int i = 0; i < lights.Count; i++)
            {
                // Glass bead: brighter at the top where the light comes through, deeper at the bottom.
                bool colored = active || i < lightsLit;
                var c = (Color)ColorConverter.ConvertFromString(colored ? On[i] : Theme.Dark ? "#4A4A4D" : "#D5D5D7");
                var top = Color.FromRgb((byte)(c.R + (255 - c.R) * 0.2), (byte)(c.G + (255 - c.G) * 0.2), (byte)(c.B + (255 - c.B) * 0.2));
                var bottom = Color.FromRgb((byte)(c.R * 0.9), (byte)(c.G * 0.9), (byte)(c.B * 0.9));
                var rim = (Color)ColorConverter.ConvertFromString(colored ? Rim[i] : Theme.Dark ? "#5A5A5D" : "#C5C5C7"); rim = Color.FromArgb(0xB0, rim.R, rim.G, rim.B);   // a soft rim, not a line
                var fill = lights[i].Fill as LinearGradientBrush;
                if (fill == null || fill.GradientStops.Count != 3)
                {
                    lights[i].Fill = new LinearGradientBrush(new GradientStopCollection { new GradientStop(top, 0), new GradientStop(c, 0.55), new GradientStop(bottom, 1) }, new Point(0, 0), new Point(0, 1));
                    lights[i].Stroke = new SolidColorBrush(rim);
                    continue;
                }
                bool animate = IsLoaded;
                FadeTo(fill.GradientStops[0], top, animate); FadeTo(fill.GradientStops[1], c, animate); FadeTo(fill.GradientStops[2], bottom, animate);
                var stroke = lights[i].Stroke as SolidColorBrush;
                if (stroke == null || stroke.IsFrozen) lights[i].Stroke = new SolidColorBrush(rim); else FadeTo(stroke, rim, animate);
            }
        }

        protected static TextBlock Text(string s, double size, string brush, FontWeight? w = null)
        {
            var t = new TextBlock { Text = s, FontSize = size, VerticalAlignment = VerticalAlignment.Center, FontWeight = w ?? FontWeights.Normal };
            t.SetResourceReference(TextBlock.ForegroundProperty, brush);
            return t;
        }
    }

    class SideEntry { public string Name { get; set; } public string Glyph { get; set; } public string Path; public bool IsHeader { get; set; } public Brush Dot { get; set; } public bool HasDot { get { return Dot != null; } } }

    partial class FinderWindow : MacWindow
    {
        const string AppsLocation = "::apps";
        public const string TrashPath = "::trash";   // the Trash, as a Finder location (see TrashLocation)
        readonly ListBox side = new ListBox();
        readonly ListView files = new ListView();
        readonly Button viewButton, listButton;
        readonly StackPanel crumbs = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        Border location;
        Action foldersChanged;
        bool listView;
        readonly ObservableCollection<Entry> entries = new ObservableCollection<Entry>();
        readonly TextBlock title = Text("", 15, "Fg", FontWeights.Bold), status = Text("", 11, "FgDim");
        readonly TextBox filter = new TextBox();
        readonly Button back, forward;
        readonly Stack<string> history = new Stack<string>(), future = new Stack<string>();
        List<Entry> all = new List<Entry>();
        FileSystemWatcher watcher;
        DispatcherTimer reloadSoon;
        readonly TextBox address = new TextBox();
        Action appsChanged;
        string path, selectAfterLoad, loadedPath;
        List<string> restoreSelection=new List<string>();
        bool paneClosed;
        Point? dragFrom;
        int loadId;

        [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)] static extern int StrCmpLogicalW(string a, string b);
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern bool SHObjectProperties(IntPtr h, int type, string name, string page);

        public FinderWindow(string start, string select = null, FinderWindow workspaceHost = null)
        {
            host=workspaceHost; Layout.PreviewMouseDown+=delegate { PaneFocused(); }; Layout.GotKeyboardFocus+=delegate { PaneFocused(); };
            Width = 1000; Height = 640; MinWidth = 560; MinHeight = 340;
            int n = App.Finders.Count;
            WindowStartupLocation = WindowStartupLocation.Manual;
            var area = DisplayLayout.ActiveWorkArea;
            Width = Math.Min(Width, area.Width); Height = Math.Min(Height, area.Height);
            var origin = DisplayLayout.Clamp(new Point(area.Left + (area.Width - Width) / 2 + n * 28, area.Top + (area.Height - Height) / 2 + n * 28), new Size(Width, Height), area);
            Left = origin.X; Top = origin.Y;

            Layout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(224) });
            Layout.ColumnDefinitions.Add(new ColumnDefinition());

            // sidebar: macOS 27's edge-to-edge glass column -- flush with the window's top, left and bottom edges (the
            // window's own rounded corners round it), a hairline where the content begins, the traffic lights inside it
            var sideHolder = new Grid();
            var sideShadow = new Border { Visibility = Visibility.Collapsed };   // (macOS 26's floating pane cast a shadow; an edge-to-edge one doesn't)
            sideShadow.SetResourceReference(Border.BackgroundProperty, "SidePane");
            var sideBg = new Border { BorderThickness = new Thickness(0, 0, 1, 0) };
            sideBg.SetResourceReference(Border.BackgroundProperty, "SidePane");
            sideBg.SetResourceReference(Border.BorderBrushProperty, "SidePaneEdge");
            var sideGrid = new Grid();
            sideGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(44) });
            sideGrid.RowDefinitions.Add(new RowDefinition());
            sideGrid.Children.Add(TrafficLights());
            side.ItemTemplate = (DataTemplate)Application.Current.Resources["SideRow"];
            side.ItemContainerStyle = (Style)Application.Current.Resources["Bare"];
            side.Background = Brushes.Transparent; side.BorderThickness = new Thickness(0);
            ScrollViewer.SetHorizontalScrollBarVisibility(side, ScrollBarVisibility.Disabled);
            ScrollViewer.SetVerticalScrollBarVisibility(side, ScrollBarVisibility.Hidden);   // macOS: scrolls, no bar
            side.ItemsSource = Sidebar();
            side.SelectionChanged += delegate
            {
                var s = side.SelectedItem as SideEntry;
                if (s == null || s.IsHeader) return;
                if (s.Path != path) Go(s.Path);
            };
            Grid.SetRow(side, 1);
            sideGrid.Children.Add(side);
            sideBg.Child = sideGrid;
            sideHolder.Children.Add(sideShadow); sideHolder.Children.Add(sideBg);
            Layout.Children.Add(sideHolder);

            // toolbar + content
            var main = new Grid();
            Grid.SetColumn(main, 1);
            main.RowDefinitions.Add(new RowDefinition { Height = new GridLength(58) });
            main.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            main.RowDefinitions.Add(new RowDefinition());
            main.RowDefinitions.Add(new RowDefinition { Height = new GridLength(30) });
            // the toolbar: glass capsules floating over the window, as in macOS 26
            var toolbar = new DockPanel { LastChildFill = true, Margin = new Thickness(6, 10, 12, 0), VerticalAlignment = VerticalAlignment.Top };
            back = Tool("", () => Back());
            forward = Tool("", () => Forward());
            toolbar.Children.Add(Capsule(back, forward));
            title.Margin = new Thickness(12, 0, 0, 0);
            title.FontSize = 16; title.VerticalAlignment = VerticalAlignment.Center;
            title.TextTrimming = TextTrimming.CharacterEllipsis;
            // search: a round button (macOS 26) that opens into a field when clicked or on Ctrl+F, and closes when empty
            searchBox = new Border { Width = 36, Height = 36, CornerRadius = new CornerRadius(18), Padding = new Thickness(11, 0, 10, 0), BorderThickness = new Thickness(1), Margin = new Thickness(8, 0, 0, 0), Cursor = Cursors.Hand };
            searchBox.SetResourceReference(Border.BackgroundProperty, "Capsule");
            searchBox.SetResourceReference(Border.BorderBrushProperty, "CapsuleEdge");
            DockPanel.SetDock(searchBox, Dock.Right);
            var sg = new Grid();
            sg.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            sg.ColumnDefinitions.Add(new ColumnDefinition());
            var mag = Text("", 13, "FgDim"); mag.FontFamily = Theme.Glyphs; mag.Margin = new Thickness(0, 0, 7, 0); mag.VerticalAlignment = VerticalAlignment.Center;
            var ph = Text("Search", 13, "FgDim"); ph.IsHitTestVisible = false; ph.VerticalAlignment = VerticalAlignment.Center;
            filter.Background = Brushes.Transparent; filter.BorderThickness = new Thickness(0); filter.FontSize = 13; filter.VerticalContentAlignment = VerticalAlignment.Center;
            filter.SetResourceReference(ForegroundProperty, "Fg"); filter.SetResourceReference(TextBox.CaretBrushProperty, "Fg");
            filter.TextChanged += delegate { ph.Visibility = filter.Text.Length == 0 ? Visibility.Visible : Visibility.Hidden; ApplyFilter(); };
            Grid.SetColumn(ph, 1); Grid.SetColumn(filter, 1);
            sg.Children.Add(mag); sg.Children.Add(ph); sg.Children.Add(filter);
            searchBox.Child = sg;
            searchPh = ph;
            filter.Visibility = Visibility.Collapsed; ph.Visibility = Visibility.Collapsed;
            searchBox.MouseLeftButtonUp += delegate { OpenSearch(); };
            filter.LostKeyboardFocus += delegate { if (filter.Text.Length == 0) CloseSearch(); };
            filter.KeyDown += (s3, e3) => { if (e3.Key == Key.Escape) { filter.Text = ""; CloseSearch(); files.Focus(); e3.Handled = true; } };
            WindowChrome.SetIsHitTestVisibleInChrome(searchBox, true);
            toolbar.Children.Add(searchBox);
            // tags and more
            var tagButton = Tool("", () => TagMenu(null));
            tagButton.ToolTip = "Tags";
            Button more = null;
            more = Tool("", () => MoreMenu(more));
            more.ToolTip = "More";
            var shareButton = Tool("\uE72D", () => { var sel = Selected(); if (sel.Count == 0 && !Virtual(path)) sel = new List<string> { path }; ShareSheet.Share(new WindowInteropHelper(host ?? this).Handle, sel); });
            shareButton.ToolTip = "Share";
            var actions = Capsule(shareButton, tagButton, more); actions.Margin = new Thickness(8, 0, 0, 0);
            DockPanel.SetDock(actions, Dock.Right); toolbar.Children.Add(actions);
            // view switcher: icons / list
            viewButton = Tool("", () => SetView(false, true));
            viewButton.ToolTip = "Icons (Ctrl+1)";
            listButton = Tool("", () => SetView(true, true));
            listButton.ToolTip = "List (Ctrl+2)";
            columnsButton = new Button { Content = ColumnsIcon(), Style = (Style)Application.Current.Resources["Flat"], Width = 32, Height = 28, Margin = new Thickness(0, 0, 2, 0) };
            WindowChrome.SetIsHitTestVisibleInChrome(columnsButton, true);
            columnsButton.Click += delegate { SetColumns(true); };
            columnsButton.ToolTip = "Columns (Ctrl+3)";
            galleryButton = Tool("\uE91B", () => SetGallery(true));
            galleryButton.ToolTip = "Gallery (Ctrl+4)";
            var views = Capsule(viewButton, listButton, columnsButton, galleryButton); views.Margin = new Thickness(8, 0, 0, 0);
            // sort: a capsule with a chevron, as macOS 26's group-by button
            Button sortButton = null;
            sortButton = Tool("\uE8CB", () => SortMenu(sortButton));
            sortButton.ToolTip = "Sort By";
            var sorts = Capsule(sortButton); sorts.Margin = new Thickness(8, 0, 0, 0);
            DockPanel.SetDock(sorts, Dock.Right); toolbar.Children.Add(sorts);
            DockPanel.SetDock(views, Dock.Right); toolbar.Children.Add(views);
            toolbar.Children.Add(title);
            main.Children.Add(toolbar);

            // Go to Folder (Ctrl+L): a path field that shows under the toolbar only while you type a path
            address.FontSize = 12; address.Padding = new Thickness(10, 5, 10, 5); address.VerticalContentAlignment = VerticalAlignment.Center;
            address.ToolTip = "Folder path - Enter to open, Escape to cancel";
            address.SetResourceReference(BackgroundProperty, "Field"); address.SetResourceReference(ForegroundProperty, "Fg");
            address.SetResourceReference(TextBox.CaretBrushProperty, "Fg"); address.SetResourceReference(TextBox.BorderBrushProperty, "MenuSep");
            address.KeyDown += (s, e) =>
            {
                if (e.Key == Key.Enter) { if (NavigateAddress()) location.Visibility = Visibility.Collapsed; e.Handled = true; }
                else if (e.Key == Key.Escape) { address.Text = LocationName(path); location.Visibility = Visibility.Collapsed; files.Focus(); e.Handled = true; }
            };
            address.LostKeyboardFocus += delegate { location.Visibility = Visibility.Collapsed; };
            location = new Border { Child = address, Padding = new Thickness(8, 2, 14, 6), Visibility = Visibility.Collapsed };
            Grid.SetRow(location, 1); main.Children.Add(location);


            files.ItemsSource = entries;
            files.ItemContainerStyle = (Style)Application.Current.Resources["Bare"];
            files.SelectionMode = SelectionMode.Extended;
            files.Background = Brushes.Transparent; files.BorderThickness = new Thickness(0); files.Padding = new Thickness(10, 8, 10, 8);
            // Gallery: a big preview of the selected item over the strip of files
            galleryPreview = new Image { Stretch = Stretch.Uniform, Margin = new Thickness(24, 14, 24, 218), Visibility = Visibility.Collapsed, IsHitTestVisible = false };
            RenderOptions.SetBitmapScalingMode(galleryPreview, BitmapScalingMode.HighQuality);
            Grid.SetRow(galleryPreview, 2);
            main.Children.Add(galleryPreview);
            Grid.SetRow(columnsScroll, 2);
            columnsScroll.Content = columnsPanel;
            main.Children.Add(columnsScroll);
            if (Settings.FinderGallery) SetGallery(false); else if (Settings.FinderColumns) SetColumns(false); else SetView(Settings.FinderListView, false);
            files.AllowDrop = true;
            side.AllowDrop = true;
            side.DragOver += (s, e) =>
            {
                var t = SideUnder(e.OriginalSource);
                e.Effects = !e.Data.GetDataPresent(DataFormats.FileDrop) || !SideAccepts(t) ? DragDropEffects.None
                    : t.Path == TrashLocation ? e.AllowedEffects&DragDropEffects.Move : TransferEffect(e.Data.GetData(DataFormats.FileDrop) as string[],t.Path,e.KeyStates,e.AllowedEffects);
                e.Handled = true;
            };
            side.Drop += (s, e) =>
            {
                var t = SideUnder(e.OriginalSource);
                var dropped = e.Data.GetData(DataFormats.FileDrop) as string[];
                if (dropped == null || !SideAccepts(t)) { e.Effects=DragDropEffects.None; e.Handled=true; return; }
                if (t.Path == TrashLocation) { e.Effects=e.AllowedEffects&DragDropEffects.Move; if(e.Effects!=DragDropEffects.None) Launcher.Recycle(dropped); e.Handled=true; }
                else DropInto(dropped, t.Path, e);
            };
            files.MouseDoubleClick += (s, e) => { var en = Under(e.OriginalSource); if (en != null) Open(en); };
            files.PreviewMouseLeftButtonDown += (s, e) =>
            {
                dragFrom = Under(e.OriginalSource) != null ? (Point?)e.GetPosition(files) : null;
                if (dragFrom == null) files.SelectedItems.Clear();
            };
            files.PreviewMouseMove += OnDragOut;
            files.KeyDown += OnKey;
            files.PreviewKeyDown += (s2, e2) => { if (e2.Key == Key.Space || (e2.Key == Key.Escape && QuickLook.IsOpen)) OnKey(s2, e2); };   // before the list takes Space for itself
            files.MouseRightButtonUp += OnContext;
            files.Drop += OnDrop;
            files.DragOver += (s, e) => { var target=Under(e.OriginalSource); e.Effects = Virtual(path) ? DragDropEffects.None : TransferEffect(e.Data.GetData(DataFormats.FileDrop) as string[],target!=null&&target.IsDir?target.Path:path,e.KeyStates,e.AllowedEffects); e.Handled = true; };
            files.SelectionChanged += delegate { UpdateStatus(); var q = files.SelectedItem as Entry; if (q != null && q.Path != null) QuickLook.Follow(q.Path); if (galleryView) ShowGalleryPreview(); };
            Grid.SetRow(files, 2);
            main.Children.Add(files);
            // the path bar along the bottom: where this folder is, each step clickable
            var pathBar = new DockPanel { Margin = new Thickness(10, 0, 14, 0) };
            status.VerticalAlignment = VerticalAlignment.Center; status.Margin = new Thickness(10, 0, 0, 0);
            DockPanel.SetDock(status, Dock.Right); pathBar.Children.Add(status);
            pathBar.Children.Add(new ScrollViewer { Content = crumbs, HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled });
            var pathBg = new Border { Child = pathBar, BorderThickness = new Thickness(0, 1, 0, 0) };
            pathBg.SetResourceReference(Border.BorderBrushProperty, "MenuSep");
            Grid.SetRow(pathBg, 3);
            main.Children.Add(pathBg);
            Layout.Children.Add(main);

            Layout.PreviewKeyDown += (s, e) =>
            {
                if (e.Key == Key.L && Keyboard.Modifiers == ModifierKeys.Control) { GoToFolder(); e.Handled = true; }
                else if (!(Keyboard.FocusedElement is TextBox) && FileShortcut(e)) e.Handled = true;   // Ctrl+A, Delete, Shift+Delete, Ctrl+X/C/V... wherever the focus is in the window
                else if (address.IsKeyboardFocusWithin) return;
                else if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control) { OpenSearch(); e.Handled = true; }
                else if (e.Key == Key.OemPeriod && Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift)) { ToggleHidden(); e.Handled = true; }   // macOS: Cmd+Shift+.
                else if (e.Key == Key.C && Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Alt)) { var sel = Selected(); Clipboard.SetText(sel.Count > 0 ? string.Join(Environment.NewLine, sel) : path); e.Handled = true; }   // macOS: Cmd+Option+C
                else if (e.SystemKey == Key.Left || (e.Key == Key.Back && !filter.IsKeyboardFocused)) { Back(); e.Handled = true; }
                else if (e.SystemKey == Key.Right) { Forward(); e.Handled = true; }
                else if (e.SystemKey == Key.Up) { Up(); e.Handled = true; }
                else if (e.Key == Key.W && Keyboard.Modifiers == ModifierKeys.Control) { (host??this).ClosePane(this); e.Handled=true; }
                else if (e.Key == Key.F5) Load();
                else if (e.Key == Key.D1 && Keyboard.Modifiers == ModifierKeys.Control) { SetView(false, true); e.Handled = true; }
                else if (e.Key == Key.D2 && Keyboard.Modifiers == ModifierKeys.Control) { SetView(true, true); e.Handled = true; }
                else if (e.Key == Key.D3 && Keyboard.Modifiers == ModifierKeys.Control) { SetColumns(true); e.Handled = true; }
                else if (e.Key == Key.D4 && Keyboard.Modifiers == ModifierKeys.Control) { SetGallery(true); e.Handled = true; }
            };
            reloadSoon = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(350) };
            reloadSoon.Tick += delegate { reloadSoon.Stop(); Load(); };
            Loaded += delegate { App.Finders.Add(this); App.QueueRefresh(); };
            Closed += delegate { App.Finders.Remove(this); DisposePane(); App.QueueRefresh(); };
            appsChanged=delegate { if (path == AppsLocation) Load(); }; Apps.Changed += appsChanged;
            foldersChanged=delegate { if(paneClosed) return; side.ItemsSource = Sidebar(); Load(); }; FolderLook.Changed += foldersChanged; Theme.Changed += foldersChanged;

            selectAfterLoad = select;
            Go(start==AppsLocation||start==TrashLocation||Directory.Exists(start)?start:Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), false);
            if(host==null) InitWorkspace();
        }

        void SetView(bool list, bool save)
        {
            var selection = files.SelectedItems.Cast<Entry>().ToList();
            listView = list;
            if (columnsView) { columnsView = false; columnsScroll.Visibility = Visibility.Collapsed; files.Visibility = Visibility.Visible; columnsPanel.Children.Clear(); if (columnsButton != null) columnsButton.Background = Brushes.Transparent; if (save) Settings.FinderColumns = false; }
            if (galleryView) { galleryView = false; galleryPreview.Visibility = Visibility.Collapsed; files.VerticalAlignment = VerticalAlignment.Stretch; files.Height = double.NaN; ScrollViewer.SetVerticalScrollBarVisibility(files, ScrollBarVisibility.Auto); }
            if (galleryButton != null) galleryButton.Background = Brushes.Transparent;
            if (save) Settings.FinderGallery = false;
            if (list)
            {
                var view = new GridView { ColumnHeaderContainerStyle = (Style)Application.Current.Resources["FinderColumn"] };
                files.ItemContainerStyle = (Style)Application.Current.Resources["FinderListRow"];
                var row = new FrameworkElementFactory(typeof(DockPanel));
                var image = new FrameworkElementFactory(typeof(Image));
                image.SetValue(Image.WidthProperty, 24.0); image.SetValue(Image.HeightProperty, 24.0);
                image.SetValue(Image.MarginProperty, new Thickness(0, 0, 8, 0));
                image.SetValue(DockPanel.DockProperty, Dock.Left);
                image.SetBinding(Image.SourceProperty, new System.Windows.Data.Binding("Icon"));
                var name = new FrameworkElementFactory(typeof(TextBlock));
                name.SetValue(TextBlock.VerticalAlignmentProperty, VerticalAlignment.Center);
                name.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);
                name.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding("Name"));
                row.AppendChild(image); row.AppendChild(name);
                view.Columns.Add(new GridViewColumn { Header = "Name", Width = 240, CellTemplate = new DataTemplate { VisualTree = row } });
                view.Columns.Add(new GridViewColumn { Header = "Size", Width = 90, DisplayMemberBinding = new System.Windows.Data.Binding("SizeText") });
                view.Columns.Add(new GridViewColumn { Header = "Kind", Width = 120, DisplayMemberBinding = new System.Windows.Data.Binding("Kind") });
                view.Columns.Add(new GridViewColumn { Header = "Date Added", Width = 150, DisplayMemberBinding = new System.Windows.Data.Binding("AddedText") });
                view.Columns.Add(new GridViewColumn { Header = "Date Modified", Width = 150, DisplayMemberBinding = new System.Windows.Data.Binding("Modified") });
                files.ItemTemplate = null;
                files.View = view;
                files.ItemsPanel = new ItemsPanelTemplate(new FrameworkElementFactory(typeof(VirtualizingStackPanel)));
                files.SetResourceReference(Control.ForegroundProperty, "Fg");
                ScrollViewer.SetHorizontalScrollBarVisibility(files, ScrollBarVisibility.Auto);
            }
            else
            {
                files.View = null;
                files.ItemContainerStyle = (Style)Application.Current.Resources["Bare"];
                files.ItemTemplate = (DataTemplate)Application.Current.Resources["FinderTile"];
                files.ItemsPanel = new ItemsPanelTemplate(new FrameworkElementFactory(typeof(VirtualWrapPanel)));
                ScrollViewer.SetHorizontalScrollBarVisibility(files, ScrollBarVisibility.Disabled);
                ScrollViewer.SetCanContentScroll(files, true);
            }
            files.SelectedItems.Clear();
            foreach (var entry in selection) files.SelectedItems.Add(entry);
            if (selection.Count > 0) files.ScrollIntoView(selection[0]);
            if (list) { listButton.SetResourceReference(Control.BackgroundProperty, "Hover"); viewButton.Background = Brushes.Transparent; }
            else { viewButton.SetResourceReference(Control.BackgroundProperty, "Hover"); listButton.Background = Brushes.Transparent; }
            if (save) { Settings.FinderListView = list; Settings.Save(); }
        }

        Border searchBox; TextBlock searchPh;
        Button galleryButton; Image galleryPreview; bool galleryView;

        // macOS's Gallery view: the selected file large, the folder's files in a strip along the bottom.
        void SetGallery(bool save)
        {
            var selection = files.SelectedItems.Cast<Entry>().ToList();
            SetView(false, false);
            galleryView = true;
            files.ItemsPanel = new ItemsPanelTemplate(new FrameworkElementFactory(typeof(VirtualizingStackPanel)) { });
            var panel = new FrameworkElementFactory(typeof(VirtualizingStackPanel));
            panel.SetValue(VirtualizingStackPanel.OrientationProperty, Orientation.Horizontal);
            files.ItemsPanel = new ItemsPanelTemplate(panel);
            ScrollViewer.SetHorizontalScrollBarVisibility(files, ScrollBarVisibility.Auto);
            ScrollViewer.SetVerticalScrollBarVisibility(files, ScrollBarVisibility.Disabled);
            files.VerticalAlignment = VerticalAlignment.Bottom; files.Height = 206;
            galleryPreview.Visibility = Visibility.Visible;
            viewButton.Background = Brushes.Transparent; listButton.Background = Brushes.Transparent;
            galleryButton.SetResourceReference(Control.BackgroundProperty, "Hover");
            files.SelectedItems.Clear();
            foreach (var entry in selection) files.SelectedItems.Add(entry);
            if (files.SelectedItem == null && files.Items.Count > 0) files.SelectedIndex = 0;
            if (files.SelectedItem != null) files.ScrollIntoView(files.SelectedItem);
            ShowGalleryPreview();
            if (save) { Settings.FinderGallery = true; Settings.FinderColumns = false; Settings.Save(); }
        }

        int previewFor;
        void ShowGalleryPreview()
        {
            var en = files.SelectedItem as Entry;
            int mine = ++previewFor;
            if (en == null) { galleryPreview.Source = null; return; }
            galleryPreview.Source = en.Icon;   // the small picture straight away, the large one when it's ready
            string ext = en.Path == null ? "" : System.IO.Path.GetExtension(en.Path);
            bool picture = en.Path != null && !en.IsDir && thumbs.Contains(ext);
            galleryPreview.MaxWidth = galleryPreview.MaxHeight = picture ? double.PositiveInfinity : 256;   // an icon stays crisp at its own size
            if (en.Path == null || en.IsDir) return;
            if (thumbs.Contains(ext)) Icons.Get(en.Path, false, i => { if (mine == previewFor && i != null) galleryPreview.Source = i; }, 768, false);
        }

        void OpenSearch()
        {
            if (searchBox == null) return;
            Motion.Toggle(filter, true); searchPh.Visibility = filter.Text.Length == 0 ? Visibility.Visible : Visibility.Hidden;
            searchBox.BeginAnimation(WidthProperty, new System.Windows.Media.Animation.DoubleAnimation(200, TimeSpan.FromMilliseconds(220)) { EasingFunction = new System.Windows.Media.Animation.CubicEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut } });
            filter.Focus();
        }

        void CloseSearch()
        {
            if (searchBox == null || filter.Text.Length > 0) return;
            Motion.Toggle(filter, false); searchPh.Visibility = Visibility.Collapsed;
            searchBox.BeginAnimation(WidthProperty, new System.Windows.Media.Animation.DoubleAnimation(36, TimeSpan.FromMilliseconds(200)) { EasingFunction = new System.Windows.Media.Animation.CubicEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut } });
        }

        static readonly string[] SortNames = { "Date Added", "Name", "Kind", "Date Modified", "Size" };

        void SortMenu(FrameworkElement anchor)
        {
            var cm = new ContextMenu { PlacementTarget = anchor, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
            for (int i = 0; i < SortNames.Length; i++)
            {
                int which = i;
                var mi = new MenuItem { Header = SortNames[i], IsCheckable = true, IsChecked = Settings.FinderOrder == i };
                mi.Click += delegate { Settings.FinderOrder = which; Settings.Save(); Resort(); };
                cm.Items.Add(mi);
            }
            cm.Items.Add(new Separator());
            var top = new MenuItem { Header = "Keep Folders on Top", IsCheckable = true, IsChecked = Settings.FinderFoldersFirst };
            top.Click += delegate { Settings.FinderFoldersFirst = !Settings.FinderFoldersFirst; Settings.Save(); Resort(); };
            cm.Items.Add(top);
            cm.IsOpen = true;
        }

        void Resort() { var list = all.ToList(); Sort(list, Settings.FinderOrder); all = list; ApplyFilter(); }

        // newest on the PC first by default, files and folders together (folders on top only when asked); or by name
        // (as Explorer counts: 2 before 10), kind, date modified, or size
        static void Sort(List<Entry> list, int by)
        {
            bool foldersFirst = Settings.FinderFoldersFirst;
            list.Sort((a, b) =>
            {
                if (foldersFirst && a.IsDir != b.IsDir) return a.IsDir ? -1 : 1;
                int c = 0;
                if (by == 0) c = b.Added.CompareTo(a.Added);
                else if (by == 2) c = string.Compare(a.Kind, b.Kind, StringComparison.OrdinalIgnoreCase);
                else if (by == 3) c = b.When.CompareTo(a.When);
                else if (by == 4) c = b.Bytes.CompareTo(a.Bytes);
                return c != 0 ? c : StrCmpLogicalW(a.Name, b.Name);
            });
        }

        Button Tool(string glyph, Action a)
        {
            var b = new Button { Content = new TextBlock { Text = glyph, FontFamily = Theme.Glyphs, FontSize = 14 }, Style = (Style)Application.Current.Resources["Flat"], Width = 32, Height = 28, Margin = new Thickness(0, 0, 2, 0) };
            WindowChrome.SetIsHitTestVisibleInChrome(b, true);
            b.Click += delegate { a(); };
            return b;
        }

        static List<SideEntry> Sidebar()
        {
            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            Func<Environment.SpecialFolder, string> sf = Environment.GetFolderPath;
            var list = new List<SideEntry>
            {
                new SideEntry { Name = "Recents", Glyph = "\uE823", Path = RecentsLocation },   // like macOS 26: Recents on top
                new SideEntry { Name = "Photos", Glyph = "\uE91B", Path = PhotosLocation },
                new SideEntry { Name = "Favorites", IsHeader = true },
                new SideEntry { Name = "Applications", Glyph = "", Path = AppsLocation },
                new SideEntry { Name = "Desktop", Glyph = "", Path = sf(Environment.SpecialFolder.DesktopDirectory) },
                new SideEntry { Name = "Documents", Glyph = "", Path = sf(Environment.SpecialFolder.MyDocuments) },
                new SideEntry { Name = "Downloads", Glyph = "", Path = Launcher.Downloads },
                new SideEntry { Name = "Pictures", Glyph = "", Path = sf(Environment.SpecialFolder.MyPictures) },
                new SideEntry { Name = Environment.UserName, Glyph = "", Path = home },
                new SideEntry { Name = "Locations", IsHeader = true },
            };
            // OneDrive (macOS's iCloud Drive), when it's set up
            string oneDrive = Environment.GetEnvironmentVariable("OneDrive");
            if (!string.IsNullOrEmpty(oneDrive) && Directory.Exists(oneDrive)) list.Add(new SideEntry { Name = "OneDrive", Glyph = "\uE753", Path = oneDrive });
            foreach (var d in DriveInfo.GetDrives().Where(d => d.IsReady))
                list.Add(new SideEntry { Name = DriveName(d), Glyph = d.DriveType == DriveType.Removable ? "" : "", Path = d.RootDirectory.FullName });
            list.Add(new SideEntry { Name = "Trash", Glyph = "", Path = TrashLocation });
            list.Add(new SideEntry { Name = "Tags", IsHeader = true });
            for (int i = 0; i < FolderLook.Names.Length; i++)
                list.Add(new SideEntry { Name = FolderLook.Names[i], Dot = Theme.B(FolderLook.Hex[i]), Path = TagPrefix + i });
            return list;
        }

        static string DriveName(DriveInfo d)
        {
            string label = "";
            try { label = d.VolumeLabel; } catch { }
            return (string.IsNullOrEmpty(label) ? "Local Disk" : label) + " (" + d.Name.TrimEnd('\\') + ")";
        }

        // ---------- navigation ----------

        bool NavigateAddress()
        {
            string target = Environment.ExpandEnvironmentVariables(address.Text.Trim().Trim('"'));
            if (target.Equals("Applications", StringComparison.OrdinalIgnoreCase) || target == AppsLocation) target = AppsLocation;
            else
            {
                try
                {
                    if (target == "~") target = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                    if (!System.IO.Path.IsPathRooted(target) && !Virtual(path)) target = System.IO.Path.Combine(path, target);
                    target = System.IO.Path.GetFullPath(target);
                    if (!Directory.Exists(target)) { address.ToolTip = "Folder not found. Enter an existing folder path."; return false; }
                }
                catch (Exception ex) { address.ToolTip = ex.Message; return false; }
            }
            Go(target); files.Focus(); return true;
        }

        void Go(string target, bool record = true)
        {
            if (!Virtual(target) && !Directory.Exists(target)) return;
            if(string.Equals(path,target,StringComparison.OrdinalIgnoreCase)) { address.Text=LocationName(path); filter.Text=""; return; }
            if (record && path != null) { history.Push(path); future.Clear(); }
            path = target;
            filter.Text = "";
            Load();
        }

        void NavigateHistory(Stack<string> from,Stack<string> to)
        {
            while(from.Count>0)
            {
                string target=from.Pop(); if(string.Equals(target,path,StringComparison.OrdinalIgnoreCase)||(!Virtual(target)&&!Directory.Exists(target))) continue;
                to.Push(path); path=target; filter.Text=""; Load(); return;
            }
            back.IsEnabled=history.Count>0; forward.IsEnabled=future.Count>0;
        }
        void Back() { NavigateHistory(history,future); }
        void Forward() { NavigateHistory(future,history); }
        void Up() { if (Virtual(path)) return; var p = Directory.GetParent(path); if (p != null) Go(p.FullName); }

        void Load()
        {
            if(paneClosed) return;
            int id = ++loadId;
            if(!string.Equals(loadedPath,path,StringComparison.OrdinalIgnoreCase)) restoreSelection=new List<string>();
            else if(entries.Count>0) restoreSelection=Selected();
            loadedPath=path;
            all=new List<Entry>(); entries.Clear();
            if ((path == PhotosLocation) != photoGrid) { photoGrid = path == PhotosLocation; if (photoGrid) ApplyPhotoGrid(); else RestoreView(); }
            address.Text = LocationName(path);
            address.ToolTip = Virtual(path) ? LocationName(path) + " — enter a folder path to navigate" : path;
            back.IsEnabled = history.Count > 0; forward.IsEnabled = future.Count > 0;
            var sideMatch = ((List<SideEntry>)side.ItemsSource).FirstOrDefault(s => s.Path != null && string.Equals(s.Path.TrimEnd('\\'), path.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase));
            side.SelectedItem = sideMatch;
            string here = Virtual(path) ? LocationName(path) : sideMatch != null ? sideMatch.Name : (new DirectoryInfo(path).Name);
            string where = LocationKind(path);
            Title = here;
            title.Text = where == null ? here : here + " — " + where;   // as on a Mac: "Documents — Local"
            UpdateCrumbs();
            if(host!=null) host.RefreshTabs(); else if(tabs.Count>0) RefreshTabs();
            Watch();
            if (path == AppsLocation)
            {
                Fill(Apps.All.Select(a => { var app = a; return new Entry { Name = a.Name, Path = a.Exe, Open = () => Launcher.Open(app.Target), Sub = a.Icon, Kind = "Application" }; }).ToList(), id);
                return;
            }
            if (TagOf(path) >= 0) { Fill(TaggedEntries(TagOf(path)), id); return; }
            if (path == PhotosLocation) { Task.Run(() => PhotoEntries()).ContinueWith(t => { if (!t.IsFaulted) Fill(t.Result, id); }, TaskScheduler.FromCurrentSynchronizationContext()); return; }
            if (path == TrashLocation) { Task.Run(() => TrashEntries()).ContinueWith(t => { if (!t.IsFaulted) Fill(t.Result, id); }, TaskScheduler.FromCurrentSynchronizationContext()); return; }
            if (path == RecentsLocation) { Task.Run(() => RecentEntries()).ContinueWith(t => { if (!t.IsFaulted) Fill(t.Result, id); }, TaskScheduler.FromCurrentSynchronizationContext()); return; }
            string dir = path;
            bool showHidden = Settings.ShowHiddenFiles; int sort = Settings.FinderOrder;
            Task.Run(() =>
            {
                var list = ListDir(dir, showHidden);
                Sort(list, sort);
                return list;
            }).ContinueWith(t => { if(t.IsFaulted) App.Log(t.Exception); else if(!t.IsCanceled) Fill(t.Result, id); }, TaskScheduler.FromCurrentSynchronizationContext());
        }

        // the files and folders of one folder, as Entries (hidden ones only when asked; Windows' own protected files never)
        static List<Entry> ListDir(string dir, bool showHidden)
        {
            var list = new List<Entry>();
            try
            {
                foreach (var fi in new DirectoryInfo(dir).EnumerateFileSystemInfos())
                {
                    // hidden files and dot-files only when asked (Ctrl+Shift+.); Windows' own protected files never
                    bool hiddenFile = (fi.Attributes & (FileAttributes.Hidden | FileAttributes.System)) != 0 || fi.Name.StartsWith(".");
                    bool protectedFile = (fi.Attributes & FileAttributes.Hidden) != 0 && (fi.Attributes & FileAttributes.System) != 0;
                    if (protectedFile || (hiddenFile && !showHidden)) continue;
                    bool isDir = (fi.Attributes & FileAttributes.Directory) != 0;
                    var entry = new Entry { Name = fi.Name, Path = fi.FullName, IsDir = isDir,
                        Kind = isDir ? "Folder" : System.IO.Path.GetExtension(fi.Name).TrimStart('.').ToUpperInvariant() + " file" };
                    try { entry.When = fi.LastWriteTime; entry.Modified = fi.LastWriteTime.ToString("g"); entry.Added = fi.CreationTime; entry.AddedText = fi.CreationTime.ToString("g"); if (!isDir) { entry.Bytes = ((FileInfo)fi).Length; entry.SizeText = Size(entry.Bytes); } } catch { }
                    list.Add(entry);
                }
            }
            catch (Exception ex) { App.Log(ex.Message); }
            return list;
        }

        // ---------- Columns view (macOS's third view: each folder you open appears as a column to the right) ----------

        Button columnsButton; bool columnsView; List<string> colChain;
        readonly ScrollViewer columnsScroll = new ScrollViewer { HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, Visibility = Visibility.Collapsed };
        readonly StackPanel columnsPanel = new StackPanel { Orientation = Orientation.Horizontal };

        static FrameworkElement ColumnsIcon()
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false };
            for (int i = 0; i < 3; i++)
            {
                var bar = new System.Windows.Shapes.Rectangle { Width = 4, Height = 12, RadiusX = 1, RadiusY = 1, Margin = new Thickness(i == 0 ? 0 : 2, 0, 0, 0) };
                bar.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, "Fg");
                row.Children.Add(bar);
            }
            return row;
        }

        void SetColumns(bool save)
        {
            SetView(false, false);   // (puts Gallery away and clears the other views' highlight)
            columnsView = true;
            files.Visibility = Visibility.Collapsed; columnsScroll.Visibility = Visibility.Visible; if (IsLoaded) Motion.Enter(columnsScroll, 0, 220);
            viewButton.Background = Brushes.Transparent; listButton.Background = Brushes.Transparent; galleryButton.Background = Brushes.Transparent;
            columnsButton.SetResourceReference(Control.BackgroundProperty, "Hover");
            BuildColumns(null);
            if (save) { Settings.FinderColumns = true; Settings.FinderGallery = false; Settings.Save(); }
        }

        // The selected item of each column, left to right: what to open again after a rebuild.
        List<string> ColumnChain()
        {
            var chain = new List<string>();
            foreach (var child in columnsPanel.Children)
            {
                var lb = child as ListBox; var en = lb != null ? lb.SelectedItem as Entry : null;
                if (en == null || en.Path == null) break;
                chain.Add(en.Path);
            }
            return chain;
        }

        void BuildColumns(List<string> chain)
        {
            columnsPanel.Children.Clear();
            colChain = chain;
            AddColumn(entries.ToList(), 0);
        }

        static DataTemplate ColumnRow()
        {
            var row = new FrameworkElementFactory(typeof(DockPanel));
            var chevron = new FrameworkElementFactory(typeof(TextBlock));
            chevron.SetValue(TextBlock.FontFamilyProperty, Theme.Glyphs); chevron.SetValue(TextBlock.FontSizeProperty, 10.0);
            chevron.SetValue(TextBlock.VerticalAlignmentProperty, VerticalAlignment.Center); chevron.SetValue(DockPanel.DockProperty, Dock.Right);
            chevron.SetResourceReference(TextBlock.ForegroundProperty, "FgDim");
            chevron.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding("Chevron"));
            var image = new FrameworkElementFactory(typeof(Image));
            image.SetValue(Image.WidthProperty, 20.0); image.SetValue(Image.HeightProperty, 20.0); image.SetValue(Image.MarginProperty, new Thickness(0, 0, 8, 0));
            image.SetValue(DockPanel.DockProperty, Dock.Left);
            image.SetBinding(Image.SourceProperty, new System.Windows.Data.Binding("Icon"));
            var name = new FrameworkElementFactory(typeof(TextBlock));
            name.SetValue(TextBlock.VerticalAlignmentProperty, VerticalAlignment.Center); name.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);
            name.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding("Name"));
            row.AppendChild(chevron); row.AppendChild(image); row.AppendChild(name);
            return new DataTemplate { VisualTree = row };
        }

        void AddColumn(List<Entry> list, int depth)
        {
            var lb = new ListBox { ItemsSource = list, Width = 240, BorderThickness = new Thickness(0, 0, 1, 0), Background = Brushes.Transparent, Padding = new Thickness(6, 6, 6, 6),
                SelectionMode = SelectionMode.Single, ItemContainerStyle = (Style)Application.Current.Resources["FinderColumnRow"], ItemTemplate = ColumnRow() };
            lb.SetResourceReference(Control.BorderBrushProperty, "MenuSep"); lb.SetResourceReference(Control.ForegroundProperty, "Fg");
            ScrollViewer.SetHorizontalScrollBarVisibility(lb, ScrollBarVisibility.Disabled);
            lb.SelectionChanged += delegate { OnColumnSelect(depth, lb); };
            lb.MouseDoubleClick += (s, e) => { var en = Under(e.OriginalSource); if (en != null) Open(en); };
            lb.MouseRightButtonUp += (s, e) => ColumnContext(lb, e);
            lb.KeyDown += (s, e) => ColumnKey(depth, lb, e);
            columnsPanel.Children.Add(lb);
            if (IsLoaded) Motion.Enter(lb, 0, 200);
            if (colChain != null && depth < colChain.Count)
            {
                var pick = list.FirstOrDefault(x => string.Equals(x.Path, colChain[depth], StringComparison.OrdinalIgnoreCase));
                if (pick != null) lb.SelectedItem = pick;
            }
            Dispatcher.BeginInvoke(new Action(() => columnsScroll.ScrollToRightEnd()), System.Windows.Threading.DispatcherPriority.Background);
        }

        // A folder picked in a column opens as the next one; a file shows its preview and details there.
        void OnColumnSelect(int depth, ListBox lb)
        {
            while (columnsPanel.Children.Count > depth + 1) columnsPanel.Children.RemoveAt(columnsPanel.Children.Count - 1);
            var en = lb.SelectedItem as Entry;
            if (en == null || en.Path == null || en.Open != null) return;
            QuickLook.Follow(en.Path);
            status.Text = en.Name + (en.IsDir ? "" : ", " + en.SizeText);
            if (en.IsDir)
            {
                string dir = en.Path; bool hidden = Settings.ShowHiddenFiles; int sort = Settings.FinderOrder;
                Task.Run(() => { var l = ListDir(dir, hidden); Sort(l, sort); return l; }).ContinueWith(t =>
                {
                    if (t.IsFaulted || paneClosed || !columnsView || lb.SelectedItem != en || columnsPanel.Children.Count != depth + 1) return;
                    foreach (var x in t.Result) x.Tag = FolderLook.TagBrush(x.Path);
                    foreach (var x in t.Result) x.Loader = e => LoadIcon(e);
                    AddColumn(t.Result, depth + 1);
                }, TaskScheduler.FromCurrentSynchronizationContext());
            }
            else AddPreview(en);
        }

        void AddPreview(Entry en)
        {
            var panel = new StackPanel { Margin = new Thickness(16, 18, 16, 12) };
            var img = new Image { Source = en.Icon, MaxWidth = 220, MaxHeight = 220, Stretch = Stretch.Uniform, Margin = new Thickness(0, 4, 0, 14) };
            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
            string ext = System.IO.Path.GetExtension(en.Path);
            if (thumbs.Contains(ext)) Icons.Get(en.Path, false, i => { if (i != null) img.Source = i; }, 512, false);
            panel.Children.Add(img);
            var name = Text(en.Name, 14, "Fg", FontWeights.SemiBold); name.TextWrapping = TextWrapping.Wrap; name.HorizontalAlignment = HorizontalAlignment.Center; name.TextAlignment = TextAlignment.Center;
            panel.Children.Add(name);
            Action<string, string> line = (k, v) =>
            {
                if (string.IsNullOrEmpty(v)) return;
                var t = Text(k + "   " + v, 11.5, "FgDim"); t.TextWrapping = TextWrapping.Wrap; t.Margin = new Thickness(0, 6, 0, 0); t.HorizontalAlignment = HorizontalAlignment.Center;
                panel.Children.Add(t);
            };
            line("Kind", en.Kind); line("Size", en.SizeText); line("Added", en.AddedText); line("Modified", en.Modified);
            columnsPanel.Children.Add(new Border { Width = 280, Child = panel });
            Dispatcher.BeginInvoke(new Action(() => columnsScroll.ScrollToRightEnd()), System.Windows.Threading.DispatcherPriority.Background);
        }

        void ColumnKey(int depth, ListBox lb, KeyEventArgs e)
        {
            var en = lb.SelectedItem as Entry;
            if (e.Key == Key.Right && columnsPanel.Children.Count > depth + 1)
            {
                var next = columnsPanel.Children[depth + 1] as ListBox;
                if (next != null && next.Items.Count > 0) { next.SelectedIndex = 0; FocusRow(next); e.Handled = true; }
            }
            else if (e.Key == Key.Left && depth > 0) { var prev = columnsPanel.Children[depth - 1] as ListBox; if (prev != null) { FocusRow(prev); e.Handled = true; } }
            else if (e.Key == Key.Enter && en != null) { Open(en); e.Handled = true; }
            else if (e.Key == Key.Space && Keyboard.Modifiers == ModifierKeys.None && en != null && en.Path != null) { QuickLook.Toggle(this, en.Path); e.Handled = true; }
            else if (e.Key == Key.Delete && en != null && en.Path != null && en.Open == null) { Launcher.Recycle(new List<string> { en.Path }); e.Handled = true; }
        }

        void FocusRow(ListBox lb)
        {
            lb.Focus();
            Dispatcher.BeginInvoke(new Action(() => { var item = lb.ItemContainerGenerator.ContainerFromItem(lb.SelectedItem) as ListBoxItem; if (item != null) item.Focus(); }), System.Windows.Threading.DispatcherPriority.Background);
        }

        void ColumnContext(ListBox lb, MouseButtonEventArgs e)
        {
            var en = Under(e.OriginalSource);
            if (en == null) return;
            lb.SelectedItem = en;
            var cm = new ContextMenu();
            Action<string, Action> add = (text, a) => { var mi = new MenuItem { Header = text }; mi.Click += delegate { a(); }; cm.Items.Add(mi); };
            add("Open", () => Open(en));
            if (en.Path != null && en.Open == null)
            {
                add("Quick Look", () => QuickLook.Toggle(this, en.Path));
                add("Copy Path", () => Clipboard.SetText(en.Path));
                cm.Items.Add(new Separator());
                add("Move to Trash", () => Launcher.Recycle(new List<string> { en.Path }));
            }
            cm.IsOpen = true; e.Handled = true;
        }

        static readonly HashSet<string> thumbs = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ".jpg", ".jpeg", ".png", ".gif", ".bmp", ".webp", ".heic", ".tif", ".tiff", ".ico", ".mp4", ".mov", ".mkv", ".avi", ".wmv", ".pdf", ".psd", ".svg",
            ".docx", ".doc", ".pptx", ".ppt", ".xlsx", ".xls", ".odt", ".rtf", ".3mf", ".stl", ".blend", ".epub", ".xps" };   // their own preview, as macOS shows
        static readonly HashSet<string> ownIcon = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ".exe", ".lnk", ".url", ".msc", ".appref-ms", ".cpl", ".scr" };

        // Photos: tight square pictures with no names, side by side, like the Photos app's library.
        bool photoGrid;
        void ApplyPhotoGrid()
        {
            SetView(false, false);   // (puts Columns / Gallery away first)
            files.ItemContainerStyle = (Style)Application.Current.Resources["Bare"];
            files.ItemTemplate = (DataTemplate)Application.Current.Resources["PhotoTile"];
            files.Padding = new Thickness(6, 6, 6, 6);
            viewButton.Background = Brushes.Transparent;
        }

        void RestoreView()
        {
            files.Padding = new Thickness(10, 8, 10, 8);
            if (Settings.FinderGallery) SetGallery(false); else if (Settings.FinderColumns) SetColumns(false); else SetView(Settings.FinderListView, false);
        }

        // an item's icon: macOS 26 folders in their tag colour, a file's own preview, or its type's icon
        void LoadIcon(Entry e, int picturePx = 128)
        {
            string ext = System.IO.Path.GetExtension(e.Path);
            if (e.IsDir)
            {
                // a little see-through, with its files showing: what's in it is looked at off the UI thread, then the picture is set once
                string dir = e.Path;
                Task.Run(() => FolderLook.Inside(dir)).ContinueWith(t => e.Icon = FolderLook.Icon(dir, t.IsFaulted ? 0 : t.Result), TaskScheduler.FromCurrentSynchronizationContext());
            }
            else if (thumbs.Contains(ext)) Icons.Get(e.Path, false, i => e.Icon = i, picturePx, false);
            else if (ownIcon.Contains(ext)) Icons.Get(e.Path, false, i => e.Icon = i, 96);
            else Icons.Get(e.Path, false, i => e.Icon = i, 96, true, "ext" + ext);
        }

        string enteredPath;
        void Fill(List<Entry> list, int id)
        {
            if (id != loadId) return;
            if (path != AppsLocation) foreach (var en in list) en.Tag = FolderLook.TagBrush(en.Path);   // the colour tag's dot by the name
            all = list;
            ApplyFilter();
            if (!string.Equals(enteredPath, path, StringComparison.OrdinalIgnoreCase)) { enteredPath = path; Motion.Enter(files, 12, 260); }   // a new folder's files rise in; a refresh of the same one doesn't
            // Gallery shows something straight away: the first item, as on a Mac
            if (galleryView && files.SelectedItem == null && files.Items.Count > 0) Dispatcher.BeginInvoke(new Action(() => { if (galleryView && files.SelectedItem == null && files.Items.Count > 0) files.SelectedIndex = 0; }), System.Windows.Threading.DispatcherPriority.Background);
            // Each icon is fetched when its tile is first drawn (the tiles are virtual: only what's on screen), not all at once.
            int px = path == PhotosLocation ? 320 : 128; bool apps = path == AppsLocation;
            foreach (var en in list)
            {
                if (apps) en.Loader = e => { Icons.Get(e.Sub, false, i => e.Icon = i, 96); e.Sub = null; };
                else en.Loader = e => LoadIcon(e, px);
            }
            if (selectAfterLoad != null)
            {
                var s = entries.FirstOrDefault(x => string.Equals(x.Path, selectAfterLoad, StringComparison.OrdinalIgnoreCase));
                selectAfterLoad = null;
                if (s != null) { files.SelectedItem = s; files.ScrollIntoView(s); }
            }
            else foreach(var selected in restoreSelection) { var item=entries.FirstOrDefault(e=>string.Equals(e.Path,selected,StringComparison.OrdinalIgnoreCase)); if(item!=null) files.SelectedItems.Add(item); }
        }

        void ApplyFilter()
        {
            string q = filter.Text.Trim();
            entries.Clear();
            foreach (var e in q.Length == 0 ? all : all.Where(x => x.Name.IndexOf(q, StringComparison.CurrentCultureIgnoreCase) >= 0)) entries.Add(e);
            UpdateStatus();
            if (columnsView) BuildColumns(ColumnChain());
        }

        void UpdateStatus()
        {
            string s = entries.Count + (entries.Count == 1 ? " item" : " items");
            if (files.SelectedItems.Count > 0) s = files.SelectedItems.Count + " of " + s + " selected";
            if (!Virtual(path) && path != null)
            {
                try { var d = new DriveInfo(System.IO.Path.GetPathRoot(path)); s += ", " + Size(d.AvailableFreeSpace) + " available"; } catch { }
            }
            status.Text = s;
        }

        static string Size(long b)
        {
            string[] u = { "bytes", "KB", "MB", "GB", "TB" };
            double v = b; int i = 0;
            while (v >= 1000 && i < u.Length - 1) { v /= 1000; i++; }
            return v.ToString(i == 0 ? "0" : "0.#") + " " + u[i];
        }

        void Watch()
        {
            if (watcher != null) { watcher.Dispose(); watcher = null; }
            if (Virtual(path)) return;
            try
            {
                watcher = new FileSystemWatcher(path) { NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size };
                FileSystemEventHandler h = delegate { if(!Dispatcher.HasShutdownStarted) Dispatcher.BeginInvoke(new Action(() => { if(paneClosed) return; reloadSoon.Stop(); reloadSoon.Start(); })); };
                watcher.Created += h; watcher.Deleted += h; watcher.Changed+=h; watcher.Renamed += (s, e) => h(s, e);
                watcher.EnableRaisingEvents = true;
            }
            catch { }
        }

        void DisposePane()
        {
            if(paneClosed) return; paneClosed=true;
            if(watcher!=null) { watcher.Dispose(); watcher=null; }
            reloadSoon.Stop(); loadId++; Apps.Changed-=appsChanged; FolderLook.Changed-=foldersChanged; Theme.Changed-=foldersChanged;
        }

        // ---------- actions ----------

        void Open(Entry e)
        {
            if (e.Open != null) e.Open();
            else if (e.IsDir) Go(e.Path);
            else Launcher.Open(e.Path);
        }

        List<string> Selected() { return files.SelectedItems.Cast<Entry>().Where(x => x.Path != null && x.Open == null).Select(x => x.Path).ToList(); }

        static Entry Under(object source)
        {
            var d = source as DependencyObject;
            while (d != null && !(d is ListBoxItem)) d = d is Visual ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
            return d != null ? ((ListBoxItem)d).DataContext as Entry : null;
        }

        // The file shortcuts, for the whole window (not only while the list has the keyboard: after a click in the sidebar
        // or a new folder it doesn't). Not while typing in a box (the address, the filter, a rename).
        bool FileShortcut(KeyEventArgs e)
        {
            var mod = Keyboard.Modifiers;
            if (e.Key == Key.A && mod == ModifierKeys.Control) { if (columnsView || path == AppsLocation) return false; files.SelectAll(); return true; }
            if (columnsView) return false;   // Columns has its own keys
            if (path == TrashLocation)
            {
                if (e.Key == Key.Delete && (mod == ModifierKeys.None || mod == ModifierKeys.Shift)) { TrashAct("delete"); return true; }   // in the Trash: gone for good (Windows asks)
                return false;
            }
            if (path == AppsLocation) return false;
            if (e.Key == Key.Delete && mod == ModifierKeys.None) { Launcher.Recycle(Selected()); return true; }
            if (e.Key == Key.Back && mod == ModifierKeys.Control) { Launcher.Recycle(Selected()); return true; }   // macOS: Cmd+Delete moves to the Trash
            if (e.Key == Key.Delete && mod == ModifierKeys.Shift) { DeleteForGood(Selected()); return true; }
            if (e.Key == Key.C && mod == ModifierKeys.Control) { CopySelection(); return true; }
            if (e.Key == Key.X && mod == ModifierKeys.Control && !Virtual(path)) { CutSelection(); return true; }
            if (e.Key == Key.V && mod == ModifierKeys.Control) { Paste(); return true; }
            if (e.Key == Key.N && mod == (ModifierKeys.Control | ModifierKeys.Shift) && !Virtual(path)) { NewFolder(); return true; }
            return false;
        }

        void DeleteForGood(List<string> items)
        {
            items = items.Where(p => File.Exists(p) || Directory.Exists(p)).ToList();
            if (items.Count == 0) return;
            try
            {
                using (App.Busy())
                {
                    int err = Native.DeleteFilesPermanently(new WindowInteropHelper(host ?? this).Handle, items);
                    if (err != 0 && err != 0x4C7 /* cancelled */) App.Log("Delete failed: 0x" + err.ToString("X"));
                }
                reloadSoon.Stop(); reloadSoon.Start();
            }
            catch (Exception ex) { Sheet.Tell(host ?? this, "Finder", ex.Message); }
        }

        // Cut: the files go on the clipboard marked as "move", so Paste moves them (as in Explorer and, with Option, the Mac).
        void CutSelection()
        {
            var sel = Selected();
            if (sel.Count == 0) return;
            var sc = new StringCollection(); sc.AddRange(sel.ToArray());
            var data = new DataObject();
            data.SetFileDropList(sc);
            data.SetData("Preferred DropEffect", new MemoryStream(BitConverter.GetBytes(2)));
            Clipboard.SetDataObject(data, true);
        }

        void OnKey(object s, KeyEventArgs e)
        {
            var sel = files.SelectedItem as Entry;
            // Quick Look: Space shows the selected file (and Space or Esc puts it away)
            if (e.Key == Key.Space && Keyboard.Modifiers == ModifierKeys.None && (sel != null || QuickLook.IsOpen)) { QuickLook.Toggle(this, sel != null ? sel.Path : null); e.Handled = true; return; }
            if (e.Key == Key.Escape && QuickLook.IsOpen) { QuickLook.CloseIfOpen(); e.Handled = true; return; }
            if (e.Key == Key.Enter && sel != null) { foreach (var x in files.SelectedItems.Cast<Entry>().ToList()) Open(x); e.Handled = true; }
            else if (e.Key == Key.F2 && Keyboard.Modifiers == ModifierKeys.None) { RenameSelection(); e.Handled = true; }
            else if (e.Key == Key.Delete && path != AppsLocation && path != TrashLocation) { Launcher.Recycle(Selected()); e.Handled = true; }
            else if (e.Key == Key.C && Keyboard.Modifiers == ModifierKeys.Control) CopySelection();
            else if (e.Key == Key.V && Keyboard.Modifiers == ModifierKeys.Control) Paste();
        }

        void CopySelection()
        {
            var sel = Selected();
            if (sel.Count == 0) return;
            var sc = new StringCollection(); sc.AddRange(sel.ToArray());
            Clipboard.SetFileDropList(sc);
        }

        void Paste()
        {
            if (Virtual(path) || !Clipboard.ContainsFileDropList()) return;
            bool move = false;
            try
            {
                var ms = Clipboard.GetDataObject().GetData("Preferred DropEffect") as MemoryStream;
                if (ms != null) { var bytes = new byte[4]; if (ms.Read(bytes, 0, 4) == 4) move = (BitConverter.ToInt32(bytes, 0) & 2) != 0; }
            }
            catch { }
            Transfer(Clipboard.GetFileDropList().Cast<string>().ToArray(), !move);
            if (move) { try { Clipboard.Clear(); } catch { } }
        }

        void Transfer(string[] sources, bool copy, string folder=null)
        {
            folder=folder??path;
            using (App.Busy())   // a big transfer can take minutes: the watchdog mustn't take it for a hang
                foreach (var src in sources)
                {
                    try
                    {
                        string dest=TransferDestination(src,folder);
                        if (string.Equals(dest, System.IO.Path.GetFullPath(src), StringComparison.OrdinalIgnoreCase)) continue;
                        bool dir = Directory.Exists(src);
                        if (copy) { if (dir) VB.FileSystem.CopyDirectory(src, dest, VB.UIOption.AllDialogs); else VB.FileSystem.CopyFile(src, dest, VB.UIOption.AllDialogs); }
                        else { if (dir) VB.FileSystem.MoveDirectory(src, dest, VB.UIOption.AllDialogs); else VB.FileSystem.MoveFile(src, dest, VB.UIOption.AllDialogs); }
                    }
                    catch (OperationCanceledException) { break; }   // Cancel stops the whole batch, not just this item
                    catch (Exception ex) { Sheet.Tell(host ?? this, "Finder", ex.Message); }
                }
        }

        void OnDragOut(object s, MouseEventArgs e)
        {
            if (dragFrom == null || e.LeftButton != MouseButtonState.Pressed) return;
            if ((e.GetPosition(files) - dragFrom.Value).Length < 8) return;
            dragFrom = null;
            var sel = Selected();
            if (sel.Count == 0) return;
            Dragging = true;
            try { DragDrop.DoDragDrop(files, new DataObject(DataFormats.FileDrop, sel.ToArray()), DragDropEffects.Copy | DragDropEffects.Move | DragDropEffects.Link); }
            finally { Dragging = false; }
        }

        void OnDrop(object s, DragEventArgs e)
        {
            var dropped = e.Data.GetData(DataFormats.FileDrop) as string[];
            if (dropped == null || Virtual(path)) return;
            var target = Under(e.OriginalSource);
            DropInto(dropped, target != null && target.IsDir ? target.Path : path, e);   // dropping onto a folder moves into it
        }

        internal static string TransferDestination(string source,string folder)
        {
            string full=System.IO.Path.GetFullPath(source).TrimEnd('\\'), destination=System.IO.Path.Combine(System.IO.Path.GetFullPath(folder),System.IO.Path.GetFileName(full));
            if(Directory.Exists(full)&&destination.StartsWith(full+"\\",StringComparison.OrdinalIgnoreCase)) throw new IOException("A folder cannot be copied or moved inside itself.");
            return destination;
        }

        internal static DragDropEffects TransferEffect(string[] sources,string folder,DragDropKeyStates keys,DragDropEffects allowed)
        {
            if(sources==null||sources.Length==0||sources.Any(string.IsNullOrWhiteSpace)||string.IsNullOrEmpty(folder)||Virtual(folder)) return DragDropEffects.None;
            try
            {
                bool control=(keys&DragDropKeyStates.ControlKey)!=0,shift=(keys&DragDropKeyStates.ShiftKey)!=0;
                if((keys&DragDropKeyStates.AltKey)!=0||control&&shift) return DragDropEffects.None;
                bool same=sources.All(s=>string.Equals(System.IO.Path.GetPathRoot(s),System.IO.Path.GetPathRoot(folder),StringComparison.OrdinalIgnoreCase));
                var requested=control?DragDropEffects.Copy:shift?DragDropEffects.Move:same?DragDropEffects.Move:DragDropEffects.Copy;
                if((allowed&requested)!=0) return requested;
                if(control||shift) return DragDropEffects.None;
                return (allowed&DragDropEffects.Copy)!=0?DragDropEffects.Copy:allowed&DragDropEffects.Move;
            }
            catch(ArgumentException) { return DragDropEffects.None; }
        }

        // Respect both the source's allowed operations and the modifier keys; never mutate navigation during file dialogs.
        void DropInto(string[] dropped, string folder, DragEventArgs e)
        {
            e.Effects=TransferEffect(dropped,folder,e.KeyStates,e.AllowedEffects); e.Handled=true;
            if(e.Effects!=DragDropEffects.None) Transfer(dropped,e.Effects==DragDropEffects.Copy,folder);
        }

        static SideEntry SideUnder(object source)
        {
            var d = source as DependencyObject;
            while (d != null && !(d is ListBoxItem)) d = d is Visual ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
            return d != null ? ((ListBoxItem)d).DataContext as SideEntry : null;
        }

        // Sidebar folders (and Trash) accept drops too, like the macOS Finder sidebar.
        static bool SideAccepts(SideEntry t)
        {
            return t != null && !t.IsHeader && (t.Path == TrashLocation || (t.Path != null && t.Path != AppsLocation && Directory.Exists(t.Path)));
        }

        void OnContext(object s, MouseButtonEventArgs e)
        {
            var en = Under(e.OriginalSource);
            var cm = new ContextMenu();
            Action<string, Action, bool> add = (text, a, enabled) => { var mi = new MenuItem { Header = text, IsEnabled = enabled }; mi.Click += delegate { a(); }; cm.Items.Add(mi); };
            if (path == TrashLocation)
            {
                if (en != null)
                {
                    if (!files.SelectedItems.Contains(en)) files.SelectedItem = en;
                    add("Open", () => Open(en), true);
                    add("Put Back", () => TrashAct("undelete"), true);
                    add("Delete Immediately…", () => TrashAct("delete"), true);
                    cm.Items.Add(new Separator());
                }
                add("Empty Trash…", EmptyTrash, true);
                cm.IsOpen = true; e.Handled = true; return;
            }
            if (en != null)
            {
                if (!files.SelectedItems.Contains(en)) files.SelectedItem = en;
                add("Open", () => Open(en), true);
                if (en.Path != null && en.Open == null && !en.IsDir) add("Open With…", () => Process.Start("rundll32.exe", "shell32.dll,OpenAs_RunDLL " + Launcher.Quote(new[]{en.Path})), true);
                cm.Items.Add(new Separator());
                if (en.Path != null)
                {
                    add("Get Info", () => SHObjectProperties(new WindowInteropHelper(host??this).Handle, 2, en.Path, null), true);
                    if (en.IsDir && en.Open == null) FolderIconItems(cm, en.Path);
                    add("Show in Explorer", () => Process.Start("explorer.exe", "/select,\"" + en.Path + "\""), true);
                    add("Share…", () => ShareSheet.Share(new WindowInteropHelper(host ?? this).Handle, Selected()), en.Open == null);
                    add("Copy", CopySelection, en.Open == null);
                    if (en.Open == null) add("Rename…", RenameSelection, files.SelectedItems.Count == 1);
                    add("Copy Path", () => Clipboard.SetText(string.Join(Environment.NewLine, Selected().DefaultIfEmpty(en.Path))), true);
                    if (en.Open == null) add("Open in Terminal", () => OpenTerminal(en.IsDir ? en.Path : System.IO.Path.GetDirectoryName(en.Path)), true);
                    if (en.Open == null && VsCode() != null) add("Open in VS Code", () => OpenInCode(en.Path), true);
                    if (en.Open == null) { cm.Items.Add(new Separator()); add("Move to Trash", () => Launcher.Recycle(Selected()), true); }
                    if (en.Open == null) { cm.Items.Add(new Separator()); TagMenu(cm); }
                }
                if (en.Open != null)
                {
                    var app = Apps.All.FirstOrDefault(a => a.Name == en.Name);
                    if (app != null) add("Add to Dock", () => App.Dock.Pin(app), true);
                }
            }
            else if (!Virtual(path))
            {
                files.SelectedItems.Clear();
                add("New Folder", NewFolder, true);
                add("Paste", Paste, Clipboard.ContainsFileDropList());
                cm.Items.Add(new Separator());
                add("Copy Path", () => Clipboard.SetText(path), true);
                add("Open in Terminal", () => OpenTerminal(path), true);
                if (VsCode() != null) add("Open in VS Code", () => OpenInCode(path), true);
                add("Open in Explorer", () => Process.Start("explorer.exe", "/e,\"" + path + "\""), true);
                add("Get Info", () => SHObjectProperties(new WindowInteropHelper(host??this).Handle, 2, path, null), true);
            }
            if (cm.Items.Count > 0) cm.IsOpen = true;
            e.Handled = true;
        }

        // Accept only a single Windows filename. Move never replaces an existing destination.
        public static string RenamePath(string source, string name)
        {
            if (string.IsNullOrWhiteSpace(name) || name == "." || name == ".." || name.IndexOfAny(System.IO.Path.GetInvalidFileNameChars()) >= 0 || name != name.TrimEnd(' ', '.'))
                throw new ArgumentException("Enter a filename without path separators, invalid characters, or a trailing dot or space.");
            string stem = name.Split('.')[0].TrimEnd(' ').ToUpperInvariant();
            if (new[] { "CON", "PRN", "AUX", "NUL", "CLOCK$" }.Contains(stem) ||
                (stem.Length == 4 && (stem.StartsWith("COM") || stem.StartsWith("LPT")) && stem[3] >= '1' && stem[3] <= '9'))
                throw new ArgumentException("That filename is reserved by Windows.");
            string full = System.IO.Path.GetFullPath(source);
            string parent = System.IO.Path.GetDirectoryName(full);
            if (parent == null) throw new ArgumentException("A drive cannot be renamed here.");
            string destination = System.IO.Path.Combine(parent, name);
            if (full == destination) return full;
            if (string.Equals(full, destination, StringComparison.OrdinalIgnoreCase))
            {
                if (!MoveFileEx(full, destination, 0)) throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
            }
            else if (Directory.Exists(full)) Directory.Move(full, destination);
            else File.Move(full, destination);
            return destination;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool MoveFileEx(string source, string destination, uint flags);

        void RenameSelection()
        {
            var en = files.SelectedItem as Entry;
            if (files.SelectedItems.Count != 1 || en == null || en.Open != null || en.Path == null || path == AppsLocation) return;
            int stem = en.IsDir ? en.Name.Length : System.IO.Path.GetFileNameWithoutExtension(en.Name).Length;
            Sheet.Prompt(host ?? this, "Rename “" + en.Name + "”", en.Name, "Rename", text =>
            {
                selectAfterLoad = RenamePath(en.Path, text);
                reloadSoon.Stop(); Load();
                return null;
            }, stem);
        }

        void NewFolder()
        {
            string name = "untitled folder";
            for (int i = 2; Directory.Exists(System.IO.Path.Combine(path, name))||File.Exists(System.IO.Path.Combine(path,name)); i++) name = "untitled folder " + i;
            try { Directory.CreateDirectory(System.IO.Path.Combine(path, name)); selectAfterLoad = System.IO.Path.Combine(path, name); }
            catch (Exception ex) { Sheet.Tell(host ?? this, "Finder", ex.Message); }
        }
    }

    // "Desktop & Dock" preferences.
    // A recreation of macOS System Settings: a searchable sidebar of categories with coloured icons, and a pane of
    // grouped rows. OpenDock's own settings get real panes; the rest open the matching Windows Settings page.
    partial class SettingsWindow : MacWindow
    {
        class Cat { public string Name, Glyph, Color; public Action<StackPanel> Build; }
        class NavRow { public Cat Cat; public Border Box; public TextBlock Label; }

        readonly DispatcherTimer apply = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(220) };
        readonly List<NavRow> rows = new List<NavRow>();
        readonly List<StackPanel> sections = new List<StackPanel>();
        readonly ScrollViewer paneHost = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        readonly TextBlock title = Text("", 15, "Fg", FontWeights.Bold);
        readonly TextBlock subtitle = Text("", 11.5, "FgDim");   // macOS 27: a line under the title, e.g. "Battery Level: 53%"
        readonly List<string> history = new List<string>();
        readonly Button back, forward;
        int at = -1;
        string current;
        Dictionary<string, Action<StackPanel>> sub;

        public SettingsWindow(string start)
        {
            Title = "System Settings";
            Icon = Art.Settings;
            Width = 920; Height = 660; MinWidth = 760; MinHeight = 480;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            apply.Tick += delegate { apply.Stop(); Settings.Apply(); };
            Closing+=(s,e)=>
            {
                if(!apply.IsEnabled) return;
                apply.Stop();
                try { Settings.Apply(); }
                catch(Exception ex) { e.Cancel=true; apply.Start(); Sheet.Tell(this,"Couldn't save settings",ex.Message); }
            };
            Closed+=delegate { apply.Stop(); };

            var cats = new[]
            {
                new[] { C("Wi-Fi", "\uE701", "#0A84FF", WiFi), C("Bluetooth", "\uE702", "#0A84FF", BluetoothPane), C("Network", "\uE774", "#0A84FF", NetworkPane) },
                new[] { C("Notifications", "\uE7E7", "#FF3B30", Notifications), C("Sound", "\uE767", "#FF2D55", Sound), C("Focus", "\uE708", "#5E5CE6", Focus) },
                new[] { C("General", "\uE713", "#8E8E93", General), C("Appearance", "\uE790", "#3A3A3C", Appearance), C("Accessibility", "\uE776", "#0A84FF", Accessibility),
                        C("Control Center", "\uE9E9", "#8E8E93", ControlCenter), C("Desktop & Dock", "\uE7F4", "#3A3A3C", DesktopDock),
                        C("Displays", "\uE7F8", "#0A84FF", Displays), C("Wallpaper", "\uE91B", "#32ADE6", WallpaperPane) },
                new[] { C("Battery", "\uE83F", "#34C759", Battery), C("Lock Screen", "\uE72E", "#3A3A3C", LockScreenPane),
                        C("Privacy & Security", "\uEA18", "#0A84FF", Privacy), C("Users & Groups", "\uE716", "#0A84FF", Users) },
                new[] { C("Keyboard", "\uE765", "#8E8E93", KeyboardPane), C("Mouse", "\uE962", "#8E8E93", MousePane), C("Printers & Scanners", "\uE749", "#8E8E93", Printers) },
            };
            // Panes reached from General, like macOS.
            sub = new Dictionary<string, Action<StackPanel>> { { "About", AboutPane }, { "Storage", Storage }, { "Login Items", LoginItems }, { "Date & Time", DateTimePane }, { "Workspace", WorkspacePane }, { "Updates", Updates }, { "Mac Setup", MacSetupPane } };

            Layout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(250) });
            Layout.ColumnDefinitions.Add(new ColumnDefinition());

            // ----- sidebar -----
            // macOS 27: the sidebar runs edge to edge, flush with the window (as in the Finder)
            var sideHolder = new Grid();
            var sideShadow = new Border { Visibility = Visibility.Collapsed };   // (macOS 26's floating pane cast a shadow; an edge-to-edge one doesn't)
            sideShadow.SetResourceReference(Border.BackgroundProperty, "SidePane");
            var side = new Border { BorderThickness = new Thickness(0, 0, 1, 0) };
            side.SetResourceReference(Border.BackgroundProperty, "SidePane");
            side.SetResourceReference(Border.BorderBrushProperty, "SidePaneEdge");
            var sideGrid = new Grid();
            sideGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(52) });
            sideGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            sideGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            sideGrid.RowDefinitions.Add(new RowDefinition());
            sideGrid.Children.Add(TrafficLights());

            var search = new TextBox { Background = Brushes.Transparent, BorderThickness = new Thickness(0), FontSize = 13, VerticalContentAlignment = VerticalAlignment.Center };
            search.SetResourceReference(ForegroundProperty, "Fg"); search.SetResourceReference(TextBox.CaretBrushProperty, "Fg");
            var ph = Text("Search", 13, "FgDim"); ph.IsHitTestVisible = false;
            var mag = Text("", 12, "FgDim"); mag.FontFamily = Theme.Glyphs; mag.Margin = new Thickness(0, 0, 6, 0);
            var sg = new Grid();
            sg.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            sg.ColumnDefinitions.Add(new ColumnDefinition());
            Grid.SetColumn(ph, 1); Grid.SetColumn(search, 1);
            sg.Children.Add(mag); sg.Children.Add(ph); sg.Children.Add(search);
            // macOS 26: the search field is a capsule of Liquid Glass floating over the list -- the rows scroll
            // underneath it and bend at its rim (GlassSearch below refracts what's really under it).
            sg.Margin = new Thickness(11, 0, 11, 0);
            var searchSheen = new Border { CornerRadius = new CornerRadius(15), IsHitTestVisible = false };
            var searchLayers = new Grid();
            searchLayers.Children.Add(searchSheen); searchLayers.Children.Add(sg);
            var searchBox = new Border { Height = 32, CornerRadius = new CornerRadius(16), Margin = new Thickness(10, 0, 10, 0), Child = searchLayers, BorderThickness = new Thickness(1), VerticalAlignment = VerticalAlignment.Top,
                Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 12, ShadowDepth = 2, Direction = 270, Opacity = 0.16 } };
            searchBox.SetResourceReference(Border.BackgroundProperty, "Field");
            Panel.SetZIndex(searchBox, 2);
            search.TextChanged += delegate { ph.Visibility = search.Text.Length == 0 ? Visibility.Visible : Visibility.Hidden; Filter(search.Text.Trim()); };
            // Enter opens the best match; Esc clears the search.
            search.KeyDown += (s, e) => { if (e.Key == Key.Enter) { OpenFirstResult(); e.Handled = true; } else if (e.Key == Key.Escape && search.Text.Length > 0) { search.Text = ""; e.Handled = true; } };
            // Ctrl+F jumps to the search field (Cmd+F on a Mac).
            PreviewKeyDown += (s, e) => { if (e.Key == Key.F && (Keyboard.Modifiers & ModifierKeys.Control) != 0) { search.Focus(); search.SelectAll(); e.Handled = true; } };
            Grid.SetRow(searchBox, 1);
            sideGrid.Children.Add(searchBox);

            // the account card and the list scroll together, under the search field (which they start below)
            var card = UserCard(() => Show("Users & Groups", true));
            var nav = new StackPanel { Margin = new Thickness(10, 42, 10, 16) };
            card.Margin = new Thickness(0, 0, 0, 10);
            nav.Children.Add(card);
            foreach (var group in cats)
            {
                var sec = new StackPanel { Margin = new Thickness(0, 0, 0, 12) };
                foreach (var c in group) sec.Children.Add(NavItem(c));
                sections.Add(sec);
                nav.Children.Add(sec);
            }
            var navScroll = new ScrollViewer { Content = nav, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden };   // macOS: scrolls, no bar
            // rows fade away as they pass up behind the field, instead of poking out above it
            var fade = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 12), MappingMode = BrushMappingMode.Absolute };
            fade.GradientStops.Add(new GradientStop(Color.FromArgb(0, 0, 0, 0), 0)); fade.GradientStops.Add(new GradientStop(Color.FromArgb(0, 0, 0, 0), 0.2)); fade.GradientStops.Add(new GradientStop(Colors.Black, 1));
            navScroll.OpacityMask = fade;
            Grid.SetRow(navScroll, 1); Grid.SetRowSpan(navScroll, 3);
            sideGrid.Children.Add(navScroll);
            GlassSearch(searchBox, searchSheen, navScroll, side);
            side.Child = sideGrid;
            sideHolder.Children.Add(sideShadow); sideHolder.Children.Add(side);
            Layout.Children.Add(sideHolder);

            // ----- pane -----
            var main = new Grid();
            main.RowDefinitions.Add(new RowDefinition { Height = new GridLength(52) });
            main.RowDefinitions.Add(new RowDefinition());
            var head = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(16, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            back = Arrow("", () => Go(-1));
            forward = Arrow("", () => Go(1));
            title.Margin = new Thickness(12, 0, 0, 0);
            // macOS 26: back and forward share one glass capsule, a hairline between them
            var arrows = new StackPanel { Orientation = Orientation.Horizontal };
            var divider = new Border { Width = 1, Height = 16, VerticalAlignment = VerticalAlignment.Center };
            divider.SetResourceReference(Border.BackgroundProperty, "MenuSep");
            arrows.Children.Add(back); arrows.Children.Add(divider); arrows.Children.Add(forward);
            var arrowPill = new Border { Child = arrows, CornerRadius = new CornerRadius(17), Height = 34, Padding = new Thickness(4, 0, 4, 0), BorderThickness = new Thickness(1),
                Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 10, ShadowDepth = 1, Direction = 270, Opacity = 0.10 } };
            arrowPill.SetResourceReference(Border.BackgroundProperty, "SidePane");
            arrowPill.SetResourceReference(Border.BorderBrushProperty, "SidePaneEdge");
            // the title, with macOS 27's subtitle line under it where the pane has something to say at a glance
            var titles = new StackPanel { Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            title.Margin = new Thickness(0);
            subtitle.Visibility = Visibility.Collapsed; subtitle.Margin = new Thickness(0, -1, 0, 0);
            titles.Children.Add(title); titles.Children.Add(subtitle);
            head.Children.Add(arrowPill); head.Children.Add(titles);
            main.Children.Add(head);
            Grid.SetRow(paneHost, 1);
            main.Children.Add(paneHost);
            Grid.SetColumn(main, 1);
            Layout.Children.Add(main);

            Show(start ?? "Desktop & Dock", true);
        }

        static Cat C(string name, string glyph, string color, Action<StackPanel> build) { return new Cat { Name = name, Glyph = glyph, Color = color, Build = build }; }

        // Makes `box` a piece of Liquid Glass over `under` (the scrolling list): what's really beneath it is drawn to
        // a picture, lightly frosted, bent at the rim by the same lens as the Dock and Control Center, and shown
        // under a tint, a corner-lit rim and a sheen. Redone whenever the list scrolls, resizes or changes.
        Action refreshSearchGlass;
        void GlassSearch(Border box, Border sheen, ScrollViewer under, Border pane)
        {
            bool busy = false;
            Action draw = () =>
            {
                if (busy || !box.IsVisible || under.ActualWidth < 2 || under.ActualHeight < 2 || box.ActualWidth < 2) return;
                busy = true;
                try
                {
                    double k = App.Dpi;
                    // the strip of the list around the field (a margin each way, for the lens to look past the rim)
                    var at = box.TransformToVisual(under).Transform(new Point(0, 0));
                    const double m = 24;
                    var strip = new Rect(at.X - m, at.Y - m, box.ActualWidth + 2 * m, box.ActualHeight + 2 * m);
                    int w = Math.Max(1, (int)Math.Round(strip.Width * k)), h = Math.Max(1, (int)Math.Round(strip.Height * k));
                    // the list as it's drawn right now (clipped to its viewport, faded at the top), then the strip cut
                    // out of it over the sidebar's own colour
                    var off = VisualTreeHelper.GetOffset(under);
                    int lw = Math.Max(1, (int)Math.Ceiling((off.X + under.ActualWidth) * k)), lh2 = Math.Max(1, (int)Math.Ceiling((off.Y + strip.Bottom) * k));
                    var list = new RenderTargetBitmap(lw, lh2, 96 * k, 96 * k, PixelFormats.Pbgra32);
                    list.Render(under);
                    var dv = new DrawingVisual();
                    using (var dc = dv.RenderOpen())
                    {
                        var all = new Rect(0, 0, strip.Width, strip.Height);
                        dc.DrawRectangle((Brush)FindResource("WinBg"), null, all);
                        dc.DrawRectangle(pane.Background, null, all);
                        dc.PushClip(new RectangleGeometry(all));
                        dc.DrawImage(list, new Rect(-(off.X + strip.X), -(off.Y + strip.Y), lw / k, lh2 / k));
                        dc.Pop();
                    }
                    var rtb = new RenderTargetBitmap(w, h, 96 * k, 96 * k, PixelFormats.Pbgra32);
                    rtb.Render(dv);
                    var px = new byte[w * h * 4]; rtb.CopyPixels(px, w * 4, 0);
                    if (Liquid.Own)
                    {
                        var own = Liquid.Pane(px, w, h, new Rect(m * k, m * k, box.ActualWidth * k, box.ActualHeight * k), box.ActualHeight / 2 * k, k, global::Atlas.GlassLook.Regular, Theme.Dark);
                        Liquid.Bare(box);
                        box.Background = Liquid.Tinted(own, !Theme.Dark, Theme.B(Theme.Dark ? "#24FFFFFF" : "#73FFFFFF"));
                        return;
                    }
                    Icons.BoxBlur(px, w, h, Math.Max(1, (int)Math.Round(3 * k)), 3);   // frosted enough to read "Search" over the rows passing under it
                    double lh, la;
                    Liquid.Strength(box.ActualHeight, out lh, out la);
                    var lens = Liquid.Smear(Liquid.Lens(px, w, h, new Rect(m * k, m * k, box.ActualWidth * k, box.ActualHeight * k), box.ActualHeight / 2 * k, lh * k, la * Liquid.Pull * k, false, 0, 1.5, 0, 1, Liquid.Falloff), box.ActualHeight / 2 * k, lh * k, Liquid.RimSmear * k);
                    box.Background = Glass.Slice(lens, new Rect(0, 0, 1, 1), Theme.B(Theme.Dark ? "#24FFFFFF" : "#73FFFFFF"));
                }
                catch (Exception ex) { App.Log(ex); }
                finally { busy = false; }
            };
            Action look = () =>
            {
                // the rim catches light at the top-left and bottom-right; the sheen fades down from the top
                var rim = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 1) };
                string[] c = Theme.Dark ? new[] { "#B3FFFFFF", "#40FFFFFF", "#0DFFFFFF", "#40FFFFFF", "#A6FFFFFF" } : new[] { "#F2FFFFFF", "#80FFFFFF", "#33FFFFFF", "#80FFFFFF", "#E6FFFFFF" };
                double[] stops = { 0, 0.22, 0.5, 0.78, 1 };
                for (int i = 0; i < c.Length; i++) rim.GradientStops.Add(new GradientStop(Hex(c[i]), stops[i]));
                rim.Freeze();
                box.BorderBrush = rim;
                sheen.Background = Liquid.Reflections ? new LinearGradientBrush(Hex(Theme.Dark ? "#2EFFFFFF" : "#80FFFFFF"), Hex("#00FFFFFF"), 90) : null;
                draw();
            };
            Action later = () => Dispatcher.BeginInvoke(draw, DispatcherPriority.Loaded);
            refreshSearchGlass = later;
            bool drawQueued = false;   // a wheel notch can fire several scroll events a frame: one redraw per frame is plenty
            under.ScrollChanged += delegate { if (drawQueued) return; drawQueued = true; Dispatcher.BeginInvoke(new Action(() => { drawQueued = false; draw(); }), DispatcherPriority.Render); };
            box.SizeChanged += delegate { later(); };
            Loaded += delegate { look(); };
            Action themed = () => Dispatcher.BeginInvoke(look, DispatcherPriority.Loaded);
            Theme.Changed += themed;
            Closed += delegate { Theme.Changed -= themed; };
        }

        static FrameworkElement UserCard(Action open)
        {
            string who = System.Security.Principal.WindowsIdentity.GetCurrent().Name;
            who = who.Substring(who.IndexOf('\\') + 1);
            string initials = string.Concat(who.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries).Take(2).Select(w => char.ToUpper(w[0]).ToString()));
            var avatar = new Border { Width = 36, Height = 36, CornerRadius = new CornerRadius(18), Background = new LinearGradientBrush(Hex("#A8A8B0"), Hex("#6E6E76"), 90), Margin = new Thickness(0, 0, 10, 0) };
            avatar.Child = new TextBlock { Text = initials, Foreground = Brushes.White, FontSize = 14, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            var names = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            names.Children.Add(Text(who, 13, "Fg", FontWeights.SemiBold));
            names.Children.Add(Text("Windows Account", 11, "FgDim"));
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(avatar); row.Children.Add(names);
            var box = new Border { Child = row, Padding = new Thickness(8, 6, 8, 6), Margin = new Thickness(10, 0, 10, 10), CornerRadius = new CornerRadius(8), Cursor = Cursors.Hand, Background = Brushes.Transparent };
            box.MouseEnter += delegate { box.SetResourceReference(Border.BackgroundProperty, "Hover"); };
            box.MouseLeave += delegate { box.Background = Brushes.Transparent; };
            box.MouseLeftButtonUp += delegate { open(); };
            return box;
        }

        static Color Hex(string hex) { return (Color)ColorConverter.ConvertFromString(hex); }

        static Color Lighter(string hex)
        {
            var c = Hex(hex);
            return Color.FromRgb((byte)(c.R + (255 - c.R) * 0.25), (byte)(c.G + (255 - c.G) * 0.25), (byte)(c.B + (255 - c.B) * 0.25));
        }

        Border NavItem(Cat c)
        {
            var tile = new Border { Width = 22, Height = 22, CornerRadius = new CornerRadius(6), Background = new LinearGradientBrush(Lighter(c.Color), Hex(c.Color), 90), Margin = new Thickness(0, 0, 9, 0) };
            tile.Child = new TextBlock { Text = c.Glyph, FontFamily = Theme.Glyphs, FontSize = 12, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            var label = Text(c.Name, 13, "Fg");
            DockPanel.SetDock(tile, Dock.Left);
            var dp = new DockPanel();
            dp.Children.Add(tile); dp.Children.Add(label);
            var box = new Border { Child = dp, Padding = new Thickness(7, 5, 8, 5), CornerRadius = new CornerRadius(9), Background = Brushes.Transparent, Cursor = Cursors.Hand };
            rows.Add(new NavRow { Cat = c, Box = box, Label = label });
            box.MouseEnter += delegate { if (current != c.Name) box.SetResourceReference(Border.BackgroundProperty, "Hover"); };
            box.MouseLeave += delegate { if (current != c.Name) box.Background = Brushes.Transparent; };
            box.MouseLeftButtonUp += delegate { Show(c.Name, true); };
            return box;
        }

        Button Arrow(string glyph, Action a)
        {
            var t = Text(glyph, 13, "Fg"); t.FontFamily = Theme.Glyphs;
            var b = new Button { Content = t, Style = (Style)Application.Current.Resources["Flat"], Width = 28, Height = 28, Padding = new Thickness(0) };
            b.Click += delegate { a(); };
            WindowChrome.SetIsHitTestVisibleInChrome(b, true);
            return b;
        }

        // The line under a pane's title (macOS 27), or "" for none.
        static string Subtitle(string pane)
        {
            try
            {
                if (pane == "Battery")
                {
                    Native.SYSTEM_POWER_STATUS ps;
                    if (!Native.GetSystemPowerStatus(out ps)) return "";
                    if (ps.BatteryFlag == 128 || ps.BatteryFlag == 255 || ps.BatteryLifePercent > 100) return "Power Adapter";
                    return "Battery Level: " + ps.BatteryLifePercent + "%" + (ps.ACLineStatus == 1 ? " · Charging" : "");
                }
                if (pane == "Wi-Fi" || pane == "Network")
                {
                    bool wifi = false, wired = false;
                    foreach (var n in System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces())
                    {
                        if (n.OperationalStatus != System.Net.NetworkInformation.OperationalStatus.Up) continue;
                        if (n.NetworkInterfaceType == System.Net.NetworkInformation.NetworkInterfaceType.Wireless80211) wifi = true;
                        else if (n.NetworkInterfaceType == System.Net.NetworkInformation.NetworkInterfaceType.Ethernet || n.NetworkInterfaceType == System.Net.NetworkInformation.NetworkInterfaceType.GigabitEthernet) wired = true;
                    }
                    return wifi && wired ? "Connected · Wi-Fi and Ethernet" : wifi ? "Connected · Wi-Fi" : wired ? "Connected · Ethernet" : "Not connected";
                }
            }
            catch { }
            return "";
        }

        // Opens a pane; record = add it to the back/forward history.
        public void Show(string name, bool record)
        {
            Action<StackPanel> build;
            var row = rows.FirstOrDefault(r => r.Cat.Name == name);
            if (row == null && name != null && sub.TryGetValue(name, out build)) row = rows.First(r => r.Cat.Name == "General");   // a General sub-pane
            else { if (row == null) row = rows.First(r => r.Cat.Name == "Desktop & Dock"); name = row.Cat.Name; build = row.Cat.Build; }
            current = name;
            showingResults = false;
            if (record && (at < 0 || history[at] != current))
            {
                history.RemoveRange(at + 1, history.Count - at - 1);
                history.Add(current);
                at = history.Count - 1;
            }
            foreach (var r in rows)
            {
                bool sel = r == row;
                if (sel) r.Box.SetResourceReference(Border.BackgroundProperty, "Accent"); else r.Box.Background = Brushes.Transparent;
                if (sel) r.Label.Foreground = Brushes.White; else r.Label.SetResourceReference(TextBlock.ForegroundProperty, "Fg");
                r.Label.FontWeight = sel ? FontWeights.SemiBold : FontWeights.Normal;   // the chosen row is bold, as on a Mac
            }
            if (refreshSearchGlass != null) refreshSearchGlass();   // the chosen row may be under the glass
            title.Text = current;
            subtitle.Text = Subtitle(current);
            subtitle.Visibility = subtitle.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            Title = current;
            App.QueueRefresh();
            back.IsEnabled = at > 0; back.Opacity = at > 0 ? 1 : 0.35;
            forward.IsEnabled = at < history.Count - 1; forward.Opacity = forward.IsEnabled ? 1 : 0.35;
            var body = new StackPanel { Margin = new Thickness(24, 0, 24, 28) };
            build(body);
            bool newPane = shownPane != current; shownPane = current;
            paneHost.Content = body;
            paneHost.ScrollToTop();
            if (newPane && IsLoaded) Motion.Enter(paneHost);   // (a pane that only refreshes itself stays put)
        }
        string shownPane;

        void Go(int step)
        {
            int to = at + step;
            if (to < 0 || to >= history.Count) return;
            at = to;
            Show(history[at], false);
        }

        // ----- panes -----

        void General(StackPanel body)
        {
            var about = Group(body);
            var info = new StackPanel { Margin = new Thickness(0, 6, 0, 6) };
            info.Children.Add(Text("GlassDock", 20, "Fg", FontWeights.Bold));
            var sub = Text("A free, open-source macOS-style desktop for Windows.", 13, "FgDim"); sub.Margin = new Thickness(0, 4, 0, 2);
            info.Children.Add(sub);
            info.Children.Add(Text("MIT License", 11.5, "FgDim"));
            Row(about, info);
            var links = new StackPanel { Orientation = Orientation.Horizontal };
            links.Children.Add(Pill("View on GitHub", () => Launcher.Shell("https://github.com/leemadov/OpenDock")));
            Row(about, links);

            body.Children.Add(new Border { Height = 16 });
            var nav = Group(body);
            NavLink(nav, "Mac Setup", "\uE771", "#0A84FF", "Mac Setup");
            NavLink(nav, "Desktop Scenes & Dock Studio", "\uE713", "#0A84FF", "Workspace");
            NavLink(nav, "Software Update", "\uE777", "#0A84FF", "Updates");
            NavLink(nav, "About", "\uE977", "#8E8E93", "About");
            NavLink(nav, "Storage", "\uEDA2", "#8E8E93", "Storage");
            NavLink(nav, "Login Items", "\uE7E8", "#8E8E93", "Login Items");
            NavLink(nav, "Date & Time", "\uE787", "#8E8E93", "Date & Time");

            body.Children.Add(Heading("Keyboard Shortcuts"));
            var keys = Group(body);
            AddSwitch(keys, "Spotlight (Alt+Space)", Settings.Spotlight, v => Settings.Spotlight = v);
            AddSwitch(keys, "App switcher (Alt+Tab)", Settings.AppSwitcher, v => Settings.AppSwitcher = v);
            AddSwitch(keys, "Screenshots (Ctrl+Shift+3 screen, 4 area, 5 toolbar)", Settings.ScreenshotKeys, v => Settings.ScreenshotKeys = v);
            InfoRow(keys, "Quick Look", "Select a file in Finder and press Space");
            InfoRow(keys, "New window of an app", "Middle-click or Shift+click its Dock icon");
        }

        void Appearance(StackPanel body)
        {
            var look = Group(body);
            var cards = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 4) };
            string[] modes = { "Auto", "Light", "Dark" };
            for (int i = 0; i < 3; i++)
            {
                int mode = i;
                bool sel = Settings.Appearance == mode;
                var preview = new Border { Width = 96, Height = 64, CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(2.5), ClipToBounds = true };
                if (sel) preview.SetResourceReference(Border.BorderBrushProperty, "Accent"); else preview.SetResourceReference(Border.BorderBrushProperty, "MenuSep");
                preview.Background = mode == 1 ? new SolidColorBrush(Hex("#E8E8ED")) : mode == 2 ? new SolidColorBrush(Hex("#1C1C1E"))
                    : (Brush)new LinearGradientBrush(new GradientStopCollection { new GradientStop(Hex("#E8E8ED"), 0.5), new GradientStop(Hex("#1C1C1E"), 0.5) }, new Point(0, 0), new Point(1, 0));
                var win = new Border { Width = 52, Height = 34, CornerRadius = new CornerRadius(4), Margin = new Thickness(10, 10, 0, 0), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
                    Background = new SolidColorBrush(Hex(mode == 2 ? "#3A3A3C" : "#FFFFFF")) };
                var dots = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(4, 4, 0, 0) };
                foreach (var dc in new[] { "#FF5F57", "#FEBC2E", "#28C840" }) dots.Children.Add(new Ellipse { Width = 4, Height = 4, Fill = new SolidColorBrush(Hex(dc)), Margin = new Thickness(0, 0, 2, 0) });
                win.Child = dots;
                preview.Child = win;
                var label = Text(modes[i], 12, sel ? "Fg" : "FgDim", sel ? FontWeights.SemiBold : FontWeights.Normal);
                label.HorizontalAlignment = HorizontalAlignment.Center; label.Margin = new Thickness(0, 6, 0, 0);
                var card = new StackPanel { Margin = new Thickness(18, 0, 0, 0), Cursor = Cursors.Hand, Background = Brushes.Transparent };
                card.Children.Add(preview); card.Children.Add(label);
                card.MouseLeftButtonUp += delegate { Settings.Appearance = mode; Settings.Save(); Theme.Refresh(); Show("Appearance", false); };
                cards.Children.Add(card);
            }
            var g = new DockPanel();
            var name = Text("Appearance", 13, "Fg"); name.VerticalAlignment = VerticalAlignment.Top; name.Margin = new Thickness(0, 4, 0, 0);
            DockPanel.SetDock(cards, Dock.Right);
            g.Children.Add(cards); g.Children.Add(name);
            Row(look, g);

            // macOS 27: one slider for how see-through every glass surface is.
            var lg = new Grid();
            lg.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(150) });
            lg.ColumnDefinitions.Add(new ColumnDefinition());
            var lgName = Text("Liquid Glass", 13, "Fg"); lgName.VerticalAlignment = VerticalAlignment.Top; lgName.Margin = new Thickness(0, 4, 0, 0);
            lg.Children.Add(lgName);
            var lgRight = new StackPanel();
            var lgSlider = new Slider { Minimum = 0, Maximum = 100, Value = Settings.GlassTint };
            // macOS 27: a live preview over your wallpaper -- a toolbar's glass buttons, clearer or more tinted as you slide
            var glassPreview = GlassPreview();
            lgRight.Children.Add(glassPreview.Item1);
            glassPreview.Item2(Settings.GlassTint);
            lgSlider.ValueChanged += delegate { Settings.GlassTint = (int)Math.Round(lgSlider.Value); glassPreview.Item2(Settings.GlassTint); apply.Stop(); apply.Start(); };
            var ends = new DockPanel();
            var tinted = Text("Tinted", 11, "FgDim"); DockPanel.SetDock(tinted, Dock.Right);
            ends.Children.Add(tinted); ends.Children.Add(Text("Clear", 11, "FgDim"));
            lgRight.Children.Add(lgSlider); lgRight.Children.Add(ends);
            Grid.SetColumn(lgRight, 1);
            lg.Children.Add(lgRight);
            Row(look, lg);

            body.Children.Add(Heading("Folder icons"));
            var folderIcons = Group(body);
            AddSwitch(folderIcons, "Show Finder's folder colours and symbols in Windows too", Settings.FolderIconsInWindows, v =>
            {
                Settings.FolderIconsInWindows = v;
                if (!v) FolderIcons.ResetAll();   // every folder GlassDock changed goes back to Windows' own icon
            });
            Note(body, "On the desktop and in Explorer, folders you colour or give a symbol in Finder get the same icon. Or right-click any folder in Finder > Set Folder Icon to use a picture of your own. Windows' own icon comes back with Reset Folder Icon, or when you turn this off.");

            body.Children.Add(Heading("Windows"));
            var corners = Group(body);
            // small GlassDock windows (Finder, Settings...) get a macOS-sized corner; 8 is Windows 11's own
            AddSlider(corners, "Window corner radius (small windows)", 8, 36, Settings.WindowCorner, v => Settings.WindowCorner = (int)Math.Round(v));
            AddSwitch(corners, "Round other apps' windows too", Settings.RoundOtherWindows, v => Settings.RoundOtherWindows = v);
            AddSwitch(corners, "Smooth edges and shadow (new)", Settings.SmoothCorners, v => Settings.SmoothCorners = v);
            Note(body, "Windows get this corner radius, like macOS. 8 is Windows 11's own, with its shadow. Rounded windows lose their drop shadow and their edge is stepped, unless smooth edges and shadow are on: then GlassDock draws both behind other apps' windows. A window has Windows' own corners while you resize it. Maximized and full-screen windows, and apps running as administrator, are left alone. Turn it off and every window goes back exactly as it was.");

            body.Children.Add(Heading("Icons"));
            var icons = Group(body);
            AddSwitch(icons, "Uniform icon tiles", Settings.IconTiles, v => Settings.IconTiles = v);
            // macOS 26/27 icon style: Default, or Tinted -- every Dock icon in one colour.
            var style = new ComboBox { MinWidth = 180, ItemsSource = new[] { "Default", "Tinted (one color)", "Clear (Liquid Glass)", "Liquid Glass (colors)" }, SelectedIndex = Math.Max(0, Math.Min(3, Settings.IconStyle)) };
            var swatches = new WrapPanel { Margin = new Thickness(0, 2, 0, 2) };
            Action paint = null;
            paint = () =>
            {
                swatches.Children.Clear();
                // "Wallpaper": every icon takes a different colour from the wallpaper, sweeping through all of them.
                bool wallSel = string.Equals(Settings.IconTint, IconLook.WallpaperTint, StringComparison.OrdinalIgnoreCase);
                var wallColors = IconLook.Palette();
                var sweep = new LinearGradientBrush { StartPoint = new Point(0, 0.5), EndPoint = new Point(1, 0.5) };
                for (int i = 0; i < wallColors.Length; i++) sweep.GradientStops.Add(new GradientStop(wallColors[i], wallColors.Length == 1 ? 0 : i / (double)(wallColors.Length - 1)));
                var wallBtn = new Border { Height = 22, CornerRadius = new CornerRadius(11), Padding = new Thickness(10, 0, 10, 0), Margin = new Thickness(0, 0, 12, 0), Cursor = Cursors.Hand,
                    Background = sweep, BorderThickness = new Thickness(wallSel ? 2.5 : 0), ToolTip = "Match the wallpaper: each icon gets one of its colors",
                    Child = new TextBlock { Text = "Wallpaper", FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center,
                        Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 3, ShadowDepth = 0, Opacity = 0.7 } } };
                wallBtn.SetResourceReference(Border.BorderBrushProperty, "Fg");
                wallBtn.MouseLeftButtonUp += delegate { Settings.IconTint = IconLook.WallpaperTint; Settings.IconStyle = 1; style.SelectedIndex = 1; paint(); apply.Stop(); apply.Start(); };
                swatches.Children.Add(wallBtn);
                for (int i = 0; i < IconLook.Colors.Length; i++)
                {
                    string hex = IconLook.Colors[i];
                    bool sel = string.Equals(hex, Settings.IconTint, StringComparison.OrdinalIgnoreCase);
                    var dot = new Border { Width = 22, Height = 22, CornerRadius = new CornerRadius(11), Margin = new Thickness(0, 0, 9, 0), Cursor = Cursors.Hand, ToolTip = IconLook.Names[i],
                        Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex)), BorderThickness = new Thickness(sel ? 2.5 : 0) };
                    dot.SetResourceReference(Border.BorderBrushProperty, "Fg");
                    dot.MouseLeftButtonUp += delegate { Settings.IconTint = hex; Settings.IconStyle = 1; style.SelectedIndex = 1; paint(); apply.Stop(); apply.Start(); };
                    swatches.Children.Add(dot);
                }
                swatches.Opacity = Settings.IconStyle == 1 ? 1 : 0.45;
            };
            paint();
            Tuple<FrameworkElement, Action> styleTiles = null;
            AddChoice(icons, "Dock icon style", style, () => { Settings.IconStyle = style.SelectedIndex; paint(); if (styleTiles != null) styleTiles.Item2(); });
            // macOS 27's "Icon & widget style": the choices as pictures you click
            styleTiles = StyleTiles(style);
            Row(icons, styleTiles.Item1);
            var tintRow = new DockPanel();
            DockPanel.SetDock(swatches, Dock.Right);
            tintRow.Children.Add(swatches); tintRow.Children.Add(Text("Icon color", 13, "Fg"));
            Row(icons, tintRow);
            // With Tinted icons: widgets, Finder's folders and highlights take the same colour, like macOS Tinted.
            AddSwitch(icons, "One color everywhere (widgets, folders, highlights)", Settings.OneColor, v => Settings.OneColor = v);
        }

        void ControlCenter(StackPanel body)
        {
            var bar = Group(body);
            AddSwitch(bar, "Show menu bar", Settings.ShowMenuBar, v => { Settings.ShowMenuBar = v; App.MenuBar.SetShown(v); });
            AddSlider(bar, "Menu bar height", 24, 48, Settings.MenuBarHeight, v => Settings.MenuBarHeight = (int)Math.Round(v));
            AddSwitch(bar, "Dynamic Island", Settings.DynamicIsland, v => Settings.DynamicIsland = v);
            InfoRow(bar, "Background Apps", "Click ^ in the menu bar");

            body.Children.Add(Heading("More"));
            var more = Group(body);
            NavLink(more, "Notifications", "\uE7E7", "#FF3B30", "Notifications");
            NavLink(more, "Sound", "\uE767", "#FF2D55", "Sound");
            NavLink(more, "Date & Time", "\uE787", "#8E8E93", "Date & Time");
        }

        void DesktopDock(StackPanel body)
        {
            body.Children.Add(Heading("Dock"));
            var dock = Group(body);
            var positions = new ComboBox { MinWidth = 180, ItemsSource = new[] { "Bottom", "Left", "Right" }, SelectedIndex = Math.Max(0, Math.Min(2, Settings.DockPosition)) };
            AddChoice(dock, "Position on screen", positions, () => Settings.DockPosition = positions.SelectedIndex);
            var screens = Sys.Screens();
            var display = new ComboBox { MinWidth = 180 };
            display.Items.Add("Follow main display");
            foreach (var screen in screens) display.Items.Add(screen.Device + (screen.Primary ? " (Main)" : ""));
            int selected = screens.FindIndex(s => s.Device == Settings.DisplayDevice);
            display.SelectedIndex = selected < 0 ? 0 : selected + 1;
            AddSwitch(dock, "Use GlassDock's desktop icons and right-click menu (hide them all from the menu)", Settings.CustomDesktop, v => Settings.CustomDesktop = v);
            AddSwitch(dock, "Show Dock on every display", Settings.DockOnAllDisplays, v => Settings.DockOnAllDisplays = v);
            AddChoice(dock, "Menu bar / single Dock display", display, () => Settings.DisplayDevice = display.SelectedIndex == 0 ? "" : screens[display.SelectedIndex - 1].Device);
            AddSwitch(dock, "Live glass (hides windows from screen capture)", Settings.LiveGlass, v => Settings.LiveGlass = v);
            // GlassDock shows in screenshots, Remote Desktop and the Snipping Tool by itself; this is for other remote-control and sharing apps
            AddSwitch(dock, "Always show GlassDock in screen sharing and remote control", Settings.ShowInCaptures, v => Settings.ShowInCaptures = v);
            // Finder as the PC's file manager: folders, drives and Win+E open in Finder (your account only; off undoes it exactly)
            AddSwitch(dock, "Open folders in Finder instead of File Explorer (and Win+E)", FinderDefault.IsOn, v => { try { FinderDefault.Set(v); } catch (Exception ex) { App.Log(ex); } }, false);
            AddSlider(dock, "Size", 36, 96, Settings.IconSize, v => Settings.IconSize = (int)v);
            AddSlider(dock, "Spacing between apps", 0, 16, Settings.DockSpacing, v => Settings.DockSpacing = (int)Math.Round(v));
            AddSwitch(dock, "Magnification", Settings.Magnify, v => Settings.Magnify = v);
            AddSlider(dock, "Magnified size", 48, 160, Settings.MagnifySize, v => Settings.MagnifySize = (int)v);
            AddSwitch(dock, "Automatically hide and show the Dock", Settings.AutoHide, v => Settings.AutoHide = v);
            AddSwitch(dock, "Animate opening applications", Settings.Bounce, v => Settings.Bounce = v);
            AddSwitch(dock, "Show indicators for open applications", Settings.Indicators, v => Settings.Indicators = v);
            AddSwitch(dock, "Show open apps that aren't in the Dock", Settings.ShowRunning, v => { Settings.ShowRunning = v; App.QueueRefresh(); });

            // macOS desktop widgets: which ones, and the weather's city.
            body.Children.Add(Heading("Widgets"));
            var wg = Group(body);
            AddSwitch(wg, "Show widgets on the desktop", Settings.Widgets, v => Settings.Widgets = v);
            var chosen = Widgets.List;
            for (int i = 0; i < Widgets.Kinds.Length; i++)
            {
                var kind = Widgets.Kinds[i];
                if (kind == "battery" && !Widgets.HasBattery && !chosen.Contains(kind)) continue;
                AddSwitch(wg, Widgets.Names[i], chosen.Contains(kind), v => Widgets.Set(kind, v));
            }
            var cityRow = new DockPanel();
            var place = Weather.Place;
            var cityBox = new TextBox { Width = 170, Text = place != null ? place.Name : "", Padding = new Thickness(6, 3, 6, 3), BorderThickness = new Thickness(0), VerticalAlignment = VerticalAlignment.Center };
            cityBox.SetResourceReference(BackgroundProperty, "Field"); cityBox.SetResourceReference(ForegroundProperty, "Fg"); cityBox.SetResourceReference(TextBox.CaretBrushProperty, "Fg");
            var found = Text(place != null ? "" : "Type a city", 12, "FgDim"); found.Margin = new Thickness(10, 0, 10, 0);
            Action look = () => { if (cityBox.Text.Trim().Length == 0) return; found.Text = "Looking…"; Weather.Find(cityBox.Text, name => found.Text = name ?? "Couldn't find that city"); };
            var setCity = Pill("Set", look);
            cityBox.KeyDown += (s, e) => { if (e.Key == Key.Enter) look(); };
            DockPanel.SetDock(setCity, Dock.Right); DockPanel.SetDock(cityBox, Dock.Right); DockPanel.SetDock(found, Dock.Right);
            cityRow.Children.Add(setCity); cityRow.Children.Add(cityBox); cityRow.Children.Add(found);
            cityRow.Children.Add(Text("Weather location", 13, "Fg"));
            Row(wg, cityRow);
            var unit = new ComboBox { MinWidth = 180, ItemsSource = new[] { "Automatic (by region)", "Celsius (°C)", "Fahrenheit (°F)" }, SelectedIndex = Math.Max(0, Math.Min(2, Settings.WeatherUnit)) };
            AddChoice(wg, "Temperature", unit, () => Settings.WeatherUnit = unit.SelectedIndex);
            var resetRow = new DockPanel();
            var reset = Pill("Reset Positions", Widgets.ResetPositions);
            DockPanel.SetDock(reset, Dock.Right);
            resetRow.Children.Add(reset); resetRow.Children.Add(Text("Drag widgets to move them; right-click one to remove it.", 12, "FgDim"));
            Row(wg, resetRow);

            // Every window animation can be turned off here, each on its own.
            body.Children.Add(Heading("Window Animations"));
            var anim = Group(body);
            AddSwitch(anim, "Animate windows opening", Settings.OpenAnimation, v => Settings.OpenAnimation = v);
            AddSwitch(anim, "Animate windows closing", Settings.CloseAnimation, v => Settings.CloseAnimation = v);
            AddSwitch(anim, "Animate minimizing, restoring and maximizing", Settings.MinimizeAnimation, v => Settings.MinimizeAnimation = v);
            var effect = new ComboBox { MinWidth = 180, ItemsSource = new[] { "Genie effect", "Scale effect" }, SelectedIndex = Math.Max(0, Math.Min(1, Settings.MinimizeEffect)) };
            AddChoice(anim, "Minimize windows using", effect, () => Settings.MinimizeEffect = effect.SelectedIndex);
            AddSwitch(anim, "Also animate other apps' windows", Settings.AppGenie, v => Settings.AppGenie = v);

            body.Children.Add(Heading("Desktop"));
            var desk = Group(body);
            AddSwitch(desk, "Hide the Windows taskbar", Settings.HideTaskbar, v => { Settings.HideTaskbar = v; if (v) Taskbar.Hide(); else Taskbar.Restore(); });
            NavLink(desk, "Wallpaper", "\uE91B", "#32ADE6", "Wallpaper");

            body.Children.Add(Heading("Windows"));
            var wins = Group(body);
            AddSwitch(wins, "Traffic lights on every app window", Settings.TrafficLights, v => Settings.TrafficLights = v);
            AddSwitch(wins, "Lights on the left, no separate title bar", Settings.MacTop, v => Settings.MacTop = v);
            AddSwitch(wins, "Drag windows to screen edges to tile", Settings.DragTile, v => Settings.DragTile = v);
            AddSwitch(wins, "Hold Alt while dragging windows to tile", Settings.DragTileAlt, v => Settings.DragTileAlt = v);
            AddSwitch(wins, "Tiled windows have margins", Settings.TileMargins, v => Settings.TileMargins = v);
            AddSwitch(wins, "Tile windows with Ctrl+Alt+arrow keys", Settings.TilingKeys, v => Settings.TilingKeys = v);
            AddSwitch(wins, "Cycle an app's windows with Alt+`", Settings.CycleWindowsKey, v => Settings.CycleWindowsKey = v);
            AddSwitch(wins, "Arrange the windows you use most with Ctrl+Alt+R", Settings.RecentArrangeKey, v => Settings.RecentArrangeKey = v);
            InfoRow(wins, "Halves \u00B7 Fill \u00B7 Previous size", "Ctrl+Alt+\u2190 \u2192  \u00B7  Enter  \u00B7  Backspace");
            InfoRow(wins, "More layouts", "Window \u25B8 Move & Resize, or hold the green button");
            // Windows' own Snap shows its outline and Snap Assist too when you drag to an edge.
            if (Settings.DragTile && Sys.WindowsSnapOn)
            {
                var snapRow = new DockPanel();
                var snapGo = Pill("Open Snap Settings", () => Launcher.Shell("ms-settings:multitasking"));
                DockPanel.SetDock(snapGo, Dock.Right);
                var snapText = Text("Windows Snap is on too, so dragging to an edge also shows Windows' own outline. Turn off “Snap windows” to see only GlassDock's.", 12, "FgDim");
                snapText.TextWrapping = TextWrapping.Wrap;
                snapRow.Children.Add(snapGo); snapRow.Children.Add(snapText);
                Row(wins, snapRow);
            }

            // macOS Stage Manager: the app you're using in the middle, the others in a strip on the left.
            body.Children.Add(Heading("Stage Manager"));
            var stageGroup = Group(body);
            AddSwitch(stageGroup, "Stage Manager", Settings.StageManager, v => Settings.StageManager = v);
            InfoRow(stageGroup, "Switch apps", "Click one in the strip, or use the Dock or Alt+Tab");
            Note(body, "Stage Manager keeps the app you're using in the middle of the screen and lines up your recent apps on the left, as live pictures of their windows. Touch the left edge of the screen to bring the strip forward when a window covers it. Turn it on and off in Control Center too.");

            body.Children.Add(Heading("Mission Control"));
            var mc = Group(body);
            InfoRow(mc, "Mission Control", "Ctrl+Alt+\u2191");
            InfoRow(mc, "Application windows", "Ctrl+Alt+\u2193, or Show All Windows on a Dock icon");

            body.Children.Add(Heading("Hot Corners"));
            var hc = Group(body);
            Action<string, int, Action<int>> corner = (label, value, set) =>
            {
                var c = new ComboBox { MinWidth = 200, ItemsSource = HotCorners.Actions, SelectedIndex = Math.Max(0, Math.Min(HotCorners.Actions.Length - 1, value)) };
                AddChoice(hc, label, c, () => set(c.SelectedIndex));
            };
            corner("Top left", Settings.CornerTopLeft, v => Settings.CornerTopLeft = v);
            corner("Top right", Settings.CornerTopRight, v => Settings.CornerTopRight = v);
            corner("Bottom left", Settings.CornerBottomLeft, v => Settings.CornerBottomLeft = v);
            corner("Bottom right", Settings.CornerBottomRight, v => Settings.CornerBottomRight = v);

            body.Children.Add(Heading("Launchpad"));
            var lp = Group(body);
            var hiddenRow = new DockPanel();
            var unhide = Pill("Show All", null);
            unhide.IsEnabled = Settings.Hidden.Count > 0;
            DockPanel.SetDock(unhide, Dock.Right);
            var hiddenLabel = Text("Apps hidden from Launchpad: " + Settings.Hidden.Count, 13, "Fg");
            unhide.Click += delegate { Settings.Hidden.Clear(); Settings.Save(); App.Launchpad.Invalidate(); hiddenLabel.Text = "Apps hidden from Launchpad: 0"; unhide.IsEnabled = false; };
            hiddenRow.Children.Add(unhide); hiddenRow.Children.Add(hiddenLabel);
            Row(lp, hiddenRow);

            var foot = Text("Drag apps off the Dock to remove them, or drop files and apps onto it.", 11.5, "FgDim");
            foot.TextWrapping = TextWrapping.Wrap; foot.Margin = new Thickness(4, 14, 4, 0);
            body.Children.Add(foot);
        }

        // ----- rows -----

        static TextBlock Heading(string s)
        {
            var t = Text(s, 13, "Fg", FontWeights.SemiBold);
            t.Margin = new Thickness(4, 20, 0, 8); t.Tag = HeadingTag;
            return t;
        }

        static StackPanel Group(Panel parent)
        {
            var b = new Border { CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1), Padding = new Thickness(14, 2, 14, 2), Margin = new Thickness(0, parent.Children.Count == 0 ? 8 : 0, 0, 0) };
            b.SetResourceReference(Border.BackgroundProperty, "Card");
            b.SetResourceReference(Border.BorderBrushProperty, "MenuSep");
            var s = new StackPanel();
            b.Child = s;
            parent.Children.Add(b);
            return s;
        }

        static Border Row(Panel p, UIElement content)
        {
            var r = new Border { Child = content, Padding = new Thickness(0, 9, 0, 9), BorderThickness = new Thickness(0, p.Children.Count == 0 ? 0 : 1, 0, 0), Tag = RowTag };
            r.SetResourceReference(Border.BorderBrushProperty, "MenuSep");
            p.Children.Add(r);
            return r;
        }

        static Button Pill(string text, Action a)
        {
            var b = new Button { Content = Text(text, 13, "Fg"), Style = (Style)Application.Current.Resources["Flat"], Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(0, 0, 8, 0) };
            b.SetResourceReference(BackgroundProperty, "SelBg");
            if (a != null) b.Click += delegate { a(); };
            return b;
        }

        static void InfoRow(Panel p, string label, string value)
        {
            var d = new DockPanel();
            var v = Text(value, 13, "FgDim");
            DockPanel.SetDock(v, Dock.Right);
            d.Children.Add(v); d.Children.Add(Text(label, 13, "Fg"));
            Row(p, d);
        }

        // The Liquid Glass slider's preview: your wallpaper with a toolbar's glass buttons on it. Returns the card and a
        // way to show a slider value (0 = clear, 100 = tinted).
        static Tuple<FrameworkElement, Action<int>> GlassPreview()
        {
            var card = new Border { Height = 118, CornerRadius = new CornerRadius(14), Margin = new Thickness(0, 0, 0, 8), ClipToBounds = true };
            try
            {
                string wall = Sys.WallpaperPath();
                if (!string.IsNullOrEmpty(wall) && File.Exists(wall))
                {
                    var bi = new BitmapImage(); bi.BeginInit(); bi.UriSource = new Uri(wall); bi.DecodePixelWidth = 640; bi.CacheOption = BitmapCacheOption.OnLoad; bi.EndInit(); bi.Freeze();
                    card.Background = new ImageBrush(bi) { Stretch = Stretch.UniformToFill };
                }
            }
            catch { }
            if (card.Background == null) card.Background = new LinearGradientBrush(Color.FromRgb(0x7A, 0x9C, 0xD8), Color.FromRgb(0xE8, 0xB4, 0x9A), 30);
            var bar = new DockPanel { VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(12, 12, 12, 0), LastChildFill = false };
            var glass = new List<Border>();
            Func<FrameworkElement, double, Border> pill = (child, w) =>
            {
                var b = new Border { Height = 30, MinWidth = w, CornerRadius = new CornerRadius(15), BorderThickness = new Thickness(1), Child = child, Margin = new Thickness(0, 0, 8, 0),
                    Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 10, ShadowDepth = 1, Direction = 270, Opacity = 0.18 } };
                glass.Add(b); return b;
            };
            Func<string, TextBlock> glyph = g => new TextBlock { Text = g, FontFamily = Theme.Glyphs, FontSize = 12, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            var nav = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(10, 0, 10, 0) };
            nav.Children.Add(glyph("\uE72B")); nav.Children.Add(new Border { Width = 14 }); nav.Children.Add(glyph("\uE72A"));
            bar.Children.Add(pill(nav, 0));
            bar.Children.Add(pill(glyph("\uE712"), 30));
            var search = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(10, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center };
            search.Children.Add(glyph("\uE721")); search.Children.Add(new TextBlock { Text = "Search", FontSize = 11.5, Foreground = Brushes.White, Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
            var sp = pill(search, 0); sp.Margin = new Thickness(0); DockPanel.SetDock(sp, Dock.Right);
            bar.Children.Add(sp);
            card.Child = bar;
            Action<int> show = v =>
            {
                // clear: a whisper of white and a bright rim; tinted: a frosted, fuller fill
                byte fill = (byte)(18 + v * 1.6), rim = (byte)(150 - v * 0.6);
                byte c = Theme.Dark ? (byte)40 : (byte)250;
                foreach (var b in glass)
                {
                    b.Background = new SolidColorBrush(Color.FromArgb(fill, c, c, (byte)(c + 2 > 255 ? 255 : c + 2)));
                    b.BorderBrush = new LinearGradientBrush(Color.FromArgb(rim, 255, 255, 255), Color.FromArgb((byte)(rim / 3), 255, 255, 255), 90);
                    foreach (var t in FindText(b)) t.Foreground = v > 55 && !Theme.Dark ? new SolidColorBrush(Color.FromRgb(0x1D, 0x1D, 0x1F)) : Brushes.White;
                }
            };
            return Tuple.Create((FrameworkElement)card, show);
        }

        static IEnumerable<TextBlock> FindText(DependencyObject d)
        {
            var t = d as TextBlock; if (t != null) yield return t;
            var b = d as Border; if (b != null && b.Child != null) foreach (var x in FindText(b.Child)) yield return x;
            var p = d as Panel; if (p != null) foreach (UIElement c in p.Children) foreach (var x in FindText(c)) yield return x;
        }

        // The icon styles as little pictures of an icon (GlassDock's own drawing): Default (full colour), Tinted (one
        // colour), Clear (frosted glass) and Liquid Glass (glass with colour). Clicking one picks it in `choice`.
        // Returns the row and a way to redraw the selection ring.
        static Tuple<FrameworkElement, Action> StyleTiles(ComboBox choice)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 4, 0, 4) };
            string[] names = { "Default", "Tinted", "Clear", "Liquid Glass" };
            var rings = new List<Border>();
            for (int i = 0; i < 4; i++)
            {
                int which = i;
                var tile = new Border { Width = 44, Height = 44, CornerRadius = new CornerRadius(11), BorderThickness = new Thickness(1) };
                var mark = new TextBlock { Text = "\uE734", FontFamily = Theme.Glyphs, FontSize = 20, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                switch (i)
                {
                    case 0: tile.Background = new LinearGradientBrush(Color.FromRgb(0xFF, 0x9F, 0x0A), Color.FromRgb(0xFF, 0x37, 0x5F), 90); tile.BorderBrush = Brushes.Transparent; mark.Foreground = Brushes.White; break;
                    case 1: tile.Background = new SolidColorBrush(Color.FromRgb(0x2C, 0x2C, 0x2E)); tile.BorderBrush = Brushes.Transparent; mark.SetResourceReference(TextBlock.ForegroundProperty, "Accent"); break;
                    case 2: tile.Background = new LinearGradientBrush(Color.FromArgb(150, 255, 255, 255), Color.FromArgb(70, 255, 255, 255), 90); tile.BorderBrush = new SolidColorBrush(Color.FromArgb(200, 255, 255, 255)); mark.Foreground = Brushes.White; break;
                    default: tile.Background = new LinearGradientBrush(Color.FromArgb(120, 255, 255, 255), Color.FromArgb(50, 255, 255, 255), 90); tile.BorderBrush = new SolidColorBrush(Color.FromArgb(200, 255, 255, 255)); mark.Foreground = new LinearGradientBrush(Color.FromRgb(0xFF, 0x9F, 0x0A), Color.FromRgb(0xFF, 0x37, 0x5F), 90); break;
                }
                tile.Child = mark;
                // each tile sits on a little patch of sky, so the clear ones read as glass
                var stage = new Border { Width = 52, Height = 52, CornerRadius = new CornerRadius(14), Padding = new Thickness(4), Child = tile,
                    Background = new LinearGradientBrush(Color.FromRgb(0x6F, 0x8F, 0xC8), Color.FromRgb(0xA9, 0x8F, 0xC6), 45) };
                var ring = new Border { CornerRadius = new CornerRadius(16), BorderThickness = new Thickness(2.5), Padding = new Thickness(2), Child = stage };
                rings.Add(ring);
                var label = Text(names[i], 11, "FgDim"); label.HorizontalAlignment = HorizontalAlignment.Center; label.Margin = new Thickness(0, 3, 0, 0);
                var cell = new StackPanel { Margin = new Thickness(6, 0, 0, 0), Cursor = Cursors.Hand };
                cell.Children.Add(ring); cell.Children.Add(label);
                cell.MouseLeftButtonUp += delegate { choice.SelectedIndex = which; };
                row.Children.Add(cell);
            }
            Action ringOn = () => { for (int i = 0; i < rings.Count; i++) { if (i == choice.SelectedIndex) rings[i].SetResourceReference(Border.BorderBrushProperty, "Accent"); else rings[i].BorderBrush = Brushes.Transparent; } };
            ringOn();
            return Tuple.Create((FrameworkElement)row, ringOn);
        }

        void AddChoice(Panel p, string label, ComboBox choice, Action set)
        {
            var row = new DockPanel();
            DockPanel.SetDock(choice, Dock.Right);
            row.Children.Add(choice); row.Children.Add(Text(label, 13, "Fg"));
            choice.SelectionChanged += delegate { set(); apply.Stop(); apply.Start(); };
            Row(p, row);
        }

        void AddSwitch(Panel p, string label, bool value, Action<bool> set, bool applySettings=true)
        {
            var cb = new CheckBox { Content = Text(label, 13, "Fg"), IsChecked = value, Style = (Style)Application.Current.Resources["Switch"], Cursor = Cursors.Hand };
            cb.Click += delegate { set(cb.IsChecked == true); if(applySettings) { apply.Stop(); apply.Start(); } };
            Row(p, cb);
        }

        void AddSlider(Panel p, string label, double min, double max, double value, Action<double> set, bool applySettings=true)
        {
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(150) });
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.Children.Add(Text(label, 13, "Fg"));
            var s = new Slider { Minimum = min, Maximum = max, Value = value, VerticalAlignment = VerticalAlignment.Center };
            s.ValueChanged += delegate { set(s.Value); if(applySettings) { apply.Stop(); apply.Start(); } };
            Grid.SetColumn(s, 1);
            g.Children.Add(s);
            Row(p, g);
        }
    }
}
