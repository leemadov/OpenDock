using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace OpenDock
{
    // Original live desktop sampling. Windows must exclude the sampling window from capture to avoid
    // recursively capturing its own pixels. Turning Live glass off uses capture-safe wallpaper frost.
    static class Glass
    {
        const uint ExcludeFromCapture = 0x11;   // WDA_EXCLUDEFROMCAPTURE, Windows 10 2004+

        // What is behind a screen rectangle (physical px), at 1/scale size and blurred. Null when it looks the
        // same as last time (sum), so callers can skip redrawing.
        public static BitmapSource Behind(int x, int y, int w, int h, int blur, ref long sum, int scale = 4, bool anyway = false)
        {
            if (w <= 0 || h <= 0 || (Lifted && !anyway)) return null;
            int sw = Math.Max(1, w / scale), sh = Math.Max(1, h / scale);
            var px = Icons.CaptureScaled(x, y, w, h, sw, sh);
            if (px == null) return null;
            // After a heavy task the screen can come back black, or half black, for a moment: keep the last picture
            // rather than bend a black one into the glass (a backdrop that's really dark stays dark: it has to be
            // dark twice in a row, and the first dark one is what's compared against)
            long key = x * 7919L + y * 31L + w;
            double black = BlackShare(px), before;
            bool wasBlack = lastBlack.TryGetValue(key, out before) && before > 0.5;
            lastBlack[key] = black;
            if (black > 0.5 && !wasBlack && sum != 0) return null;
            FillDesktop(px, x, y, w, h, sw, sh);
            MirrorOffscreen(px, x, y, w, h, sw, sh);
            long s = x * 7919L + y * 31L + w;
            for (int i = 0; i < px.Length; i += 4) s = s * 31 + BitConverter.ToInt32(px, i);
            if (s == sum) return null;
            sum = s;
            if (blur > 0) Icons.BoxBlur(px, sw, sh, blur, 3);   // three box passes ~ a gaussian
            var b = BitmapSource.Create(sw, sh, 96, 96, PixelFormats.Bgr32, null, px, sw * 4);
            b.Freeze();
            return b;
        }

        static readonly System.Collections.Generic.Dictionary<long, double> lastBlack = new System.Collections.Generic.Dictionary<long, double>();

        // The share of (BGRA) pixels that are pure black -- what a failed capture gives.
        public static double BlackShare(byte[] px)
        {
            int n = 0, b = 0;
            for (int i = 0; i + 2 < px.Length; i += 16) { n++; if (px[i] <= 3 && px[i + 1] <= 3 && px[i + 2] <= 3) b++; }
            return n == 0 ? 0 : b / (double)n;
        }

        static System.Collections.Generic.List<Sys.Display> screens;
        static readonly System.Diagnostics.Stopwatch screensAge = new System.Diagnostics.Stopwatch();

        // A window reaching past its screen's edge (Control Center's shadow margin at the right, a banner at the top)
        // captures nothing out there -- black, or another display. Liquid Glass bends exactly those edge pixels into
        // view, so fill them with the on-screen picture mirrored at the screen's edge, as if the scene carried on.
        static void MirrorOffscreen(byte[] px, int x, int y, int w, int h, int sw, int sh)
        {
            if (screens == null || screensAge.ElapsedMilliseconds > 5000) { screens = Sys.Screens(); screensAge.Restart(); }
            int cx = x + w / 2, cy = y + h / 2;
            var d = screens.Find(s => cx >= s.Bounds.Left && cx < s.Bounds.Right && cy >= s.Bounds.Top && cy < s.Bounds.Bottom);
            if (d == null) return;
            var m = d.Bounds;
            Func<double, int, int> at = (v, n) => Math.Max(0, Math.Min(n, (int)Math.Round(v)));
            int x0 = at((m.Left - x) * (double)sw / w, sw), x1 = at((m.Right - x) * (double)sw / w, sw);
            int y0 = at((m.Top - y) * (double)sh / h, sh), y1 = at((m.Bottom - y) * (double)sh / h, sh);
            if (x0 == 0 && y0 == 0 && x1 == sw && y1 == sh) return;   // all on screen: the usual case
            if (x1 - x0 < 1 || y1 - y0 < 1) return;
            Func<int, int, int, int> reflect = (v, lo, hi) =>
            {
                int n = hi - lo; if (n == 1) return lo;
                int t = v - lo, period = 2 * n;
                t = ((t % period) + period) % period;
                return lo + (t < n ? t : period - 1 - t);
            };
            for (int j = 0; j < sh; j++)
            {
                bool rowIn = j >= y0 && j < y1;
                int sj = rowIn ? j : reflect(j, y0, y1);
                for (int i = 0; i < sw; i++)
                {
                    if (rowIn && i >= x0 && i < x1) continue;
                    int si = i >= x0 && i < x1 ? i : reflect(i, x0, x1);
                    int o = (j * sw + i) * 4, f = (sj * sw + si) * 4;
                    px[o] = px[f]; px[o + 1] = px[f + 1]; px[o + 2] = px[f + 2]; px[o + 3] = px[f + 3];
                }
            }
        }

        // Newer Windows builds draw the wallpaper where screen capture can't see it: the bare desktop comes back
        // pure black. Paint those pixels from the wallpaper we already loaded, so the glass still shows it.
        // The app windows on screen (visible, not minimized or hidden, not shell or GlassDock's own): what they show is real,
        // even when it is pure black (a dark web page), so only the bare desktop is filled in from the wallpaper. The list is
        // kept for a moment, so a burst of captures looks at the windows once.
        static Native.RECT[] winRects = new Native.RECT[0];
        static long winRectsAt;
        static readonly object winLock = new object();
        static readonly uint myPid = (uint)System.Diagnostics.Process.GetCurrentProcess().Id;
        static readonly System.Collections.Generic.HashSet<string> shellClasses = new System.Collections.Generic.HashSet<string> { "Progman", "WorkerW", "Shell_TrayWnd", "Shell_SecondaryTrayWnd", "Windows.UI.Core.CoreWindow", "XamlExplorerHostIslandWindow" };

        static Native.RECT[] AppWindows()
        {
            lock (winLock)
            {
                long now = Environment.TickCount;
                if (now - winRectsAt < 120 && winRectsAt != 0) return winRects;
                var list = new System.Collections.Generic.List<Native.RECT>();
                var sb = new System.Text.StringBuilder(256);
                Native.EnumWindows((h, l) =>
                {
                    if (!Native.IsWindowVisible(h) || Native.IsIconic(h) || Native.IsCloaked(h) || Native.GetWindowTextLength(h) == 0) return true;
                    uint pid; Native.GetWindowThreadProcessId(h, out pid);
                    if (pid == myPid) return true;
                    sb.Clear(); Native.GetClassName(h, sb, 256);
                    if (shellClasses.Contains(sb.ToString())) return true;
                    Native.RECT r;
                    if (Native.DwmGetWindowAttribute(h, 9, out r, 16) != 0 && !Native.GetWindowRect(h, out r)) return true;
                    if (r.Right > r.Left && r.Bottom > r.Top) list.Add(r);
                    return true;
                }, IntPtr.Zero);
                winRects = list.ToArray(); winRectsAt = now;
                return winRects;
            }
        }

        // How much of a screen rectangle (physical px) an app window covers, 0..1.
        public static double CoverShare(int x, int y, int w, int h)
        {
            double area = 0, total = Math.Max(1, (double)w * h);
            foreach (var r in AppWindows())
            {
                int ix = Math.Max(0, Math.Min(x + w, r.Right) - Math.Max(x, r.Left)), iy = Math.Max(0, Math.Min(y + h, r.Bottom) - Math.Max(y, r.Top));
                area = Math.Max(area, (double)ix * iy);   // (the biggest one: windows overlap, and this only needs to say "mostly covered")
            }
            return Math.Min(1, area / total);
        }

        static void FillDesktop(byte[] px, int x, int y, int w, int h, int sw, int sh)
        {
            var wp = Wallpaper.Flat;
            if (wp == null) return;
            int k = 0;
            while (k < px.Length && (px[k] | px[k + 1] | px[k + 2]) != 0) k += 4;
            if (k >= px.Length) return;   // nothing blank: the usual case costs one pass
            if (screens == null || screensAge.ElapsedMilliseconds > 5000) { screens = Sys.Screens(); screensAge.Restart(); }
            int cx = x + w / 2, cy = y + h / 2;
            var d = screens.Find(s => cx >= s.Bounds.Left && cx < s.Bounds.Right && cy >= s.Bounds.Top && cy < s.Bounds.Bottom);
            if (d == null) return;
            var m = d.Bounds;
            int fw = Wallpaper.FlatW, fh = Wallpaper.FlatH;
            var cover = AppWindows().Where(r => r.Right > x && r.Left < x + w && r.Bottom > y && r.Top < y + h).ToArray();   // real windows over this part of the screen
            double mw = Math.Max(1, m.Right - m.Left), mh = Math.Max(1, m.Bottom - m.Top);
            for (int j = 0; j < sh; j++)
            {
                int fy = (int)((y + (j + 0.5) * h / sh - m.Top) * fh / mh);
                if (fy < 0 || fy >= fh) continue;
                for (int i = 0; i < sw; i++)
                {
                    int o = (j * sw + i) * 4;
                    if ((px[o] | px[o + 1] | px[o + 2]) != 0) continue;
                    if (cover.Length > 0)
                    {
                        int sx = (int)(x + (i + 0.5) * w / sw), sy = y + (int)((j + 0.5) * h / sh);
                        bool inWindow = false;
                        for (int c = 0; c < cover.Length; c++) if (sx >= cover[c].Left && sx < cover[c].Right && sy >= cover[c].Top && sy < cover[c].Bottom) { inWindow = true; break; }
                        if (inWindow) continue;   // black inside a window is that window's own black
                    }
                    int fx = (int)((x + (i + 0.5) * w / sw - m.Left) * fw / mw);
                    if (fx < 0 || fx >= fw) continue;
                    int f = (fy * fw + fx) * 4;
                    px[o] = wp[f]; px[o + 1] = wp[f + 1]; px[o + 2] = wp[f + 2];
                }
            }
        }

        // Every glass window kept out of screen capture, so they can all be shown in it at once (CaptureGuard).
        static readonly System.Collections.Generic.HashSet<IntPtr> excluded = new System.Collections.Generic.HashSet<IntPtr>();

        // Someone else is capturing the screen (a screenshot, Remote Desktop, screen sharing): the glass windows show
        // in it, and their own backdrop pictures pause meanwhile -- they'd photograph themselves -- keeping the last one.
        public static bool Lifted { get; private set; }

        public static bool Exclude(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero) return false;
            if (Settings.LiveGlass) excluded.Add(hwnd);
            bool on = Settings.LiveGlass && !Lifted;
            bool ok = Native.SetWindowDisplayAffinity(hwnd, on ? ExcludeFromCapture : 0);
            return on && ok;
        }

        public static void Lift(bool on)
        {
            if (Lifted == on) return;
            Lifted = on;
            excluded.RemoveWhere(h => !Native.IsWindow(h));
            foreach (var h in excluded) Native.SetWindowDisplayAffinity(h, on || !Settings.LiveGlass ? 0 : ExcludeFromCapture);
        }

        // The part of the (primary screen's) blurred wallpaper behind `area` (screen DIPs), under the tint.
        public static Brush WallpaperPane(Brush tint, Rect area)
        {
            double sw = Math.Max(1, SystemParameters.PrimaryScreenWidth), sh = Math.Max(1, SystemParameters.PrimaryScreenHeight);
            var r = new RectangleGeometry(new Rect(0, 0, 1, 1));
            var g = new DrawingGroup();
            if (Wallpaper.Blurred != null)
                g.Children.Add(new GeometryDrawing(new ImageBrush(Wallpaper.Blurred) { Stretch = Stretch.Fill, ViewboxUnits = BrushMappingMode.RelativeToBoundingBox,
                    Viewbox = new Rect(area.X / sw, area.Y / sh, Math.Max(0.001, area.Width / sw), Math.Max(0.001, area.Height / sh)) }, null, r));
            g.Children.Add(new GeometryDrawing(tint, null, r));
            var b = new DrawingBrush(g) { Stretch = Stretch.Fill };
            b.Freeze();
            return b;
        }

        // The part of a captured backdrop under one piece of a panel (`part` relative to the capture, 0..1), under the tint.
        public static Brush Slice(BitmapSource img, Rect part, Brush tint)
        {
            var r = new RectangleGeometry(new Rect(0, 0, 1, 1));
            var g = new DrawingGroup();
            g.Children.Add(new GeometryDrawing(new ImageBrush(img) { Stretch = Stretch.Fill, ViewboxUnits = BrushMappingMode.RelativeToBoundingBox, Viewbox = part }, null, r));
            g.Children.Add(new GeometryDrawing(tint, null, r));
            var b = new DrawingBrush(g) { Stretch = Stretch.Fill };
            b.Freeze();
            return b;
        }

        // The same Liquid Glass as everywhere else, on a window's or menu's frosted backdrop (the picture is the pane: its
        // edge bends). Very big panes are left flat: the bend is redone on every move and would cost too much there.
        // `k`: the picture's pixels to a DIP. `sharp`: a menu, drawn at the screen's own pixels with its edge light; a window keeps the small picture's.
        static BitmapSource Bend(BitmapSource img, double radiusPx, double k = 0, bool sharp = false)
        {
            if (!Liquid.Luma || img == null) return img;
            int w = img.PixelWidth, h = img.PixelHeight;
            if (w < 8 || h < 8 || (long)w * h > 1500000) return img;
            try
            {
                var conv = new FormatConvertedBitmap(img, PixelFormats.Bgr32, null, 0);
                var px = new byte[w * h * 4]; conv.CopyPixels(px, w * 4, 0);
                if (Liquid.Own && k > 0) return Liquid.Pane(px, w, h, new Rect(0, 0, w, h), radiusPx, k, global::Atlas.GlassLook.Regular, Theme.Dark, sharp ? (int)Math.Round(w * App.Dpi / k) : 0, sharp ? (int)Math.Round(h * App.Dpi / k) : 0, sharp ? 1.4 : 2.4, sharp);
                return Liquid.Lens(px, w, h, new Rect(0, 0, w, h), radiusPx, 0, 0, false, 0, 1.5, 0.5, 1, 0);
            }
            catch { return img; }
        }

        static Brush Pane(ImageSource img, Brush tint)
        {
            var r = new Rect(0, 0, 1, 1);
            var g = new DrawingGroup();
            if (img != null) g.Children.Add(new ImageDrawing(img, r));
            g.Children.Add(new GeometryDrawing(tint, null, new RectangleGeometry(r)));
            var b = new DrawingBrush(g) { Stretch = Stretch.Fill };
            b.Freeze();
            return b;
        }

        // Wallpaper frost costs no capture loop. Optional live sampling redraws on moves and resizes,
        // and backs off while idle. Never sample our own window if capture exclusion failed.
        public static void Attach(Window w, string tintKey)
        {
            long sum = 0;
            bool live = false, capturing = false;
            var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(10) };
            var since = System.Diagnostics.Stopwatch.StartNew();
            // The capture, hash and blur run on a worker thread (one at a time), so the glass never costs the UI thread
            // more than setting the finished picture.
            Action update = delegate
            {
                if (!live || capturing) return;
                if (!w.IsVisible || w.WindowState == WindowState.Minimized) { t.Interval = TimeSpan.FromMilliseconds(200); return; }
                since.Restart();
                Native.RECT rc;
                Native.GetWindowRect(new WindowInteropHelper(w).Handle, out rc);
                capturing = true;
                long seen = sum;
                System.Threading.Tasks.Task.Run(() => { long s = seen; var img = Bend(Behind(rc.Left, rc.Top, rc.Right - rc.Left, rc.Bottom - rc.Top, 2, ref s), Liquid.Own ? 12 * App.Dpi / 4 : 12 * App.Dpi / 2, App.Dpi / 4); return Tuple.Create(img, s); })
                    .ContinueWith(task =>
                    {
                        capturing = false;
                        var img = task.IsFaulted ? null : task.Result.Item1;
                        if (img == null) { t.Interval = TimeSpan.FromMilliseconds(Math.Min(200, t.Interval.TotalMilliseconds * 1.5)); return; }
                        sum = task.Result.Item2;
                        if (!live) return;
                        t.Interval = TimeSpan.FromMilliseconds(10);
                        w.Background = Pane(img, (Brush)w.FindResource(tintKey));
                    }, System.Threading.Tasks.TaskScheduler.FromCurrentSynchronizationContext());
            };
            // Wallpaper frost: the slice of wallpaper behind the window, so it follows the window like glass.
            Action frost = delegate
            {
                Native.RECT rc;
                if (Native.GetWindowRect(new WindowInteropHelper(w).Handle, out rc)) w.Background = WallpaperPane((Brush)w.FindResource(tintKey), DisplayLayout.Dip(rc));
            };
            // Moves arrive faster than the screen refreshes; one redraw per ~frame is enough.
            EventHandler moved = delegate { if (since.ElapsedMilliseconds < 12) return; if (live) update(); else { since.Restart(); frost(); } };
            Action configure = delegate
            {
                var hwnd = new WindowInteropHelper(w).Handle;
                if (hwnd == IntPtr.Zero) return;
                live = Exclude(hwnd);
                sum = 0;
                if (live) { t.Start(); update(); }
                else { t.Stop(); frost(); }
            };
            t.Tick += delegate { update(); };
            w.SourceInitialized += delegate { configure(); };
            w.LocationChanged += moved;
            w.SizeChanged += delegate { moved(w, EventArgs.Empty); };
            w.IsVisibleChanged += delegate { t.Interval = TimeSpan.FromMilliseconds(10); };
            Theme.Changed += configure;
            Settings.Changed += configure;
            Wallpaper.Changed += configure;
            w.Closed += delegate { t.Stop(); Theme.Changed -= configure; Settings.Changed -= configure; Wallpaper.Changed -= configure; };
        }

        // Menus: frosted once as they open (they don't move while open), so they cost nothing afterwards.
        public static void Init()
        {
            EventManager.RegisterClassHandler(typeof(ContextMenu), ContextMenu.OpenedEvent, new RoutedEventHandler((s, e) => Later((Control)s)));
            EventManager.RegisterClassHandler(typeof(MenuItem), MenuItem.SubmenuOpenedEvent, new RoutedEventHandler((s, e) =>
            {
                var mi = e.OriginalSource as MenuItem;
                if (mi != s) return;   // the event bubbles; handle it once, on the item that opened
                var p = mi.Template == null ? null : mi.Template.FindName("PART_Popup", mi) as Popup;
                if (p != null && p.Child is FrameworkElement) Later((FrameworkElement)p.Child);
            }));
        }

        static void Later(FrameworkElement root)
        {
            root.Dispatcher.BeginInvoke(new Action(() => Frost(root)), DispatcherPriority.Loaded);
        }

        static void Frost(FrameworkElement root)
        {
            var panel = root as Border ?? (VisualTreeHelper.GetChildrenCount(root) > 0 ? VisualTreeHelper.GetChild(root, 0) as Border : null);
            var src = PresentationSource.FromVisual(root) as HwndSource;
            if (panel == null || src == null || !panel.IsVisible) return;
            var p = panel.PointToScreen(new Point(0, 0));
            if (!Exclude(src.Handle)) { panel.Background = WallpaperPane((Brush)panel.FindResource("MenuGlass"), new Rect(p.X / App.Dpi, p.Y / App.Dpi, panel.ActualWidth, panel.ActualHeight)); return; }
            long sum = 0;
            if (Liquid.Own)
            {
                var half = Bend(Behind((int)p.X, (int)p.Y, (int)(panel.ActualWidth * App.Dpi), (int)(panel.ActualHeight * App.Dpi), 1, ref sum, 2), 10 * App.Dpi / 2, App.Dpi / 2, true);
                if (half == null) return;
                Liquid.Bare(panel);
                panel.Background = Liquid.Tinted(half, !Theme.Dark, (Brush)panel.FindResource("MenuGlass"));
                return;
            }
            var img = Behind((int)p.X, (int)p.Y, (int)(panel.ActualWidth * App.Dpi), (int)(panel.ActualHeight * App.Dpi), 2, ref sum);
            if (img != null) panel.Background = Pane(Bend(img, 10 * App.Dpi / 2), (Brush)panel.FindResource("MenuGlass"));
        }
    }
}
