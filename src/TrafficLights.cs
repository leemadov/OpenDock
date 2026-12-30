using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace OpenDock
{
    // Mac traffic lights on every app window, in place of Windows' minimize / maximize / close buttons.
    //
    // Nothing is changed inside Windows or inside the apps: no system files, no theme patching, no code loaded into
    // other programs (so games and their anti-cheat never see GlassDock). For each window, GlassDock finds where its
    // own three caption buttons are (asking Windows' accessibility interface what's at the window's top-right corner,
    // which works for classic apps and for the ones that draw their own buttons, in any language), then lays a small
    // patch of the title bar's own colour exactly over them with the three lights on it. The patch sits in the window's
    // place in the stack (right above it, under anything covering it), moves with it, and the lights send the window
    // the same commands its own buttons would.
    //
    // Or the Mac way (Settings.MacTop): the lights on the left, where the app has room for them, and Windows' title bar out
    // of sight (WindowTop.cs). The patch over the buttons then has nothing on it; it moves the window, as a title bar does.
    static class TrafficLights
    {
        static readonly Dictionary<IntPtr, LightsWindow> shown = new Dictionary<IntPtr, LightsWindow>();
        static readonly HashSet<IntPtr> probing = new HashSet<IntPtr>();
        static readonly Dictionary<IntPtr, DateTime> unsupported = new Dictionary<IntPtr, DateTime>();   // when each was last tried
        static Native.WinEventProc onMove, onFore, onMoveSize, onReorder;   // kept alive: Windows calls them
        static bool restackQueued;
        static DispatcherTimer sweep;
        static bool macTop = Settings.MacTop;
        static readonly uint myPid = (uint)System.Diagnostics.Process.GetCurrentProcess().Id;
        [DllImport("user32.dll")] static extern bool IsHungAppWindow(IntPtr h);

        public static void Start()
        {
            onMove = App.Guard((hk, ev, h, obj, child, t, time) => { if (obj == 0 && child == 0) { LightsWindow w; if (shown.TryGetValue(h, out w)) w.Follow(); } });
            // a window that came up empty is tried again when it's brought forward (its corner may have been covered)
            onFore = App.Guard((hk, ev, h, obj, child, t, time) => { if (obj != 0 || child != 0) return; unsupported.Remove(h); foreach (var w in shown.Values.ToList()) w.Follow(); });
            Native.SetWinEventHook(0x800B, 0x800B, IntPtr.Zero, onMove, 0, 0, 2);   // EVENT_OBJECT_LOCATIONCHANGE
            Native.SetWinEventHook(0x0003, 0x0003, IntPtr.Zero, onFore, 0, 0, 2);   // EVENT_SYSTEM_FOREGROUND
            Native.SetWinEventHook(0x0016, 0x0017, IntPtr.Zero, onFore, 0, 0, 2);   // minimize start / end
            Native.SetWinEventHook(0x8017, 0x8018, IntPtr.Zero, onFore, 0, 0, 2);   // gone to / back from another desktop
            // a window being dragged or resized: its lights follow it every frame until it's let go
            onMoveSize = App.Guard((hk, ev, h, obj, child, t, time) =>
            {
                if (obj != 0 || child != 0) return;
                LightsWindow w; if (shown.TryGetValue(h, out w)) w.Tracking(ev == 0x000A);
            });
            Native.SetWinEventHook(0x000A, 0x000B, IntPtr.Zero, onMoveSize, 0, 0, 2);   // EVENT_SYSTEM_MOVESIZESTART / END
            // windows changed places in the stack (one brought forward, another sent back): every patch goes straight
            // back right above its own window, so the buttons under it never show through (at most once per pass of the UI loop)
            onReorder = App.Guard((hk, ev, h, obj, child, t, time) =>
            {
                if (restackQueued || shown.Count == 0) return;
                restackQueued = true;
                System.Windows.Threading.Dispatcher.CurrentDispatcher.BeginInvoke(new Action(() => { restackQueued = false; foreach (var w in shown.Values.ToList()) w.Follow(); }), System.Windows.Threading.DispatcherPriority.Send);
            });
            Native.SetWinEventHook(0x8004, 0x8004, IntPtr.Zero, onReorder, 0, 0, 2);   // EVENT_OBJECT_REORDER
            sweep = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(700) };
            sweep.Tick += delegate { Sweep(); };
            App.WindowsChanged += delegate { Sweep(); };
            Settings.Changed += Sweep;
            sweep.Start();
            Sweep();
        }

        // Diagnostics: every light's picture of its title bar (what it shows under the lights), saved as lights-*.png beside
        // a lights.txt that says where each is and what state it is in.
        public static void Dump()
        {
            try
            {
                var lines = new List<string>();
                foreach (var pair in shown) lines.Add(pair.Value.Describe(pair.Key, System.IO.Path.Combine(Settings.DataDir, "lights-" + pair.Key.ToInt64() + ".png")));
                System.IO.File.WriteAllLines(System.IO.Path.Combine(Settings.DataDir, "lights.txt"), lines.ToArray());
            }
            catch (Exception ex) { App.Log(ex); }
        }

        internal static byte[] TopPicture(IntPtr h, out int width, out int height) { LightsWindow w; width = height = 0; return shown.TryGetValue(h, out w) ? w.TopPicture(out width, out height) : null; }

        // The colour a window's top corner shows when its title bar is under a cover (0xRRGGBB); null when it isn't.
        internal static int? TopColour(IntPtr h, bool right) { LightsWindow w; return shown.TryGetValue(h, out w) ? w.TopColour(right) : null; }

        public static void Shutdown() { foreach (var w in shown.Values.ToList()) w.Close(); shown.Clear(); }

        // Which windows get lights: visible app windows with their own caption buttons -- not GlassDock's (they have
        // lights already), not full-screen ones (games, videos), not ones running as administrator (Windows wouldn't
        // let the lights press their buttons).
        // An ordinary app window GlassDock may restyle (the rules the lights use), for the window corners too.
        internal static uint DpiOf(IntPtr h) { return GetDpiForWindow(h); }

        static bool Wanted(IntPtr h) { return Native.IsWindow(h) && !Resting(h) && Ordinary(h) && !FullScreen(h); }

        // Out of sight, or not answering just now. It's the same window as before, so what it had waits for it.
        internal static bool Resting(IntPtr h) { return !Native.IsWindowVisible(h) || Native.IsIconic(h) || Native.IsCloaked(h) || IsHungAppWindow(h); }

        internal static bool Ordinary(IntPtr h)
        {
            int style = Native.GetWindowLong(h, Native.GWL_STYLE), ex = Native.GetWindowLong(h, Native.GWL_EXSTYLE);
            if (!Styled(style, ex)) return false;
            uint pid; Native.GetWindowThreadProcessId(h, out pid);
            return pid != myPid && !OffLimits(pid);
        }

        internal static bool Styled(int style, int ex)
        {
            // a control inside a window: there the same bits mean "stops at Tab" and "starts a group", not caption buttons
            if ((style & 0x40000000 /* WS_CHILD */) != 0) return false;
            // a window with buttons: WS_SYSMENU, or a minimize / maximize box (Electron apps like Claude drop WS_SYSMENU)
            if ((style & 0x00080000) == 0 && (style & 0x00030000) == 0) return false;
            return (ex & Native.WS_EX_TOOLWINDOW) == 0;
        }

        // Covers its whole display without being maximized: a game, a video, a browser at F11.
        internal static bool FullScreen(IntPtr h)
        {
            Native.RECT r, b, work;
            return !Native.IsZoomed(h) && Native.GetWindowRect(h, out r) && ScreenMap.Bounds(Native.MonitorFromWindow(h, 2), out b, out work)
                && r.Left <= b.Left && r.Top <= b.Top && r.Right >= b.Right && r.Bottom >= b.Bottom;
        }

        // Runs as administrator? Asked of Windows once per program every half minute, not for every window on every move.
        static readonly Dictionary<uint, KeyValuePair<bool, DateTime>> offLimits = new Dictionary<uint, KeyValuePair<bool, DateTime>>();
        static bool OffLimits(uint pid)
        {
            KeyValuePair<bool, DateTime> known; var now = DateTime.UtcNow;
            if (offLimits.TryGetValue(pid, out known) && (now - known.Value).TotalSeconds < 30) return known.Key;
            if (offLimits.Count > 300) offLimits.Clear();
            bool off = Elevated(pid);
            offLimits[pid] = new KeyValuePair<bool, DateTime>(off, now);
            return off;
        }

        static void Sweep()
        {
            try
            {
                if (macTop != Settings.MacTop) { macTop = Settings.MacTop; Shutdown(); }   // (the other side: they start over)
                var want = Settings.TrafficLights ? App.Wins.Select(w => w.Hwnd).Where(Wanted).ToList() : new List<IntPtr>();
                // a window that's only out of sight, busy or full screen keeps its lights (Follow puts them away), so they're
                // back the moment it is; they go when the window does, or when the lights are turned off
                foreach (var h in shown.Keys.Where(k => !want.Contains(k)).ToList())
                {
                    if (Settings.TrafficLights && Native.IsWindow(h)) { if (Resting(h) || Ordinary(h)) shown[h].Follow(); else shown[h].Suspend(true); continue; }
                    shown[h].Close(); shown.Remove(h);
                }
                foreach (var h in unsupported.Keys.Where(k => !Native.IsWindow(k)).ToList()) unsupported.Remove(h);
                foreach (var h in want)
                {
                    LightsWindow w;
                    if (shown.TryGetValue(h, out w)) { w.Suspend(false); w.Check(); continue; }
                    // a window that came up empty is looked at again every few seconds (its corner may have been covered)
                    DateTime tried;
                    if (!probing.Contains(h) && (!unsupported.TryGetValue(h, out tried) || (DateTime.UtcNow - tried).TotalSeconds > 5)) Probe(h, null);
                }
            }
            catch (Exception ex) { App.Log(ex); }
        }

        // Finds the window's three caption buttons, off the UI thread: the button at the top-right corner (close),
        // then the two buttons just left of it. Their places are kept relative to the window's top-right corner.
        internal static void Probe(IntPtr h, LightsWindow existing)
        {
            if (!probing.Add(h)) return;   // one lookup per window at a time
            Native.RECT wr, fr; ScreenMap.Frame(h, out wr, out fr);
            bool zoomed = Native.IsZoomed(h); uint dpi = GetDpiForWindow(h);
            bool mac = Settings.MacTop;
            bool uncovered = existing == null || !existing.Covering;   // (the lights over the corner would only find themselves there)
            var ui = Dispatcher.CurrentDispatcher;
            Task.Run(() =>
            {
                // first ask the window itself (works for nearly every app, even covered by another window), then
                // what Windows says about its title bar, then what the accessibility interface sees at the corner
                Rect? found = null, hits = null; bool busy = false; var top = new TopRules.Look();
                try { found = hits = HitScan(h, fr, out busy); } catch { }
                if (found == null) try { found = FromTitleBar(h, fr); } catch { }
                if (found == null && uncovered) try { found = Buttons(h, fr); } catch { }
                // the window's answers to the mouse can cover less than its buttons really do (Paint's are 46 px wide but
                // answer over about 34): when the run is narrower than three standard buttons, the buttons themselves are
                // measured, and the wider of the two wins so no part of the real buttons is left showing
                if (found != null)
                {
                    double wk = (dpi == 0 ? 96 : dpi) / 96.0;
                    if (found.Value.Width < 3 * 46 * wk * 0.92)
                        try { var wide = ButtonsByTree(h, fr); if (wide != null && wide.Value.Width > found.Value.Width + 4 && wide.Value.Width <= 3 * 46 * wk + 6) found = wide; } catch { }
                }
                if (found != null && mac) try { top = TopOf(h, fr, found.Value, dpi); } catch { }
                ui.BeginInvoke(new Action(() =>
                {
                    probing.Remove(h);
                    // the patch this lookup was for has since closed or been replaced: leave the newer state alone
                    LightsWindow current;
                    if (existing != null && (existing.Gone || !shown.TryGetValue(h, out current) || current != existing)) return;
                    // maximized, restored or rescaled while it was being looked at: that was the old place
                    if (Native.IsWindow(h) && (Native.IsZoomed(h) != zoomed || GetDpiForWindow(h) != dpi)) { if (existing != null) Probe(h, existing); return; }
                    if (found == null)
                    {
                        if (existing != null)
                        {
                            if (busy) { existing.Retry(); return; }   // not answering: that says nothing about its buttons
                            // mid-animation, or the buttons really are gone: look again (from Check) a couple of times first
                            if (++existing.Misses < 3) { existing.Retry(); return; }
                            existing.Close(); shown.Remove(h);
                        }
                        unsupported[h] = DateTime.UtcNow; return;
                    }
                    unsupported.Remove(h);
                    var area = found.Value;   // relative to the frame's top-right corner (x <= 0)
                    if (existing != null) { existing.Set(area, hits, top); return; }
                    if (!Settings.TrafficLights || !Wanted(h) || shown.ContainsKey(h)) return;
                    var lw = new LightsWindow(h, area, hits, top, zoomed, dpi);
                    shown[h] = lw;
                    new WindowInteropHelper(lw).EnsureHandle();   // shown by Follow once there's a picture under the lights
                    lw.Follow();
                }));
            });
        }

        static TopRules.Look TopOf(IntPtr h, Native.RECT fr, Rect buttons, uint dpi)
        {
            return TopRules.LookAt(h, fr, buttons.Left, buttons.Top, buttons.Height, (dpi == 0 ? 96 : dpi) / 96.0, (x, y) => HitAt(h, x, y));
        }

        // Are the buttons still where the lights are? A few questions instead of a whole lookup: an app can rearrange its
        // title bar, or have been looked at before it had finished.
        internal static void LookAgain(IntPtr h, LightsWindow w, Rect hits, Rect found, TopRules.Look was)
        {
            Native.RECT wr, fr; if (probing.Contains(h) || !ScreenMap.Frame(h, out wr, out fr)) return;
            uint dpi = GetDpiForWindow(h); double k = (dpi == 0 ? 96 : dpi) / 96.0;
            var ui = Dispatcher.CurrentDispatcher; bool mac = Settings.MacTop;
            Task.Run(() =>
            {
                bool? there = null;
                try
                {
                    there = StillThere((x, y) => HitAt(h, x, y), fr.Right, fr.Top, hits, k);
                    // and is the left corner still free (a tab or a menu can have come in), the title bar still as high?
                    if (there == true && mac) { var top = TopOf(h, fr, found, dpi); if (top.Left != was.Left || top.Bar != was.Bar) there = false; }
                }
                catch { }
                if (there == false) ui.BeginInvoke(new Action(() => { LightsWindow now; if (!w.Gone && shown.TryGetValue(h, out now) && now == w) Probe(h, w); }));
            });
        }

        // null: the window isn't answering.
        internal static bool? StillThere(Func<int, int, int> at, int right, int top, Rect hits, double k)
        {
            int y = top + (int)(hits.Top + hits.Height / 2), left = right + (int)hits.Left;
            int min = at(left + (int)Math.Ceiling(3 * k), y); if (min == -1) return null;
            int beside = at(left - (int)Math.Ceiling(8 * k), y); if (beside == -1) return null;
            if (min != HTMIN || beside == HTMIN) return false;
            foreach (int dx in new[] { 12, 6, 20 }) { int r = at(right - dx, y); if (r == -1) return null; if (r == HTCLOSE) return true; }
            return false;
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, System.Text.StringBuilder s, int n);

        // The caption buttons as the window's accessibility tree lists them (Minimize / Maximize / Restore / Close), wherever
        // other windows lie: their true edges, for apps whose mouse answers cover less than the buttons. Not asked of
        // Chromium / Electron windows (looking into one makes the app build its whole accessibility tree).
        static Rect? ButtonsByTree(IntPtr h, Native.RECT fr)
        {
            var cls = new System.Text.StringBuilder(64); GetClassName(h, cls, 64);
            if (cls.ToString().StartsWith("Chrome_WidgetWin", StringComparison.OrdinalIgnoreCase)) return null;
            uint dpi = GetDpiForWindow(h); double k = (dpi == 0 ? 96 : dpi) / 96.0;
            var all = AutomationElement.FromHandle(h).FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button));
            Rect? u = null; int n = 0;
            foreach (AutomationElement e in all)
            {
                string id = e.Current.AutomationId;
                if (id != "Minimize" && id != "Maximize" && id != "Restore" && id != "Close") continue;
                var b = e.Current.BoundingRectangle;
                if (b.IsEmpty || b.Width < 16 || b.Height < 16 || b.Height > 70 * k || b.Top > fr.Top + 24 * k || b.Right > fr.Right + 4 || b.Right < fr.Right - 400 * k) continue;
                u = u == null ? b : Rect.Union(u.Value, b); n++;
            }
            if (u == null || n < 3 || u.Value.Right < fr.Right - 30) return null;
            var r = u.Value;
            return new Rect(r.Left - fr.Right, r.Top - fr.Top, r.Width, r.Height);
        }

        static Rect? Buttons(IntPtr h, Native.RECT fr)
        {
            uint targetPid; Native.GetWindowThreadProcessId(h, out targetPid);
            Func<int, int, Rect?> button = (x, y) =>
            {
                var e = AutomationElement.FromPoint(new Point(x, y));
                if (e == null) return null;
                var info = e.Current;
                if (info.ProcessId == (int)myPid || info.ProcessId != (int)targetPid) return null;   // only the window's own buttons (another app's may be over the corner)
                if (info.ControlType != ControlType.Button && info.ControlType != ControlType.MenuItem) return null;
                var b = info.BoundingRectangle;
                if (b.IsEmpty || b.Width < 16 || b.Width > 90 || b.Height < 16 || b.Height > 70) return null;
                return b;
            };
            int cy = fr.Top + 14;
            // the close button: at the very top-right (a few pixels in, since some apps leave a hairline border)
            Rect? close = null;
            foreach (int dx in new[] { 6, 14, 24 }) { close = button(fr.Right - dx, cy); if (close != null) break; }
            if (close == null || close.Value.Right < fr.Right - 30 || close.Value.Top > fr.Top + 24) return null;
            var c = close.Value; int mid = (int)(c.Top + c.Height / 2);
            var max = button((int)c.Left - 6, mid);
            if (max == null || Math.Abs(max.Value.Height - c.Height) > 4 || max.Value.Right < c.Left - 6) return null;
            var min = button((int)max.Value.Left - 6, mid);
            if (min == null || Math.Abs(min.Value.Height - c.Height) > 4 || min.Value.Right < max.Value.Left - 6) return null;
            var all = new Rect(min.Value.Left, c.Top, c.Right - min.Value.Left, c.Height);
            // real caption buttons are ~46 px each; a tight cluster of small web buttons (the NVIDIA app) can't hold the lights
            uint dpi = GetDpiForWindow(h); double k = (dpi == 0 ? 96 : dpi) / 96.0;
            if (all.Width < LightsWindow.RowWidth * k) return null;
            return new Rect(all.Left - fr.Right, all.Top - fr.Top, all.Width, all.Height);
        }

        // Asks the window what each point along the top of its frame is, the way Windows does for the mouse. Every
        // app that supports Windows 11's Snap Layouts -- classic ones, Chrome and Edge, Electron apps that draw their
        // own title bar, Windows Terminal, Store apps -- answers "minimize / maximize / close button" over its
        // buttons, wherever it draws them and even when another window covers the corner. The three answers must
        // sit side by side, the close button at the frame's top-right, minimize at the left of the run.
        const int HTMIN = 8, HTMAX = 9, HTCLOSE = 20;
        static Rect? HitScan(IntPtr h, Native.RECT fr, out bool busy)
        {
            busy = false;
            uint dpi = GetDpiForWindow(h); double k = (dpi == 0 ? 96 : dpi) / 96.0;
            // rows a little way down the title bar (the top few pixels are often the resize border), the most likely first
            foreach (int dy in new[] { 14, 20, 10, 28, 6 })
            {
                int cy = fr.Top + (int)Math.Round(dy * k);
                foreach (int dx in new[] { 6, 12, 20 })
                {
                    int r = HitAt(h, fr.Right - dx, cy);
                    if (r == -1) { busy = true; return null; }   // not answering: leave it
                    if (r != HTCLOSE) continue;
                    var found = Row(h, fr, fr.Right - dx, cy, k);
                    if (found != null) return found;
                    break;
                }
            }
            return null;
        }

        // From a point on the close button: the run of close, maximize and minimize along its row, then its height.
        static Rect? Row(IntPtr h, Native.RECT fr, int cx, int cy, double k)
        {
            int step = Math.Max(1, (int)Math.Round(2 * k)), reach = (int)(70 * k);
            // (some apps leave a pixel or two of title bar between their buttons: small gaps are stepped over)
            int closeLeft = cx, maxLeft = -1, minLeft = -1, state = HTCLOSE, gap = 0, maxGap = (int)Math.Ceiling(4 * k);
            for (int x = cx - step; x > fr.Right - (int)(420 * k); x -= step)
            {
                int r = HitAt(h, x, cy);
                if (r == -1) return null;
                if (state == HTCLOSE && r == HTCLOSE) closeLeft = x;
                else if ((state == HTCLOSE || state == HTMAX) && r == HTMAX) { state = HTMAX; maxLeft = x; }
                else if ((state == HTMAX || state == HTMIN) && r == HTMIN) { state = HTMIN; minLeft = x; }
                else if ((gap += step) > maxGap) break;
                else continue;
                gap = 0;
            }
            if (minLeft < 0) return null;
            int top = cy, bottom = cy;
            while (top > fr.Top && cy - top < reach && HitAt(h, cx, top - 1) == HTCLOSE) top--;
            while (bottom - cy < reach && HitAt(h, cx, bottom + 1) == HTCLOSE) bottom++;
            int width = fr.Right - minLeft, height = bottom - top + 1;
            // a believable row of caption buttons, wide enough for the lights
            if (width < LightsWindow.RowWidth * k || width > 420 * k || height < 16 * k || height > reach || top > fr.Top + 24 * k) return null;
            if (closeLeft - maxLeft < 16 * k || maxLeft - minLeft < 16 * k) return null;
            return new Rect(minLeft - fr.Right, top - fr.Top, width, height);
        }

        // Some apps answer from a small window of their own laid over the title bar (Windows Terminal's drag bar),
        // so when the window itself doesn't name a button there, its child windows at that point are asked too.
        static int HitAt(IntPtr h, int x, int y)
        {
            int r = AskHit(h, x, y);
            if (r == -1 || r == HTMIN || r == HTMAX || r == HTCLOSE) return r;
            int asked = 0;
            for (var c = GetWindow(h, 5 /* GW_CHILD */); c != IntPtr.Zero && asked < 24; c = GetWindow(c, 2 /* GW_HWNDNEXT */))
            {
                Native.RECT cr;
                if (!Native.IsWindowVisible(c) || !Native.GetWindowRect(c, out cr) || x < cr.Left || x >= cr.Right || y < cr.Top || y >= cr.Bottom) continue;
                asked++;
                int cr2 = AskHit(c, x, y);
                if (cr2 == HTMIN || cr2 == HTMAX || cr2 == HTCLOSE) return cr2;
            }
            return r;
        }

        static int AskHit(IntPtr h, int x, int y)
        {
            IntPtr res;
            if (Native.SendMessageTimeout(h, 0x0084 /* WM_NCHITTEST */, IntPtr.Zero, (IntPtr)((y << 16) | (x & 0xFFFF)), 2 /* ABORTIFHUNG */, 150, out res) == IntPtr.Zero) return -1;
            return unchecked((int)res.ToInt64());
        }
        [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr h, uint cmd);

        // Windows draws the buttons itself (classic apps, and new ones like Windows 11's Notepad): it says where they are.
        [StructLayout(LayoutKind.Sequential)]
        struct TITLEBARINFOEX
        {
            public int cbSize; public Native.RECT rcTitleBar;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 6)] public int[] rgstate;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 6)] public Native.RECT[] rgrect;
        }
        static Rect? FromTitleBar(IntPtr h, Native.RECT fr)
        {
            int size = Marshal.SizeOf(typeof(TITLEBARINFOEX));
            IntPtr mem = Marshal.AllocHGlobal(size);
            try
            {
                var info = new TITLEBARINFOEX { cbSize = size, rgstate = new int[6], rgrect = new Native.RECT[6] };
                Marshal.StructureToPtr(info, mem, false);
                IntPtr res;
                if (Native.SendMessageTimeout(h, 0x033F /* WM_GETTITLEBARINFOEX */, IntPtr.Zero, mem, 2 /* ABORTIFHUNG */, 300, out res) == IntPtr.Zero) return null;
                info = (TITLEBARINFOEX)Marshal.PtrToStructure(mem, typeof(TITLEBARINFOEX));
                const int invisible = 0x8000;
                Native.RECT min = info.rgrect[2], close = info.rgrect[5];
                if ((info.rgstate[2] & invisible) != 0 || (info.rgstate[5] & invisible) != 0) return null;
                int w = close.Right - min.Left, ht = close.Bottom - close.Top;
                uint dpi = GetDpiForWindow(h);
                if (w < LightsWindow.RowWidth * (dpi == 0 ? 96 : dpi) / 96.0 || w > 400 || ht < 16 || ht > 70 || close.Right < fr.Right - 30 || close.Right > fr.Right + 4 || close.Top > fr.Top + 24) return null;
                // Windows answers for every captioned window, even ones that paint their own title bar over that
                // spot (the NVIDIA app and other web-page apps) -- there the lights would land on the app's own
                // controls. So ask the window itself what's at those points; only real caption buttons say so.
                if (Hit(h, close) != 20 /* HTCLOSE */ || Hit(h, min) != 8 /* HTMINBUTTON */) return null;
                return new Rect(min.Left - fr.Right, close.Top - fr.Top, w, ht);
            }
            finally { Marshal.FreeHGlobal(mem); }
        }

        [DllImport("user32.dll")] static extern uint GetDpiForWindow(IntPtr h);

        static int Hit(IntPtr h, Native.RECT r)
        {
            int x = (r.Left + r.Right) / 2, y = (r.Top + r.Bottom) / 2;
            IntPtr res;
            if (Native.SendMessageTimeout(h, 0x0084 /* WM_NCHITTEST */, IntPtr.Zero, (IntPtr)((y << 16) | (x & 0xFFFF)), 2, 300, out res) == IntPtr.Zero) return -1;
            return unchecked((int)res.ToInt64());   // ((int)IntPtr throws on a 64-bit value an odd app might return)
        }

        static bool Elevated(uint pid)
        {
            IntPtr p = Native.OpenProcess(0x1000 /* QUERY_LIMITED_INFORMATION */, false, pid);
            if (p == IntPtr.Zero) return true;   // can't even look: treat as off limits
            try
            {
                IntPtr tok;
                if (!OpenProcessToken(p, 0x0008 /* TOKEN_QUERY */, out tok)) return true;
                try { int elevated, len; return GetTokenInformation(tok, 20 /* TokenElevation */, out elevated, 4, out len) && elevated != 0 && !meElevated; }
                finally { Native.CloseHandle(tok); }
            }
            finally { Native.CloseHandle(p); }
        }
        static readonly bool meElevated = new System.Security.Principal.WindowsPrincipal(System.Security.Principal.WindowsIdentity.GetCurrent()).IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator);
        [DllImport("advapi32.dll")] static extern bool OpenProcessToken(IntPtr p, uint access, out IntPtr token);
        [DllImport("advapi32.dll")] static extern bool GetTokenInformation(IntPtr token, int cls, out int info, int len, out int ret);
    }

    // macOS's Move & Resize panel, opened by holding the green button: big layout pictures you can tap with a
    // finger -- the halves under "Move & Resize", fill / centre / side by side / quarters under "Fill & Arrange",
    // and a way back to the window's previous size. Used by GlassDock's own windows and the lights on other apps.
    class TileChooser : Window
    {
        static TileChooser open;
        readonly IntPtr target;

        public static void Show(IntPtr target, Point screenDip)
        {
            if (target == IntPtr.Zero || !Native.IsWindow(target)) return;
            // already open for this window, and the pointer came back to the green light: closing and opening it again flickers,
            // and a click in that moment is lost
            if (open != null && open.target == target && open.IsVisible) return;
            if (open != null) open.Close();
            open = new TileChooser(target);
            open.Left = screenDip.X - 12; open.Top = screenDip.Y + 6;
            open.Show();
            open.Activate();
            open.KeepOnScreen();
        }

        TileChooser(IntPtr target)
        {
            this.target = target;
            WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent; ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false; Topmost = true; SizeToContent = SizeToContent.WidthAndHeight; FontFamily = Theme.Font; Title = "Move & Resize";
            var stack = new StackPanel { Margin = new Thickness(12, 10, 12, 10) };
            stack.Children.Add(Heading("Move & Resize"));
            stack.Children.Add(Row(new[] { Tiling.Spot.Left, Tiling.Spot.Right, Tiling.Spot.Top, Tiling.Spot.Bottom }));
            stack.Children.Add(Heading("Fill & Arrange"));
            var arrange = Row(new[] { Tiling.Spot.Fill, Tiling.Spot.Center });
            arrange.Children.Add(Button(Pair(true), "Left & Right", () => Arrange(() => Tiling.Arrange(Tiling.Spot.Left, Tiling.Spot.Right))));
            arrange.Children.Add(Button(Quads(), "Quarters", () => Arrange(Tiling.Quarters)));
            stack.Children.Add(arrange);
            var back = new TextBlock { Text = "Return to Previous Size", FontSize = 13, Margin = new Thickness(6, 8, 6, 2), Cursor = Cursors.Hand, Padding = new Thickness(4, 6, 4, 6) };
            back.SetResourceReference(TextBlock.ForegroundProperty, "MenuFg");
            back.MouseLeftButtonUp += delegate { Tiling.Move(target, Tiling.Spot.Restore); Close(); };
            stack.Children.Add(back);
            var card = new Border { Child = stack, CornerRadius = new CornerRadius(16), BorderThickness = new Thickness(1), Margin = new Thickness(18),
                Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 24, ShadowDepth = 4, Direction = 270, Opacity = 0.3 } };
            card.SetResourceReference(Border.BackgroundProperty, "MenuBg");
            card.SetResourceReference(Border.BorderBrushProperty, "MenuBorder");
            card.Opacity = 0;   // until it has its glass: then it springs in
            Content = card;
            // Liquid Glass under a light tint, taken while the card is still invisible, then the spring
            ContentRendered += delegate
            {
                try
                {
                    double dpi = App.Dpi;
                    var p0 = card.PointToScreen(new Point(0, 0));
                    var glass = Liquid.Card((int)p0.X, (int)p0.Y, (int)(card.ActualWidth * dpi), (int)(card.ActualHeight * dpi), 16 * dpi, dpi);
                    if (glass != null) { Liquid.Bare(card); card.Background = Liquid.Tinted(glass, !Theme.Dark, (Brush)Application.Current.Resources["MenuGlass"]); Liquid.Ink(card, Liquid.CardInk(glass)); }
                }
                catch (Exception ex) { App.Log(ex); }
                Motion.Appear(card, new Point(0.5, 0));
            };
            Deactivated += delegate { if (IsVisible) Close(); };
            KeyDown += (s, e) => { if (e.Key == Key.Escape) Close(); };
            Closed += delegate { if (open == this) open = null; };
            SourceInitialized += delegate { Native.MakeToolWindow(new WindowInteropHelper(this).Handle, false); };
        }

        void KeepOnScreen()
        {
            UpdateLayout();
            var b = DisplayLayout.Dip((Sys.Screens().FirstOrDefault(s => s.Monitor == Native.MonitorFromWindow(new WindowInteropHelper(this).Handle, 2)) ?? DisplayLayout.Selected).Work);
            Left = Math.Max(b.Left, Math.Min(Left, b.Right - ActualWidth));
            Top = Math.Max(b.Top, Math.Min(Top, b.Bottom - ActualHeight));
        }

        // the side-by-side layouts work on the front window: bring this one forward first
        void Arrange(Action a) { Native.Activate(target); Close(); Dispatcher.BeginInvoke(a, System.Windows.Threading.DispatcherPriority.Background); }

        static TextBlock Heading(string text)
        {
            var t = new TextBlock { Text = text, FontSize = 11.5, FontWeight = FontWeights.SemiBold, Margin = new Thickness(6, 4, 6, 6) };
            t.SetResourceReference(TextBlock.ForegroundProperty, "MenuFgDim");
            return t;
        }

        StackPanel Row(Tiling.Spot[] spots)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 6) };
            foreach (var s in spots) { var spot = s; row.Children.Add(Button(MacWindow.Diagram(spot), Tiling.Name(spot), () => { Tiling.Move(target, spot); Close(); })); }
            return row;
        }

        // a finger-sized button (56 x 44 DIP) with the layout drawn large
        static Border Button(FrameworkElement picture, string tip, Action click)
        {
            var b = new Border { Width = 56, Height = 44, Margin = new Thickness(3), CornerRadius = new CornerRadius(10), Background = Brushes.Transparent, Cursor = Cursors.Hand, ToolTip = tip,
                Child = new Viewbox { Width = 34, Height = 24, Child = picture } };
            b.MouseEnter += delegate { b.SetResourceReference(Border.BackgroundProperty, "Hover"); };
            b.MouseLeave += delegate { b.Background = Brushes.Transparent; };
            b.MouseLeftButtonUp += (s, e) => { e.Handled = true; click(); };
            return b;
        }

        // two windows side by side / four in quarters, drawn like Diagram's tiny screens
        static FrameworkElement Pair(bool sideBySide) { return Multi(new[] { new Rect(2.2, 2.2, 6.7, 9.6), new Rect(11.1, 2.2, 6.7, 9.6) }); }
        static FrameworkElement Quads() { return Multi(new[] { new Rect(2.2, 2.2, 6.7, 3.7), new Rect(11.1, 2.2, 6.7, 3.7), new Rect(2.2, 8.1, 6.7, 3.7), new Rect(11.1, 8.1, 6.7, 3.7) }); }
        static FrameworkElement Multi(Rect[] parts)
        {
            var c = new Grid { Width = 20, Height = 14 };
            var frame = new Border { CornerRadius = new CornerRadius(2.5), BorderThickness = new Thickness(1.1) };
            frame.SetResourceReference(Border.BorderBrushProperty, "MenuFg");
            c.Children.Add(frame);
            foreach (var r in parts)
            {
                var fill = new Border { CornerRadius = new CornerRadius(1), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(r.Left, r.Top, 0, 0), Width = r.Width, Height = r.Height };
                fill.SetResourceReference(Border.BackgroundProperty, "MenuFg");
                c.Children.Add(fill);
            }
            return c;
        }
    }

    class LightsWindow : Window
    {
        readonly IntPtr target;
        Rect area; bool zoomed; uint dpi;
        // Where the buttons were found each time the window was like this (maximized or not, this scale), so the lights are
        // back at once when it is again: the place as found, the part that answered the mouse, and the place as covered.
        class Place { public Rect Found, Covered; public Rect? Hits; public bool Widened; public TopRules.Look Top; public bool Crowded; }   // Crowded: something written on the left is in the lights' way
        readonly Dictionary<string, Place> places = new Dictionary<string, Place>();
        string State { get { return (zoomed ? "max " : "normal ") + dpi; } }
        bool unplaced;                                    // not known where the buttons are now: lights out of sight until it is
        bool retry; DateTime nextLook = DateTime.MinValue;
        bool away;                                        // the window went out of sight (minimized, another desktop, full screen)
        DateTime arriving = DateTime.MinValue;            // it's coming back, or changing size, with an animation: the lights wait for it to land
        readonly DispatcherTimer arrive = new DispatcherTimer();
        IntPtr hwnd;
        readonly Border patch = new Border();
        readonly Border catcher = new Border();   // the patch's full spot, under it: holds the pointer where the patch leaves the window's edge showing
        // The Mac way: the lights in the window's left corner, and if Windows draws the title bar, a cover over all of it.
        TopRules.Look head;
        readonly TopBar bar = new TopBar();
        readonly Border leftPatch = new Border { HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top }, leftCatcher = new Border { HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
        readonly StackPanel row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        readonly Grid[] beads = new Grid[3];
        readonly TextBlock name = new TextBlock { FontSize = 12.5, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false, TextTrimming = TextTrimming.CharacterEllipsis };
        List<TopRules.Span> spans, waitingSpans;          // the colours under the title bar, in the displays' real pixels
        int leftNeed; bool named; int plainMisses; int dressed = -1;
        readonly PictureJudge leftJudge = new PictureJudge();
        readonly Ellipse[] dots = new Ellipse[3];
        readonly TextBlock[] marks = new TextBlock[3];
        static readonly Color[] On = { Color.FromRgb(0xFF, 0x5F, 0x57), Color.FromRgb(0xFE, 0xBC, 0x2E), Color.FromRgb(0x28, 0xC8, 0x40) };
        const double D = 17, Gap = 9;   // bigger than a Mac's: they sit where Windows' wide buttons were
        public const double RowWidth = 3 * D + 2 * Gap + 14;   // the lights plus their right margin, in DIPs
        bool hover, active = true;
        WindowLights own;                                  // the macOS 27 buttons (null: the beads above)
        // The colours fade in when the pointer comes near (not only once it is on the buttons): the beads light up one after
        // another left to right.
        bool near; int lit;
        DispatcherTimer popStep;
        static readonly List<LightsWindow> Live = new List<LightsWindow>();
        static DispatcherTimer prox; static Native.POINT lastCursor;
        static readonly int[] OnTheRight = { 1, 2, 0 }, OnTheLeft = { 0, 1, 2 };   // yellow, green, red as Windows has them; a Mac's red, yellow, green
        int[] Order { get { return head.Left ? OnTheLeft : OnTheRight; } }
        int Rank(int bead) { return Array.IndexOf(Order, bead); }

        static void StartProximity()
        {
            if (prox != null) return;
            prox = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(50) };
            prox.Tick += delegate
            {
                Native.POINT p; if (!Native.GetCursorPos(out p)) return;
                if (p.X == lastCursor.X && p.Y == lastCursor.Y) return;
                lastCursor = p;
                foreach (var w in Live.ToArray()) w.Proximity(p);
            };
            prox.Start();
        }

        void Proximity(Native.POINT p)
        {
            bool n = false;
            if (!Gone && !concealed && !suspended && hwnd != IntPtr.Zero && IsVisible)
            {
                Native.RECT r;
                if (Native.GetWindowRect(hwnd, out r))
                {
                    double pad = 36 * k0();
                    if (head.Left) r.Right = r.Left + leftNeed;   // (the window reaches all the way across the title bar)
                    n = p.X >= r.Left - pad && p.X <= r.Right + pad && p.Y >= r.Top - pad && p.Y <= r.Bottom + pad;
                    if (n)   // the pointer is over the window these lights belong to (or the lights), not another one on top
                    {
                        var under = Native.GetAncestor(Native.WindowFromPoint(p), 2);
                        if (under != target && under != hwnd) n = false;
                    }
                }
            }
            if (n && !near)
            {
                near = true; lit = 0;
                if (popStep == null)
                {
                    popStep = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(55) };
                    popStep.Tick += delegate
                    {
                        if (lit >= 3 || !near) { popStep.Stop(); return; }
                        int bead = Order[lit]; lit++;
                        Paint();
                        if (lit >= 3) popStep.Stop();
                    };
                }
                popStep.Stop(); popStep.Start();
            }
            else if (!n && near) { near = false; lit = 0; if (popStep != null) popStep.Stop(); Paint(); }
        }
        DateTime sampled = DateTime.MinValue;
        // touch: how much the lights grow under a finger, and the timers for holding / resting on green
        const double Grow = 1.75;
        readonly ScaleTransform growT = new ScaleTransform(1, 1);
        bool grown, held;
        FrameworkElement green;
        readonly System.Windows.Threading.DispatcherTimer hold = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(550) };
        readonly System.Windows.Threading.DispatcherTimer rest = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(650) };
        readonly System.Windows.Threading.DispatcherTimer watch = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
        readonly System.Windows.Threading.DispatcherTimer resample = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(260) };
        readonly System.Windows.Threading.DispatcherTimer shrink = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1600) };
        EventHandler onSystem; Microsoft.Win32.PowerModeChangedEventHandler onPower; Microsoft.Win32.SessionSwitchEventHandler onSession;
        public bool Gone { get; private set; }
        public int Misses;          // lookups in a row that found no buttons (the window busy or mid-animation)
        public bool Covering { get { return shownOnce && !concealed; } }
        public void Retry() { retry = true; }   // the buttons are to be looked for again at the next Check
        bool suspended;             // the window is resting: lights out of sight until it's back

        // Out of sight by moving off the screen, never by hiding: WPF shows and hides a window through its render
        // thread, and doing that over and over (every minimize, restore, maximize and lookup, for every window) is
        // where a struggling graphics driver made it fail in a way that took all of GlassDock down. A window that
        // is shown once and only ever moved never goes through that.
        bool shownOnce, concealed;
        [DllImport("user32.dll")] static extern uint GetDpiForWindow(IntPtr h);
        void Conceal()
        {
            if (!shownOnce || concealed || hwnd == IntPtr.Zero) return;
            concealed = true; bar.Hide();
            Native.SetWindowPos(hwnd, IntPtr.Zero, -32000, -32000, 0, 0, Native.SWP_NOSIZE | Native.SWP_NOACTIVATE | 0x4 /* NOZORDER */);
        }

        public void Suspend(bool on)
        {
            if (suspended == on) return;
            suspended = on;
            if (on) Conceal(); else { sampled = DateTime.MinValue; Follow(); }
        }

        // Windows plays a short animation as a window opens, comes back or changes size, while it already reports where it will
        // end up. Lights put there at once would hang in the air, and a picture taken now would catch the animation.
        void Arrive()
        {
            var now = DateTime.UtcNow;
            moved = now.AddMilliseconds(-200);   // (the first picture a little after it has landed)
            int ms = SystemParameters.MinimizeAnimation ? 220 : 0;
            arriving = now.AddMilliseconds(ms);
            if (ms == 0) return;
            Conceal();
            arrive.Stop(); arrive.Interval = TimeSpan.FromMilliseconds(ms + 5); arrive.Start();
        }

        // Maximized, restored, or on a display with another scale: its buttons are somewhere else now. Where they were the last
        // time it was like this is used straight away, and checked in the background; the first time, they're looked for.
        void Moved(bool zoom, uint scale)
        {
            bool animated = zoom != zoomed;
            zoomed = zoom; dpi = scale; Misses = 0;
            judge.Forget(); sampled = DateTime.MinValue;
            if (flat != null) { patch.Background = Fill(flat); lastBar = flat; }   // the title bar's own colours, without the old corner
            Place p;
            leftJudge.Forget();
            if (places.TryGetValue(State, out p)) { area = p.Covered; leftChecked = p.Widened; Use(p); unplaced = false; } else { unplaced = true; Conceal(); }
            if (animated) Arrive();
            TrafficLights.Probe(target, this);
        }

        // Big lights for a fingertip (with their symbols), springing back after the finger lifts.
        void SetGrown(bool on)
        {
            if (on) shrink.Stop();
            if (grown == on) return;
            grown = on;
            Paint();
            if (on) Follow();   // the room to grow into first
            var a = new DoubleAnimation(on ? Grow : 1, TimeSpan.FromMilliseconds(600)) { EasingFunction = new Spring() };
            if (!on) a.Completed += delegate { if (!grown) Follow(); };   // then give the room back
            growT.BeginAnimation(ScaleTransform.ScaleXProperty, a);
            growT.BeginAnimation(ScaleTransform.ScaleYProperty, a);
        }

        // Move & Resize, under the green light.
        void OpenTiles()
        {
            if (green == null || !green.IsVisible) return;
            var p = own != null ? own.UnderGreen() : green.PointToScreen(new Point(0, green.ActualHeight));
            double k = VisualTreeHelper.GetDpi(this).DpiScaleX;
            shrink.Stop();
            TileChooser.Show(target, new Point(p.X / k, p.Y / k));
            if (grown) shrink.Start();
        }

        // While the window is being dragged or resized, the lights are moved with it every frame (the events
        // Windows sends about it arrive late and in bursts).
        bool tracking;
        public void Tracking(bool on)
        {
            if (on == tracking || (on && Gone)) return;
            tracking = on;
            if (on) CompositionTarget.Rendering += OnFrame; else { CompositionTarget.Rendering -= OnFrame; if (!Gone) Follow(); }
        }
        void OnFrame(object s, EventArgs e) { if (Gone || !Native.IsWindow(target)) Tracking(false); else Follow(); }
        protected override void OnClosed(EventArgs e) { Gone = true; Tracking(false); arrive.Stop(); Live.Remove(this); if (popStep != null) popStep.Stop(); Microsoft.Win32.SystemEvents.DisplaySettingsChanged -= onSystem; Microsoft.Win32.SystemEvents.PowerModeChanged -= onPower; Microsoft.Win32.SystemEvents.SessionSwitch -= onSession; resample.Stop(); watch.Stop(); bar.Close(); base.OnClosed(e); }

        public LightsWindow(IntPtr target, Rect area, Rect? hits, TopRules.Look top, bool zoomed, uint dpi)
        {
            this.target = target; this.area = area; this.zoomed = zoomed; this.dpi = dpi; head = top;
            places[State] = new Place { Found = area, Covered = area, Hits = hits, Top = top };
            nextLook = DateTime.UtcNow.AddMilliseconds(900);
            moved = DateTime.UtcNow.AddMilliseconds(-200);   // it may still be opening: no picture just yet
            arrive.Tick += delegate { arrive.Stop(); Follow(); };
            WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent; ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false; ShowActivated = false; Focusable = false; Title = "GlassDock Traffic Lights";
            string[] glyphs = { "✕", "−", "+" };
            if (WindowLights.On)
            {
                own = new WindowLights(D, Order);
                own.Press += Press; own.Tiles += OpenTiles; own.Finger += () => SetGrown(true);
                green = own;   // (Dress puts them in the row)
            }
            else foreach (int i in new[] { 1, 2, 0 })
            {
                int which = i;
                var g = new Grid { Width = D, Height = D, Cursor = Cursors.Arrow, Background = Brushes.Transparent };
                dots[i] = new Ellipse { Width = D, Height = D, StrokeThickness = 0.6 };
                marks[i] = new TextBlock { Text = glyphs[i], FontSize = i == 0 ? 10 : 13, FontWeight = FontWeights.Normal, Foreground = new SolidColorBrush(Color.FromArgb(135, 60, 20, 0)),
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, i == 0 ? 0 : -2, 0, 0), Opacity = 0, IsHitTestVisible = false };
                // the reflections: light caught in the bottom of the bead, and a bright window reflection across its top
                var glow = new Ellipse { Width = D * 0.8, Height = D * 0.5, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 1), IsHitTestVisible = false,
                    Fill = new RadialGradientBrush(Color.FromArgb(0, 255, 255, 255), Color.FromArgb(0, 255, 255, 255)) { Center = new Point(0.5, 0.85), GradientOrigin = new Point(0.5, 0.95), RadiusX = 0.6, RadiusY = 0.7 } };
                var shine = new Ellipse { Width = D * 0.66, Height = D * 0.42, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, D * 0.07, 0, 0), IsHitTestVisible = false,
                    Fill = new LinearGradientBrush(Color.FromArgb(0, 255, 255, 255), Color.FromArgb(0, 255, 255, 255), 90) };
                g.Children.Add(dots[i]); g.Children.Add(glow); g.Children.Add(shine); g.Children.Add(marks[i]);
                g.PreviewMouseLeftButtonDown += (s, e) =>
                {
                    if (e.StylusDevice != null) SetGrown(true);   // a finger or pen: big lights, as on a Mac's touchscreen
                    if (which == 2) { held = false; hold.Start(); }
                };
                g.MouseLeftButtonUp += (s, e) =>
                {
                    e.Handled = true; hold.Stop();
                    if (which == 2 && held) { held = false; return; }   // the hold opened Move & Resize instead
                    Press(which);
                };
                if (which == 2)
                {
                    green = g;
                    g.MouseEnter += delegate { if (Mouse.LeftButton != MouseButtonState.Pressed) rest.Start(); };
                    g.MouseLeave += delegate { rest.Stop(); hold.Stop(); };
                }
                beads[i] = g;   // (Dress puts them in the row)
            }
            row.MouseEnter += delegate { hover = true; Paint(); };
            row.MouseLeave += delegate { hover = false; Paint(); };
            // touch: grow on the first touch, shrink a moment after the last finger lifts
            row.PreviewTouchDown += delegate { SetGrown(true); };
            row.TouchUp += delegate { shrink.Stop(); shrink.Start(); };
            row.TouchLeave += delegate { shrink.Stop(); shrink.Start(); };
            row.RenderTransform = growT;
            hold.Tick += delegate { hold.Stop(); held = true; OpenTiles(); };
            rest.Tick += delegate { rest.Stop(); if (green != null && green.IsMouseOver && Mouse.LeftButton != MouseButtonState.Pressed) OpenTiles(); };
            shrink.Tick += delegate { shrink.Stop(); SetGrown(false); };
            resample.Tick += delegate { resample.Stop(); sampled = DateTime.MinValue; Follow(); };
            // keeps looking at the title bar under the lights (its colour changes: active / inactive, a tab, a theme)
            // the front window's title bar twice a second (it changes most: hover, tabs, focus); the rest every 3 s
            watch.Tick += delegate { if (tracking && !hauling && !ScreenMap.InMoveSize(target)) Tracking(false);   // (let go without a word)
                if (!Gone && shownOnce && !concealed && !tracking && !suspended && !unplaced && (active || (DateTime.UtcNow - sampled).TotalSeconds > 1.5)) Follow();
                if (lastBar != null && (DateTime.UtcNow - refreshed).TotalSeconds > 6)   // a fresh brush now and then: a layered window that went black after a graphics reset paints itself again
                { refreshed = DateTime.UtcNow; patch.Background = Fill(lastBar); } };
            watch.Start();
            Live.Add(this); StartProximity();
            // after a display change, sleep or unlock the picture is taken again (and the layered window painted anew)
            Action again = () => Dispatcher.BeginInvoke(new Action(() => { if (!Gone) { judge.Forget(); sampled = DateTime.MinValue; refreshed = DateTime.MinValue; } }));
            onSystem = (s, e) => again(); onPower = (s, e) => again(); onSession = (s, e) => again();
            Microsoft.Win32.SystemEvents.DisplaySettingsChanged += onSystem; Microsoft.Win32.SystemEvents.PowerModeChanged += onPower; Microsoft.Win32.SystemEvents.SessionSwitch += onSession;
            RenderOptions.SetBitmapScalingMode(patch, BitmapScalingMode.NearestNeighbor);
            RenderOptions.SetBitmapScalingMode(leftPatch, BitmapScalingMode.NearestNeighbor);
            Dress();
            patch.HorizontalAlignment = HorizontalAlignment.Right; patch.VerticalAlignment = VerticalAlignment.Top;
            // (the window can be bigger than the patch while the lights are grown: the rest of it is transparent,
            // and clicks there go straight through to the app)
            var holder = new Grid();
            catcher.HorizontalAlignment = HorizontalAlignment.Right; catcher.VerticalAlignment = VerticalAlignment.Top;
            catcher.Background = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0));   // invisible, but takes the pointer
            leftCatcher.Background = catcher.Background;
            holder.Children.Add(catcher); holder.Children.Add(leftCatcher);
            holder.Children.Add(patch); holder.Children.Add(leftPatch);
            holder.MouseLeftButtonDown += (s, e) => Grab(e);
            holder.MouseRightButtonUp += (s, e) => { if (head.Left) { e.Handled = true; Native.PostMessage(target, 0x0313 /* the menu a right-click on a title bar opens */, IntPtr.Zero, Pointer()); } };
            Content = holder;
            SourceInitialized += delegate
            {
                hwnd = new WindowInteropHelper(this).Handle;
                Native.MakeToolWindow(hwnd, true);
                Glass.Exclude(hwnd);   // out of screen capture (so the title bar under it can be sampled) -- unless someone else is capturing
            };
            Paint();
        }

        // The lights where they belong: a Mac's order and size on the left, or where Windows' buttons were on the right.
        // (Only their place, order and size: how they look is up to the constructor and Paint.)
        const double LeftSize = 14, LeftMargin = 12;
        bool Hidden { get { return head.Left && head.Bar > 0; } }   // Windows' title bar is under a cover
        void Use(Place p)
        {
            int before = !head.Left ? 0 : head.Bar > 0 ? 2 : 1;
            head = p.Top; if (p.Crowded) head.Left = false;
            Dress();
            if (before == (!head.Left ? 0 : head.Bar > 0 ? 2 : 1)) return;
            // another kind of top than it had: nothing from the old one is of use
            patch.Background = leftPatch.Background = null; lastBar = flat = null; judge.Forget(); leftJudge.Forget();
            spans = waitingSpans = null; plainMisses = 0; named = false; name.Text = ""; bar.Hide();
        }

        void Dress()
        {
            int now = head.Left ? 1 : 0; if (now == dressed) return;
            dressed = now;
            row.Children.Clear(); patch.Child = null; leftPatch.Child = null;
            // (on the left both sit in a grid of their own: out of it, or they can't be put anywhere else)
            foreach (var part in new FrameworkElement[] { name, row }) { var old = part.Parent as Panel; if (old != null) old.Children.Remove(part); }
            if (own != null) { own.Place(head.Left ? LeftSize : D, Order); row.Children.Add(own); }
            else for (int n = 0; n < 3; n++) { var b = beads[Order[n]]; b.Margin = new Thickness(0, 0, n < 2 ? Gap : 0, 0); row.Children.Add(b); }
            row.HorizontalAlignment = head.Left ? HorizontalAlignment.Left : HorizontalAlignment.Right;
            row.Margin = head.Left ? new Thickness(LeftMargin, 0, 0, 0) : new Thickness(0, 0, 14, 0);
            row.LayoutTransform = head.Left && own == null ? new ScaleTransform(LeftSize / D, LeftSize / D) : null;
            row.RenderTransformOrigin = new Point(head.Left ? 0 : 1, 0);
            if (head.Left)
            {
                name.Margin = new Thickness(TopRules.Room, 0, 0, 0);
                var both = new Grid(); both.Children.Add(name); both.Children.Add(row);
                leftPatch.Child = both;
            }
            else patch.Child = row;
            painted = "";
        }

        // On the left the patch over Windows' buttons is empty, and it and the lights' corner are a title bar like the rest of
        // it: they drag the window, a double-click zooms it, a right-click opens its menu.
        void Grab(MouseButtonEventArgs e)
        {
            if (!head.Left || row.IsMouseOver) return;
            e.Handled = true;
            if (e.ClickCount == 2)
            {
                if ((Native.GetWindowLong(target, Native.GWL_STYLE) & 0x00010000 /* WS_MAXIMIZEBOX */) != 0) Press(2);
                return;
            }
            Native.SetForegroundWindow(target);
            ReleaseCapture();
            Native.PostMessage(target, 0x0112 /* WM_SYSCOMMAND */, (IntPtr)0xF012 /* move, by its title bar */, Pointer());
            // The app moves itself, with everything Windows does on the way (snapping). One that doesn't take the button for
            // pressed, since it was pressed over the lights, is moved along with the pointer instead.
            grabbed = Pointer(); grabTime = DateTime.UtcNow; hauling = false;
            if (haul == null) { haul = new DispatcherTimer(DispatcherPriority.Send) { Interval = TimeSpan.FromMilliseconds(8) }; haul.Tick += delegate { Haul(); }; }
            haul.Start();
        }

        DispatcherTimer haul; IntPtr grabbed; DateTime grabTime; bool hauling; Native.RECT hauledFrom; string lastDrag = "";
        [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
        [DllImport("user32.dll")] static extern int GetSystemMetrics(int i);
        void Haul()
        {
            bool down = GetAsyncKeyState(GetSystemMetrics(23 /* SM_SWAPBUTTON */) != 0 ? 2 : 1) < 0;
            if (Gone || !down || !Native.IsWindow(target)) { haul.Stop(); if (hauling) { hauling = false; if (!Gone) Tracking(false); } return; }
            if (!hauling)
            {
                if (ScreenMap.InMoveSize(target)) { haul.Stop(); lastDrag = "by itself"; return; }
                if ((DateTime.UtcNow - grabTime).TotalMilliseconds < 90 || Native.IsZoomed(target)) return;
                hauling = true; lastDrag = "along with the pointer"; hauledFrom = ScreenMap.Real(() => { Native.RECT w; Native.GetWindowRect(target, out w); return w; });
                Tracking(true);
            }
            long a = grabbed.ToInt64(), b = Pointer().ToInt64();
            int dx = (short)(b & 0xFFFF) - (short)(a & 0xFFFF), dy = (short)(b >> 16 & 0xFFFF) - (short)(a >> 16 & 0xFFFF);
            ScreenMap.Real(() => Native.SetWindowPos(target, IntPtr.Zero, hauledFrom.Left + dx, hauledFrom.Top + dy, 0, 0, Native.SWP_NOSIZE | Native.SWP_NOACTIVATE | 0x4 /* NOZORDER */ | 0x4000 /* ASYNCWINDOWPOS */));
        }
        [DllImport("user32.dll")] static extern bool ReleaseCapture();
        static IntPtr Pointer() { var p = new Native.POINT(); ScreenMap.Real(() => Native.GetCursorPos(out p)); return (IntPtr)((p.Y << 16) | (p.X & 0xFFFF)); }

        // The buttons were found (again).
        public void Set(Rect found, Rect? hits, TopRules.Look look)
        {
            Misses = 0; retry = false;
            if (Native.IsZoomed(target) != zoomed || GetDpiForWindow(target) != dpi) { Follow(); return; }   // changed since: Follow has it looked for again
            unplaced = false;
            Place p;
            if (places.TryGetValue(State, out p) && Same(p.Found, found) && p.Top.Left == look.Left && p.Top.Bar == look.Bar) { p.Hits = hits; area = p.Covered; nextLook = DateTime.UtcNow.AddSeconds(8); Follow(); return; }   // right where the lights are
            nextLook = DateTime.UtcNow.AddMilliseconds(900);   // once more when the app has surely finished laying itself out
            places[State] = new Place { Found = found, Covered = found, Hits = hits, Top = look };
            Use(places[State]); leftJudge.Forget();
            area = found; leftChecked = false; sampled = DateTime.MinValue;
            Follow();
        }
        static bool Same(Rect a, Rect b) { return Math.Abs(a.Left - b.Left) <= 2 && Math.Abs(a.Top - b.Top) <= 1 && Math.Abs(a.Width - b.Width) <= 2 && Math.Abs(a.Height - b.Height) <= 1; }

        // Now and then: are the buttons still there, and is the picture under the lights still right?
        public void Check()
        {
            if (!Native.IsWindow(target) || suspended) return;
            var now = DateTime.UtcNow;
            if (retry)
            {
                retry = false;
                if (Misses >= 2) Conceal();   // the last try sees the corner itself
                TrafficLights.Probe(target, this);
            }
            else if (!unplaced && !concealed && !tracking && now >= nextLook)
            {
                Place p; nextLook = now.AddSeconds(!active ? 20 : head.Left && head.Bar == 0 ? 1.5 : 4);   // (sooner where the app could put a tab under the lights)
                if (places.TryGetValue(State, out p) && p.Hits != null) TrafficLights.LookAgain(target, this, p.Hits.Value, p.Found, p.Top);
            }
            if ((now - sampled).TotalMilliseconds > 1500) Follow();
        }

        // A title bar that hasn't changed between looks gets looked at less and less often (a screen grab is the dearest thing this
        // window does while nothing happens); any change -- or the window moving, or switching front/back -- starts the quick looks again.
        int steady, lastHash; bool hashed;
        bool Unchanged(byte[] px)
        {
            if (px == null) { steady = 0; return false; }
            int h = 17;
            unchecked { for (int i = 0; i + 3 < px.Length; i += 4) h = h * 31 + BitConverter.ToInt32(px, i); }
            bool same = hashed && h == lastHash;
            lastHash = h; hashed = true;
            if (same) { if (steady < 100) steady++; } else steady = 0;
            return same;
        }
        int LookGap() { return steady < 3 ? 250 : steady < 8 ? 700 : active ? 1500 : 4000; }

        // Onto the buttons' spot, right above the window in the stack.
        public void Follow()
        {
            if (Gone || hwnd == IntPtr.Zero) return;
            if (!Native.IsWindow(target)) { Conceal(); return; }
            if (suspended || !Native.IsWindowVisible(target) || Native.IsIconic(target) || Native.IsCloaked(target) || TrafficLights.FullScreen(target)) { away = true; Conceal(); return; }
            uint scaleNow = GetDpiForWindow(target); bool zoomNow = Native.IsZoomed(target);
            if (away) { away = false; if (zoomNow == zoomed) Arrive(); }
            // maximized, restored (even mid-animation), or on a display with another scale: the buttons have moved
            if (zoomNow != zoomed || scaleNow != dpi) Moved(zoomNow, scaleNow);
            if (unplaced || DateTime.UtcNow < arriving) { Conceal(); return; }
            var mon = Native.MonitorFromWindow(target, 2);
            Native.RECT real, fr; if (!ScreenMap.Frame(target, out real, out fr)) return;
            var shape = fr;   // (in the displays' real pixels)
            double own; fr = ScreenMap.ToOwn(fr, mon, out own);
            // cover the buttons edge to edge, with a pixel or two to spare: up to the frame's top and right when they
            // stop short of them, a little further left (the minimize button's hover shading starts there), and one row
            // lower (some apps draw a hairline under the buttons)
            double ax = area.Left * own, ay = area.Top * own, aw = area.Width * own, ah = area.Height * own, px1 = k0();
            if (ay > 0 && ay <= 10 * px1) { ah += ay; ay = 0; }
            if (ax + aw < 0 && ax + aw >= -6 * px1) aw = -ax;
            ax -= Math.Round(4 * px1); aw += Math.Round(4 * px1); ah += Math.Round(px1);
            if (Hidden) { ay = 0; ah = head.Bar * own; }   // all of Windows' title bar
            int x = (int)Math.Round(fr.Right + ax), y = (int)Math.Round(fr.Top + ay), w = (int)Math.Round(aw), h = (int)Math.Round(ah);
            double k = hwnd != IntPtr.Zero ? VisualTreeHelper.GetDpi(this).DpiScaleX : App.Dpi;
            if (k <= 0) k = App.Dpi;
            // Where the patch meets the window's top and right edges it stops a pixel short, and where it meets the
            // corner it curves a little wider than Windows does: so the window's own outline and its own rounded
            // corner always show, exactly, instead of a copy of them. Those few pixels are still the patch's (an
            // almost clear layer under it), so the pointer never reaches the real buttons there and lights one up.
            bool atTop = ay <= 0, atRight = ax + aw >= 0, zoomedNow = zoomNow;
            // flush with the window's edges -- the picture under the lights carries the window's own outline and
            // corner (those pixels are never erased, see Process), so the patch's edge is the window's edge
            int it = 0, ir = 0;
            edgeTop = atTop; edgeRight = atRight;
            bool corner = !zoomedNow && Environment.OSVersion.Version.Build >= 22000 && atTop && atRight;
            catcher.Width = w / k; catcher.Height = h / k;
            patch.Width = (w - ir) / k; patch.Height = (h - it) / k;
            patch.Margin = new Thickness(0, it / k, ir / k, 0);
            // the corner this window really has: GlassDock's cut-out if it's on it, else Windows' own 8 px (scaled)
            double actual = WindowCorners.RadiusPx(target);
            double cornerPx = (actual > 0 ? actual : 8 * (scaleNow == 0 ? 96 : scaleNow) / 96.0) * own;
            patch.CornerRadius = new CornerRadius(0, corner ? cornerPx / k : 0, 0, 0);
            // on the left: from the window's left edge, as wide as the lights need (or what's written there, see SampleLeft)
            int far = x + w - (int)Math.Round((double)fr.Left);
            if (head.Left)
            {
                int room = (int)Math.Round(TopRules.Room * px1);
                if (leftNeed < room || head.Bar > 0) leftNeed = room;
                leftCatcher.Width = leftPatch.Width = leftNeed / k; leftCatcher.Height = leftPatch.Height = h / k;
                leftPatch.CornerRadius = new CornerRadius(!zoomedNow && atTop ? cornerPx / k : 0, 0, 0, 0);
            }
            else { leftNeed = 0; leftPatch.Width = leftPatch.Height = leftCatcher.Width = leftCatcher.Height = 0; }
            // the window moved or changed size: no fresh picture of its title bar until it has been still a moment
            if (x != lastX || y != lastY || w != lastW || h != lastH) { bool before = lastW != 0; lastX = x; lastY = y; lastW = w; lastH = h; if (before) moved = DateTime.UtcNow; steady = 0; }
            // grown lights get room to the left and below (transparent, so the app underneath still takes clicks)
            int ww = head.Left ? Math.Max(w, far) : w, wh = h;
            if (grown) { ww = Math.Max(ww, (int)Math.Ceiling((RowWidth * Grow + 12) * k)); wh = Math.Max(h, (int)Math.Ceiling(((h / k - D) / 2 + D * Grow + 10) * k)); }
            bool fore = Native.GetAncestor(Native.GetForegroundWindow(), 2) == target;
            if (fore != active) { active = fore; if (fore && nextLook > DateTime.UtcNow.AddMilliseconds(600)) nextLook = DateTime.UtcNow.AddMilliseconds(600); sampled = DateTime.MinValue; resample.Stop(); resample.Start(); }   // and again once the app has repainted
            if ((DateTime.UtcNow - sampled).TotalMilliseconds > LookGap()) { if (Hidden) SampleUnder(fr, y, h, own); else Sample(x, y + it, w - ir, h - it); if (head.Left && head.Bar == 0) SampleLeft(fr.Left, y, h, own); }
            if (Hidden) patch.Background = leftPatch.Background = Brushes.Transparent;   // (the cover shows, the lights are on it)
            if (Hidden ? spans == null : patch.Background == null || (head.Left && leftPatch.Background == null)) { Conceal(); return; }   // nothing to show over the buttons yet
            // Right above the window in the stack: just under whatever window is above it -- skipping the
            // always-on-top ones (the Dock, the menu bar), which would make the lights always-on-top too and leave
            // them floating over the next app -- or at the top of the ordinary windows when it's the front one.
            const int TOPMOST = 0x8;
            bool targetTop = (Native.GetWindowLong(target, Native.GWL_EXSTYLE) & TOPMOST) != 0;
            var above = Native.GetWindow(target, 3 /* GW_HWNDPREV */);
            while (above != IntPtr.Zero && (above == hwnd || bar.Is(above) || (!targetTop && (Native.GetWindowLong(above, Native.GWL_EXSTYLE) & TOPMOST) != 0)))
                above = Native.GetWindow(above, 3);
            bool meTop = (Native.GetWindowLong(hwnd, Native.GWL_EXSTYLE) & TOPMOST) != 0;
            // already there, right above its window: nothing to move (this is asked on every change of any window)
            Native.RECT at;
            var next = Native.GetWindow(hwnd, 2 /* GW_HWNDNEXT */); if (bar.Is(next)) next = Native.GetWindow(next, 2);   // (the cover goes between the lights and the window)
            bool there = !concealed && shownOnce && meTop == targetTop && Native.GetWindowRect(hwnd, out at) && at.Left == x + w - ww && at.Top == y && at.Right == x + w && at.Bottom == y + wh && next == target;
            if (!there)
            {
                if (!targetTop && meTop) Native.SetWindowPos(hwnd, (IntPtr)(-2) /* HWND_NOTOPMOST */, 0, 0, 0, 0, Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
                var after = above != IntPtr.Zero ? above : targetTop ? (IntPtr)(-1) /* HWND_TOPMOST */ : IntPtr.Zero /* HWND_TOP */;
                Native.SetWindowPos(hwnd, after, x + w - ww, y, ww, wh, Native.SWP_NOACTIVATE);
            }
            concealed = false;
            if (!shownOnce) { shownOnce = true; Show(); }
            if (Hidden)
            {
                // the window's own corner and outline stay in view: its cut-out, or Windows' rounding with its thin line
                double kr = (scaleNow == 0 ? 96 : scaleNow) / 96.0;
                bool win11 = Environment.OSVersion.Version.Build >= 22000, square = zoomedNow || Snapped(target, shape);
                bar.Show(target, hwnd, shape, head.Bar, spans, Called(), active, actual > 0 ? actual : square || !win11 ? 0 : 8 * kr, actual > 0 || zoomedNow ? 0 : 1, (int)Math.Round(TopRules.Room * kr), kr);
            }
            else bar.Hide();
            if (named) name.Text = Called();
            Paint();
        }

        // The covered title bar with the lights on it, as it looks now (premultiplied BGRA), for the effects' pictures of the window:
        // a window's own picture has Windows' title bar in it.
        public byte[] TopPicture(out int w, out int h)
        {
            w = bar.Width; h = bar.Height;
            if (!Hidden || concealed || bar.Picture == null) return null;
            var px = (byte[])bar.Picture.Clone();
            try
            {
                double k = VisualTreeHelper.GetDpi(this).DpiScaleX; int pw = Math.Min(w, (int)(leftPatch.ActualWidth * k)), ph = Math.Min(h, (int)(leftPatch.ActualHeight * k));
                if (pw < 4 || ph < 4) return px;
                var beadsNow = new RenderTargetBitmap(pw, ph, 96 * k, 96 * k, PixelFormats.Pbgra32); beadsNow.Render(leftPatch);
                var b = new byte[pw * 4 * ph]; beadsNow.CopyPixels(b, pw * 4, 0);
                for (int y = 0; y < ph; y++)
                    for (int x = 0; x < pw; x++) { int i = (y * pw + x) * 4, o = (y * w + x) * 4, rest = 255 - b[i + 3]; for (int c = 0; c < 4; c++) px[o + c] = (byte)Math.Min(255, b[i + c] + px[o + c] * rest / 255); }
            }
            catch (Exception ex) { App.Log(ex); }
            return px;
        }

        public int? TopColour(bool right) { return Hidden && !concealed && spans != null ? spans[right ? spans.Count - 1 : 0].Color : (int?)null; }

        static bool Snapped(IntPtr h, Native.RECT frame)
        {
            Native.RECT b = new Native.RECT(), work = new Native.RECT();
            return ScreenMap.Real(() => ScreenMap.Bounds(Native.MonitorFromWindow(h, 2), out b, out work)) && CornerRules.Docked(frame, b, work);
        }

        string Called() { var t = new System.Text.StringBuilder(260); GetWindowText(target, t, 260); return t.ToString(); }

        // The colours right under Windows' title bar, for the cover over it: a few rows of the app's own content.
        // (A picture of the title bar itself will do while there's nothing plain under it.)
        void SampleUnder(Native.RECT fr, int y, int h, double own)
        {
            sampled = DateTime.UtcNow;
            if (tracking || (DateTime.UtcNow - moved).TotalMilliseconds < 450) { sampled = DateTime.UtcNow.AddMilliseconds(-700); resample.Stop(); resample.Start(); return; }
            double k = k0(); int side = (int)Math.Round(3 * k), at = y + h + (int)Math.Round(k), rows = Math.Max(3, (int)Math.Round(4 * k)), left = fr.Left + side, wide = fr.Right - fr.Left - 2 * side;
            if (wide < 40 || fr.Bottom < at + rows + 8) { if (spans == null) spans = Guess(); return; }
            Action<byte[]> take = px =>
            {
                if (Unchanged(px) && spans != null) return;
                var found = px == null || Glass.BlackShare(px) > 0.999 && spans == null && plainMisses++ < 2 ? null : TopRules.Spans(px, wide, rows, k);
                if (found == null)
                {
                    waitingSpans = null;
                    if (spans == null && ++plainMisses >= 3) spans = OwnColour(left, y, wide, h, k) ?? Guess();
                    else if (spans == null) { resample.Stop(); resample.Start(); }
                    return;
                }
                for (int i = 0; i < found.Count; i++)
                {
                    var s = found[i];
                    s.Left = i == 0 ? 0 : (int)Math.Round((s.Left + side) / own); s.Right = i == found.Count - 1 ? (int)Math.Round((fr.Right - fr.Left) / own) : (int)Math.Round((s.Right + side) / own);
                    found[i] = s;
                }
                if (spans != null && !TopRules.Same(spans, found) && !TopRules.Same(waitingSpans, found)) { waitingSpans = found; resample.Stop(); resample.Start(); return; }   // changed: once it's the same twice (not while something scrolls by)
                spans = found; waitingSpans = null; plainMisses = 0;
                grayOff = TopRules.IsLight(spans[0].Color) ? Color.FromRgb(0xDD, 0xDD, 0xDF) : Color.FromRgb(0x5A, 0x5A, 0x5E);
            };
            if (Covered(left, at, wide, rows) || !OnScreen(left, at, wide, rows)) { if (spans == null || (DateTime.UtcNow - printed).TotalSeconds > 3) PrintSample(left, at, wide, rows, take); return; }
            lastSource = "under"; byte[] seen = null;
            try { seen = Shot(left, at, wide, rows); } catch { }
            take(seen);
        }

        // Windows' own title bar, where nothing under it is plain (the cover is out of screen pictures, unless they're allowed to show it).
        List<TopRules.Span> OwnColour(int x, int y, int w, int h, double k)
        {
            if (Glass.Lifted || !Settings.LiveGlass || Covered(x, y, w, h) || !OnScreen(x, y, w, h)) return null;
            try { int up = (int)Math.Round(3 * k), n = Math.Max(2, (int)Math.Round(3 * k)); var s = TopRules.Spans(Shot(x, y + up, w, n), w, n, k); return s == null ? null : new List<TopRules.Span> { new TopRules.Span { Right = w, Color = s[0].Color } }; }
            catch { return null; }
        }

        List<TopRules.Span> Guess()
        {
            int dark; bool d = Native.DwmGetWindowAttribute(target, 20 /* dark title bar */, out dark, 4) == 0 && dark != 0;
            return new List<TopRules.Span> { new TopRules.Span { Right = 1, Color = d ? 0x202020 : 0xF3F3F3 } };
        }

        static byte[] Shot(int x, int y, int w, int h) { var img = Icons.CaptureScreen(x, y, w, h); var px = new byte[w * 4 * h]; img.CopyPixels(px, w * 4, 0); return px; }

        // The left corner of a title bar the app draws itself: its picture without the app's icon and name. The name goes back
        // beside the lights; if it can't be taken out cleanly, the lights go to the right after all.
        void SampleLeft(int x, int y, int h, double own)
        {
            if (tracking || (DateTime.UtcNow - moved).TotalMilliseconds < 450) return;   // (Sample has it tried again)
            int w = Math.Max((int)Math.Round(TopRules.Room * k0()), (int)Math.Round(head.Free * own));
            bool screen = !(Glass.Lifted || !Settings.LiveGlass || Covered(x, y, w, h) || !OnScreen(x, y, w, h));
            if (!screen) { if (leftPatch.Background == null || (DateTime.UtcNow - printed).TotalSeconds > 3) PrintSample(x, y, w, h, px => { if (px != null) ProcessLeft(px, w, h, false); }); return; }
            try { ProcessLeft(Shot(x, y, w, h), w, h, true); } catch { }
        }

        void ProcessLeft(byte[] px, int W, int H, bool fromScreen)
        {
            var before = (byte[])px.Clone();
            var p = TitleBarPicture.Clean(Mirror(px, W, H), W, H, edgeTop, true, Glass.BlackShare(px) > 0.5);   // (mirrored: the window's edge is on the left here)
            bool take = leftJudge.Accept(p, fromScreen, active);
            if (leftJudge.Again) { resample.Stop(); resample.Start(); }
            if (!take) return;
            double k = k0(); bool written; int need = (int)Math.Round(TopRules.Room * k);
            int end = TopRules.CleanEnd(before, W, H, p.Rows, need, W, (int)Math.Round(12 * k), out written);
            if (end == 0)
            {
                Place place; if (places.TryGetValue(State, out place)) { place.Crowded = true; Use(place); sampled = DateTime.MinValue; }
                return;
            }
            var all = Mirror(p.Pixels, W, H); var cut = new byte[end * 4 * H];
            for (int r = 0; r < H; r++) Buffer.BlockCopy(all, r * W * 4, cut, r * end * 4, end * 4);
            var picture = BitmapSource.Create(end, H, 96, 96, PixelFormats.Bgra32, null, cut, end * 4); picture.Freeze();
            leftPatch.Background = Fill(picture); leftNeed = end; named = written;
            name.Text = written ? Called() : ""; name.Foreground = new SolidColorBrush(p.Light ? Color.FromArgb(205, 0, 0, 0) : Color.FromArgb(205, 255, 255, 255));
        }

        static byte[] Mirror(byte[] px, int W, int H)
        {
            var to = new byte[px.Length];
            for (int r = 0; r < H; r++) for (int c = 0; c < W; c++) Buffer.BlockCopy(px, (r * W + c) * 4, to, (r * W + W - 1 - c) * 4, 4);
            return to;
        }

        // What the title bar looks like under the buttons, without them: this patch is out of screen capture, so a
        // capture of its spot shows the app's own buttons. Each row's background is the colour most of that row has
        // (the symbols are thin lines, a small part of it); pixels that stand out from it -- the symbols and their
        // soft edges -- are painted over with it, and everything else is kept as it is. So the patch carries the
        // title bar's real shading (Mica, gradients, a border line along the top) instead of one flat colour.
        void Sample(int x, int y, int w, int h)
        {
            sampled = DateTime.UtcNow;
            if (w < 4 || h < 4) return;
            // A picture taken at the wrong moment would stay on the title bar: so none while the window is being
            // dragged, resized or animated (it's tried again shortly). When something else is over that spot (a menu,
            // a tooltip, another window) or part of it is off the screen, the window is asked to draw itself instead.
            if (tracking || (DateTime.UtcNow - moved).TotalMilliseconds < 450) { sampled = DateTime.UtcNow.AddMilliseconds(-700); resample.Stop(); resample.Start(); return; }
            if (Glass.Lifted || !Settings.LiveGlass || Covered(x, y, w, h) || !OnScreen(x, y, w, h)) { PrintSample(x, y, w, h); return; }
            lastSource = "screen";   // (shown in captures, the screen would show the patch itself)
            try
            {
                if (!leftChecked && WidenIfInk(x, y, h)) return;
                var img = Icons.CaptureScreen(x, y, w, h);
                int W = img.PixelWidth, H = img.PixelHeight;
                var px = new byte[W * 4 * H]; img.CopyPixels(px, W * 4, 0);
                if (Unchanged(px) && patch.Background != null) return;   // the same picture again: nothing to redo
                Process(px, W, H, true);
            }
            catch { }
        }

        // Some apps' buttons answer the mouse over less than they cover (Opera, Paint). The lights are sized to what
        // answers; if that is less than three standard buttons (46 px each) and the part that would be missing still
        // shows ink -- the minimize button's dash -- the lights are widened to the standard width, once per lookup.
        bool leftChecked;
        bool WidenIfInk(int x, int y, int h)
        {
            leftChecked = true;
            Place place; places.TryGetValue(State, out place); if (place != null) place.Widened = true;
            double k = k0();
            int std = (int)Math.Round(3 * 46 * k), have = (int)Math.Round(area.Width);
            int missing = std - have;
            if (missing < 4 || missing > 70 * k || h < 6) return false;
            int strip = missing + 4;
            if (x - strip < 0 || !OnScreen(x - strip, y, strip, h)) return false;
            var img = Icons.CaptureScreen(x - strip, y, strip, h);
            int W = img.PixelWidth, H = img.PixelHeight;
            var px = new byte[W * 4 * H]; img.CopyPixels(px, W * 4, 0);
            int ink = 0;
            for (int r = 2; r < H - 2; r++)
            {
                var row = new int[W];
                for (int c = 0; c < W; c++) row[c] = px[r * W * 4 + c * 4 + 2];
                var sorted = (int[])row.Clone(); Array.Sort(sorted);
                int med = sorted[W / 2];
                for (int c = 0; c < W; c++) if (Math.Abs(row[c] - med) > 60) ink++;
            }
            if (ink < 6) return false;
            area = new Rect(area.X - missing, area.Y, std, area.Height);
            if (place != null) place.Covered = area;
            sampled = DateTime.MinValue;
            Follow();
            return true;
        }

        // The window draws itself into a picture (works when it's covered), off the UI thread -- an app that's slow
        // to draw doesn't hold GlassDock up -- at most every few seconds per window.
        bool printing; DateTime printed = DateTime.MinValue;
        void PrintSample(int x, int y, int w, int h) { PrintSample(x, y, w, h, null); }
        void PrintSample(int x, int y, int w, int h, Action<byte[]> take)
        {
            if (printing || (take == null && patch.Background != null && (DateTime.UtcNow - printed).TotalSeconds < 3)) { sampled = DateTime.UtcNow.AddMilliseconds(-700); return; }
            printing = true;
            var t = target;
            System.Threading.Tasks.Task.Run(() =>
            {
                byte[] px = null;
                try { px = Print(t, x, y, w, h); } catch { }
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    printing = false; printed = DateTime.UtcNow;
                    if (!Gone && take != null) { lastSource = "print"; take(px); Follow(); return; }
                    if (!Gone && px != null) { lastSource = "print"; Process(px, w, h, false); Follow(); }
                }));
            });
        }

        [DllImport("user32.dll")] static extern bool PrintWindow(IntPtr h, IntPtr dc, uint flags);

        // The part (x, y, w, h) of the screen that window covers, as the window draws it; null if it couldn't.
        static byte[] Print(IntPtr t, int x, int y, int w, int h)
        {
            Native.RECT wr;
            if (!Native.GetWindowRect(t, out wr)) return null;
            int fw = wr.Right - wr.Left, fh = wr.Bottom - wr.Top, cx = x - wr.Left, cy = y - wr.Top;
            if (fw < 2 || fh < 2 || cx < 0 || cy < 0 || cx + w > fw || cy + h > fh) return null;
            IntPtr screen = Native.GetDC(IntPtr.Zero), dc = Native.CreateCompatibleDC(screen), bmp = Native.CreateCompatibleBitmap(screen, fw, fh);
            var old = Native.SelectObject(dc, bmp);
            try
            {
                if (!PrintWindow(t, dc, 2 /* PW_RENDERFULLCONTENT */)) return null;
                Native.SelectObject(dc, old); old = IntPtr.Zero;
                var src = Imaging.CreateBitmapSourceFromHBitmap(bmp, IntPtr.Zero, new Int32Rect(cx, cy, w, h), BitmapSizeOptions.FromEmptyOptions());
                var img = new FormatConvertedBitmap(src, PixelFormats.Bgr32, null, 0);
                var px = new byte[w * 4 * h]; img.CopyPixels(px, w * 4, 0);
                // some apps draw nothing into the picture (all black): no use
                for (int i = 0; i < px.Length; i += 4) if (px[i] > 2 || px[i + 1] > 2 || px[i + 2] > 2) return px;
                return null;
            }
            finally { if (old != IntPtr.Zero) Native.SelectObject(dc, old); Native.DeleteObject(bmp); Native.DeleteDC(dc); Native.ReleaseDC(IntPtr.Zero, screen); }
        }

        // From a picture of the spot under the buttons: the title bar without them (see Sample), if it's one to believe.
        bool edgeTop, edgeRight;   // the patch meets the window's top / right edge (its outline is in the picture)
        readonly PictureJudge judge = new PictureJudge(); int looks;
        BitmapSource lastBar, flat; DateTime refreshed = DateTime.UtcNow;
        void Process(byte[] px, int W, int H, bool fromScreen)
        {
            var p = TitleBarPicture.Clean(px, W, H, edgeTop, edgeRight, Glass.BlackShare(px) > 0.5);
            bool take = judge.Accept(p, fromScreen, active);
            if (!judge.Again) looks = 0; else if (++looks <= 6) { resample.Stop(); resample.Start(); }   // not sure of it: another look in a moment
            if (!take) return;
            var bar = BitmapSource.Create(W, H, 96, 96, PixelFormats.Bgra32, null, p.Pixels, W * 4); bar.Freeze();
            // the same title bar without its outline and corner, one pixel wide: for when it's another size next
            flat = BitmapSource.Create(1, H, 96, 96, PixelFormats.Bgra32, null, p.Rows, 4); flat.Freeze();
            patch.Background = Fill(bar); lastBar = bar;
            grayOff = p.Light ? Color.FromRgb(0xDD, 0xDD, 0xDF) : Color.FromRgb(0x5A, 0x5A, 0x5E);
        }
        static ImageBrush Fill(BitmapSource picture) { var b = new ImageBrush(picture) { Stretch = Stretch.Fill }; b.Freeze(); return b; }

        int lastX, lastY, lastW, lastH; string lastSource = "";

        public string Describe(IntPtr t, string png)
        {
            try
            {
                if (lastBar != null) using (var f = System.IO.File.Create(png)) { var e = new PngBitmapEncoder(); e.Frames.Add(BitmapFrame.Create(lastBar)); e.Save(f); }
            }
            catch { }
            return string.Format("{0} patch={1},{2} {3}x{4} left={14} bar={15} concealed={5} suspended={6} unplaced={7} misses={8} active={9} black={10} hasPicture={11} sampledAgo={12:N1}s source={13} dragged={16}",
                t.ToInt64(), lastX, lastY, lastW, lastH, concealed, suspended, unplaced, Misses, active, judge.WasBlack, lastBar != null, (DateTime.UtcNow - sampled).TotalSeconds, lastSource, head.Left, head.Bar, lastDrag);
        }
        DateTime moved = DateTime.MinValue;

        // Is any other window (or menu, or tooltip) over this part of the screen, above the target in the stack?
        bool Covered(int x, int y, int w, int h)
        {
            int n = 0;
            for (var o = Native.GetWindow(target, 3 /* GW_HWNDPREV */); o != IntPtr.Zero && n < 400; o = Native.GetWindow(o, 3), n++)
            {
                if (o == hwnd || !Native.IsWindowVisible(o) || Native.IsCloaked(o)) continue;
                if (IsIsland(o)) continue;   // the Island's window is a big, almost entirely clear frame: it isn't over the title bar
                Native.RECT r;
                if (!Native.GetWindowRect(o, out r) || r.Right <= x || r.Left >= x + w || r.Bottom <= y || r.Top >= y + h) continue;
                // click-through overlays and windows kept out of screen pictures (GlassDock's own) don't get in the picture's way
                uint aff; if ((Native.GetWindowLong(o, Native.GWL_EXSTYLE) & 0x20 /* WS_EX_TRANSPARENT */) != 0 || (GetWindowDisplayAffinity(o, out aff) && aff != 0)) continue;
                return true;
            }
            return false;
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr h, System.Text.StringBuilder s, int n);
        static readonly uint self = (uint)System.Diagnostics.Process.GetCurrentProcess().Id;
        static bool IsIsland(IntPtr o)
        {
            uint pid; Native.GetWindowThreadProcessId(o, out pid);
            if (pid != self) return false;
            var t = new System.Text.StringBuilder(32); GetWindowText(o, t, 32);
            return t.ToString() == "GlassDock Island";
        }

        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool GetWindowDisplayAffinity(IntPtr h, out uint affinity);

        static bool OnScreen(int x, int y, int w, int h)
        {
            return Sys.Screens().Any(s => x >= s.Bounds.Left && y >= s.Bounds.Top && x + w <= s.Bounds.Right && y + h <= s.Bounds.Bottom);
        }

        // the screen's scale for this window, before the patch has a handle of its own
        double k0() { double k = hwnd != IntPtr.Zero ? VisualTreeHelper.GetDpi(this).DpiScaleX : App.Dpi; return k > 0 ? k : 1; }
        Color grayOff = Color.FromRgb(0xDD, 0xDD, 0xDF);

        static Color Mix(Color a, Color b, double t)
        {
            return Color.FromRgb((byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));
        }

        static readonly string[] Rim = { "#E2463F", "#E1A116", "#14AE2C" };
        static Color WithA(Color c, byte a) { return Color.FromArgb(a, c.R, c.G, c.B); }
        static Color Hex2(string h) { return (Color)ColorConverter.ConvertFromString(h); }

        // (Follow asks for this on every frame of a drag: the colours are only touched when something about them changed, or
        // every frame would start their fade over)
        string painted = "";
        void Paint()
        {
            string look = active + "/" + hover + "/" + lit + "/" + grown + "/" + zoomed + "/" + grayOff + "/" + head.Left;
            if (look == painted) return;
            painted = look;
            if (own != null) { own.Show(active, grayOff.R < 128 /* a dark title bar */, grown, zoomed, lit); return; }
            for (int i = 0; i < 3; i++)
            {
                Color c = active || hover || Rank(i) < lit ? On[i] : grayOff;   // a bead: lighter at the top, a touch deeper at the bottom
                Color top = Mix(c, Colors.White, 0.2), bottom = Mix(c, Colors.Black, 0.1);
                dots[i].Stroke = new SolidColorBrush(WithA(active || hover || Rank(i) < lit ? Hex2(Rim[i]) : Mix(grayOff, Colors.Black, 0.12), 0xB0));   // the thin darker rim
                var fill = dots[i].Fill as LinearGradientBrush;
                if (fill == null || fill.GradientStops.Count != 3 || shownOnce == false)
                    dots[i].Fill = new LinearGradientBrush(new GradientStopCollection { new GradientStop(top, 0), new GradientStop(c, 0.5), new GradientStop(bottom, 1) }, 90);
                else
                {   // the colour fades in (and back to grey) instead of switching
                    FinderWindow.FadeTo(fill.GradientStops[0], top, true); FinderWindow.FadeTo(fill.GradientStops[1], c, true); FinderWindow.FadeTo(fill.GradientStops[2], bottom, true);
                }
                marks[i].Opacity = hover || grown ? 1 : 0;
            }
            marks[2].Text = zoomed ? "–" : "+";
        }

        // The same commands the window's own buttons send.
        void Press(int which)
        {
            const uint WM_SYSCOMMAND = 0x0112;
            uint cmd = which == 0 ? 0xF060u /* SC_CLOSE */ : which == 1 ? 0xF020u /* SC_MINIMIZE */ : Native.IsZoomed(target) ? 0xF120u /* SC_RESTORE */ : 0xF030u /* SC_MAXIMIZE */;
            Native.PostMessage(target, WM_SYSCOMMAND, (IntPtr)cmd, IntPtr.Zero);
            if (which != 0) Native.SetForegroundWindow(target);
        }
    }
}
