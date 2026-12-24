using System;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace OpenDock
{
    // macOS' on-screen display: a Liquid Glass pill at the top middle of the screen with the speaker or sun and a row of segments
    // that fill as the volume or brightness moves. Shown when the volume changes (keys, a mixer, an app) and, on a
    // laptop, when the screen's brightness does.
    static class Hud
    {
        static HudWindow win;
        static float lastVol = -2; static bool lastMute;
        static int lastBright = -2; static int brightBusy, misses; static bool brightGone;
        static DispatcherTimer poll, brightPoll;
        static readonly uint self = (uint)System.Diagnostics.Process.GetCurrentProcess().Id;

        // The volume keys are taken here, so Windows never sees them and never draws its own pop-up next to this one:
        // each press moves the volume by 2% (as Windows does), the mute key toggles mute. Only while the display is on.
        delegate IntPtr HookProc(int code, IntPtr w, IntPtr l);
        [DllImport("user32.dll")] static extern IntPtr SetWindowsHookEx(int id, HookProc proc, IntPtr mod, uint thread);
        [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr h, int code, IntPtr w, IntPtr l);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr GetModuleHandle(string name);
        static IntPtr hook; static HookProc hproc;

        static void StartKeys()
        {
            hproc = (code, w, l) =>
            {
                try
                {
                    if (code >= 0 && Settings.VolumeHud && !LockScreen.Active)
                    {
                        int vk = Marshal.ReadInt32(l);
                        if (vk == 0xAF || vk == 0xAE || vk == 0xAD)   // volume up, down, mute
                        {
                            if (w == (IntPtr)0x100 || w == (IntPtr)0x104)
                                Application.Current.Dispatcher.BeginInvoke(new Action(() => Press(vk)), DispatcherPriority.Send);
                            return (IntPtr)1;   // down and up both: Windows doesn't get them
                        }
                    }
                }
                catch { }
                return CallNextHookEx(hook, code, w, l);
            };
            hook = SetWindowsHookEx(13 /* WH_KEYBOARD_LL */, hproc, GetModuleHandle(null), 0);
        }

        static void Press(int vk)
        {
            try
            {
                if (vk == 0xAD) { Sys.SetMute(true, !Sys.GetMute(true)); return; }
                float v = Sys.GetVolume(true);
                if (v < 0) return;
                if (Sys.GetMute(true)) Sys.SetMute(true, false);
                float n = (float)(Math.Round(v * 50) / 50 + (vk == 0xAF ? 0.02 : -0.02));
                Sys.SetVolume(true, Math.Max(0, Math.Min(1, n)));
            }
            catch (Exception ex) { App.Log(ex); }
        }

        public static void Start()
        {
            StartKeys();
            poll = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
            poll.Tick += delegate { try { Volume(); } catch (Exception ex) { App.Log(ex); } };
            poll.Start();
            brightPoll = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(2000) };
            brightPoll.Tick += delegate { Brightness(); };
            brightPoll.Start();
        }

        // Our own sliders (Control Center, the menu bar's sound panel) already show their level: no second display over them.
        static bool OursInFront()
        {
            uint pid; Native.GetWindowThreadProcessId(Native.GetForegroundWindow(), out pid);
            return pid == self;
        }

        static void Volume()
        {
            if (!Settings.VolumeHud || LockScreen.Active) { lastVol = -2; return; }
            float v = Sys.GetVolume(true);
            if (v < 0) return;
            bool m = Sys.GetMute(true);
            if (lastVol < -1) { lastVol = v; lastMute = m; return; }
            bool changed = Math.Abs(v - lastVol) > 0.004f || m != lastMute;
            lastVol = v; lastMute = m;
            if (changed && !OursInFront()) Show(false, m ? 0 : v, m);
        }

        // Shown when GlassDock itself sets the brightness (Control Center, Settings): a slider moved with the mouse
        // shows the sun as well.
        public static void Brightness(int percent) { if (Settings.VolumeHud) { lastBright = percent; quietUntil = DateTime.UtcNow.AddSeconds(4); Show(true, percent / 100.0, false); } }   // (the check below waits: a monitor is slow to report what was just set)

        // A laptop's own panel (WMI), else the main monitor over DDC/CI (its own buttons change it): checked every
        // couple of seconds off the UI thread, since a monitor takes its time to answer.
        static DateTime quietUntil = DateTime.MinValue;
        static IntPtr mainMonitor; static DateTime mainAt = DateTime.MinValue;
        static void Brightness()
        {
            if (!Settings.VolumeHud || brightGone || System.Threading.Interlocked.CompareExchange(ref brightBusy, 1, 0) != 0) return;
            Task.Run(() =>
            {
                int now = -1;
                try
                {
                    using (var s = new ManagementObjectSearcher(@"root\wmi", "SELECT CurrentBrightness FROM WmiMonitorBrightness"))
                        foreach (ManagementObject o in s.Get()) using (o) { now = Convert.ToInt32(o["CurrentBrightness"]); break; }
                }
                catch { }
                if (now < 0)
                    try
                    {
                        if (mainMonitor == IntPtr.Zero || (DateTime.UtcNow - mainAt).TotalSeconds > 30)
                        {
                            var main = Sys.Screens().FirstOrDefault(d => d.Primary);
                            mainMonitor = main != null ? main.Monitor : IntPtr.Zero; mainAt = DateTime.UtcNow;
                        }
                        if (mainMonitor != IntPtr.Zero) now = Sys.GetBrightness(mainMonitor);
                    }
                    catch { }
                return now;
            }).ContinueWith(t =>
            {
                System.Threading.Interlocked.Exchange(ref brightBusy, 0);
                int now = t.Status == TaskStatus.RanToCompletion ? t.Result : -1;
                if (now < 0) { if (++misses >= 3) brightGone = true; return; }
                misses = 0;
                bool first = lastBright < -1, changed = !first && now != lastBright && DateTime.UtcNow > quietUntil;
                lastBright = now;
                if (changed && !OursInFront()) Show(true, now / 100.0, false);
            }, TaskScheduler.FromCurrentSynchronizationContext());
        }

        static string lastShown = "";
        public static void Show(bool brightness, double level, bool muted)
        {
            try
            {
                lastShown = string.Format("{0:HH:mm:ss.fff} {1} {2:0.00}{3}", DateTime.Now, brightness ? "brightness" : "volume", level, muted ? " muted" : "");
                if (win == null) win = new HudWindow();
                win.Present(brightness, Math.Max(0, Math.Min(1, level)), muted);
            }
            catch (Exception ex) { App.Log(ex); }
        }

        // Diagnostics (a message to the running GlassDock): the pill is shown and a picture of it saved as hud.png.
        public static void Demo()
        {
            try { System.IO.File.WriteAllText(System.IO.Path.Combine(Settings.DataDir, "hud.txt"), "last shown: " + lastShown + Environment.NewLine + CustomDesktop.Describe()); } catch { }
            Island.Snapshot(System.IO.Path.Combine(Settings.DataDir, "island.png"));
            if (win == null || !win.IsUp) Show(false, 0.62, false);   // (already showing a real change: that is what gets saved)
            var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(700) };
            t.Tick += delegate { t.Stop(); if (win != null) win.Save(System.IO.Path.Combine(Settings.DataDir, "hud.png")); };
            t.Start();
        }
    }

    class HudWindow : Window
    {
        const double W = 308, H = 64, M = 24, Segments = 16;
        readonly Border card = new Border { CornerRadius = new CornerRadius(H / 2), BorderThickness = new Thickness(1) };
        readonly Border sheen = new Border { CornerRadius = new CornerRadius(H / 2 - 1), IsHitTestVisible = false };
        readonly TextBlock icon = new TextBlock { FontFamily = Theme.Glyphs, FontSize = 24, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        readonly Border[] seg = new Border[16];
        readonly ScaleTransform pop = new ScaleTransform(1, 1);
        readonly DispatcherTimer life = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1700) };
        bool up, shown, bright;   // up: on screen (not on its way out)
        Brush ink = Brushes.White, off = new SolidColorBrush(Color.FromArgb(0x40, 255, 255, 255));
        bool isBrightness; double level; bool muted;

        public HudWindow()
        {
            Title = "GlassDock HUD";
            WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent; ShowInTaskbar = false; Topmost = true;
            ShowActivated = false; ResizeMode = ResizeMode.NoResize; Focusable = false;
            Width = W + 2 * M; Height = H + 2 * M; FontFamily = Theme.Font;
            WindowStartupLocation = WindowStartupLocation.Manual; Left = -32000; Top = -32000; Opacity = 0;

            card.Margin = new Thickness(M);
            card.RenderTransform = pop; card.RenderTransformOrigin = new Point(0.5, 0.5);
            card.Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 20, ShadowDepth = 3, Opacity = 0.28 };
            var row = new Grid { Margin = new Thickness(26, 0, 28, 0) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(34) });
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.Children.Add(icon);
            var bar = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right };
            for (int i = 0; i < seg.Length; i++)
            {
                seg[i] = new Border { Width = 10, Height = 5, CornerRadius = new CornerRadius(2.5), Margin = new Thickness(i == 0 ? 0 : 3, 0, 0, 0) };
                bar.Children.Add(seg[i]);
            }
            Grid.SetColumn(bar, 1); row.Children.Add(bar);
            var layers = new Grid();
            layers.Children.Add(sheen); layers.Children.Add(row);
            card.Child = layers;
            Content = card;
            life.Tick += delegate { life.Stop(); Leave(); };
            SourceInitialized += delegate
            {
                var h = new WindowInteropHelper(this).Handle;
                Native.MakeToolWindow(h, true);
                Native.SetWindowLong(h, Native.GWL_EXSTYLE, Native.GetWindowLong(h, Native.GWL_EXSTYLE) | 0x20);   // click-through: it never gets in the way
                Glass.Exclude(h);
            };
        }

        public bool IsUp { get { return up && Opacity > 0.5; } }

        public void Present(bool brightness, double lvl, bool mute)
        {
            isBrightness = brightness; level = lvl; muted = mute;
            Fill();
            if (!up)
            {
                up = true;
                var area = DisplayLayout.Bounds;
                double left = area.Left + (area.Width - W) / 2 - M, top = area.Top + (Settings.ShowMenuBar ? MenuBarWindow.H : 0) + 36 - M;   // top middle, under the menu bar
                if (!shown) { shown = true; Show(); }
                Frost(left, top);                // the backdrop first (the window is still out of sight)
                Left = left; Top = top;
                BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(170)));
                var spring = new DoubleAnimation(0.9, 1, TimeSpan.FromMilliseconds(420)) { EasingFunction = new BackEase { Amplitude = 0.3, EasingMode = EasingMode.EaseOut } };
                pop.BeginAnimation(ScaleTransform.ScaleXProperty, spring); pop.BeginAnimation(ScaleTransform.ScaleYProperty, spring);
            }
            else BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(60)));
            life.Stop(); life.Start();
        }

        void Fill()
        {
            icon.Text = isBrightness ? "" : muted || level <= 0 ? "" : "";
            double on = level * Segments;
            for (int i = 0; i < seg.Length; i++)
            {
                double f = Math.Max(0, Math.Min(1, on - i));
                seg[i].Background = f >= 0.999 ? ink : off;
                if (f > 0.001 && f < 0.999) seg[i].Background = new LinearGradientBrush(new GradientStopCollection { new GradientStop(((SolidColorBrush)ink).Color, 0), new GradientStop(((SolidColorBrush)ink).Color, f), new GradientStop(((SolidColorBrush)off).Color, f) }, new Point(0, 0), new Point(1, 0));
            }
            icon.Foreground = ink;
        }

        // Liquid Glass, as the banners and Control Center have it: what's behind the pill, bent at its rim, under a light tint.
        void Frost(double left, double top)
        {
            double d = App.Dpi;
            byte[] px = null; int pw = 0, ph = 0;
            try
            {
                long sum = 0;
                var shot = Glass.Behind((int)Math.Round(left * d), (int)Math.Round(top * d), (int)Math.Round((W + 2 * M) * d), (int)Math.Round((H + 2 * M) * d), GlassPanel.FrostBlur, ref sum, 1);
                if (shot != null) { pw = shot.PixelWidth; ph = shot.PixelHeight; px = new byte[pw * ph * 4]; shot.CopyPixels(px, pw * 4, 0); }
            }
            catch { px = null; }
            bright = px != null ? GlassPanel.Bright(px) : !Theme.Dark;
            var tint = Theme.Tint(bright ? "#40FFFFFF" : "#26FFFFFF");
            if (px != null) Liquid.Bare(card);
            card.Background = px != null ? GlassPanel.TileGlass(px, pw, ph, new Rect(M, M, W, H), H / 2, d, tint, false, false, bright) : Glass.WallpaperPane(Theme.Tint(bright ? "#B8F6F6F8" : "#B82A2A2D"), new Rect(left + M, top + M, W, H));
            // dark marks over a bright backdrop, white over a dark one
            ink = bright ? Theme.B("#E6000000") : Brushes.White;
            off = bright ? new SolidColorBrush(Color.FromArgb(0x30, 0, 0, 0)) : new SolidColorBrush(Color.FromArgb(0x42, 255, 255, 255));
            card.BorderBrush = new LinearGradientBrush(new GradientStopCollection {
                new GradientStop(Color.FromArgb(0xF2, 255, 255, 255), 0), new GradientStop(Color.FromArgb(0x40, 255, 255, 255), 0.25), new GradientStop(Color.FromArgb(0x0D, 255, 255, 255), 0.5),
                new GradientStop(Color.FromArgb(0x40, 255, 255, 255), 0.75), new GradientStop(Color.FromArgb(0xCC, 255, 255, 255), 1) }, new Point(0, 0), new Point(1, 1));
            sheen.Background = new LinearGradientBrush(new GradientStopCollection { new GradientStop(Color.FromArgb(bright ? (byte)0x80 : (byte)0x2E, 255, 255, 255), 0),
                new GradientStop(Color.FromArgb(bright ? (byte)0x1A : (byte)0x0A, 255, 255, 255), 0.4), new GradientStop(Color.FromArgb(0, 255, 255, 255), 1) }, new Point(0, 0), new Point(0, 1));
            if (!Liquid.Reflections) sheen.Background = null;   // no reflections
            Fill();
        }

        // Out of sight by moving away, not by hiding (a window shown and hidden over and over is what a struggling
        // graphics driver chokes on).
        void Leave()
        {
            var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(280));
            fade.Completed += delegate { if (!life.IsEnabled && Opacity < 0.01) { Left = -32000; Top = -32000; up = false; } };
            BeginAnimation(OpacityProperty, fade);
        }

        public void Save(string path)
        {
            try
            {
                double d = App.Dpi;
                var rtb = new RenderTargetBitmap((int)(W * d), (int)(H * d), 96 * d, 96 * d, PixelFormats.Pbgra32);
                rtb.Render(card);
                var enc = new PngBitmapEncoder(); enc.Frames.Add(BitmapFrame.Create(rtb));
                using (var f = System.IO.File.Create(path)) enc.Save(f);
            }
            catch (Exception ex) { App.Log(ex); }
        }
    }
}
