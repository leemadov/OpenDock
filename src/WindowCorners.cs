using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Threading;

namespace OpenDock
{
    // Macs round every window the same, bigger than Windows 11's 8 px. This clips other apps' ordinary windows to a
    // rounded shape of the chosen radius (Settings > Appearance > Windows) -- the same cut-out GlassDock's own windows use.
    //
    // A window keeps its cut-out after the program that made it has gone, and a cut-out made for one size would clip the
    // window if it were enlarged. So every window this touches is written down (rounded.txt), put back the moment
    // the setting is turned off or GlassDock quits, and any a crashed GlassDock left behind are put back at the next start.
    // Windows that are maximized, full screen, run as administrator, or aren't ordinary app windows are left alone,
    // and so are Chromium / Electron apps, whose windows Windows can't clip to a shape (they keep Windows' own 8 px corners).
    // Rounding takes a window's drop shadow with it and a cut-out's edge is never smooth: WindowEdge can draw both back in
    // behind the window. The radius slider at 8 turns all of it off.
    //
    // Windows draws a title bar on its own, outside the cut-out, so the two top corners would stay square. While GlassDock's
    // cover is over that title bar (WindowTop.cs) Windows is told not to draw it: then the cut-out rounds all four. As soon as
    // the cover is out of sight, and with everything else here when GlassDock goes, Windows draws it again.
    static class WindowCorners
    {
        static readonly Dictionary<IntPtr, string> done = new Dictionary<IntPtr, string>();   // window -> what its cut-out was made for
        static readonly Dictionary<IntPtr, double> radii = new Dictionary<IntPtr, double>();   // the radius it was given, in the display's pixels
        static readonly HashSet<IntPtr> dirty = new HashSet<IntPtr>();
        static Native.WinEventProc onChange, onDrag;
        static DispatcherTimer settle, sweep;
        [DllImport("user32.dll")] static extern int GetWindowRgn(IntPtr h, IntPtr rgn);
        [DllImport("gdi32.dll")] static extern int GetRgnBox(IntPtr rgn, out Native.RECT box);
        static readonly Dictionary<IntPtr, DateTime> last = new Dictionary<IntPtr, DateTime>();   // when each window was last looked at
        static readonly Dictionary<IntPtr, Truce> truces = new Dictionary<IntPtr, Truce>();       // apps that took their shape back
        static readonly HashSet<IntPtr> touched = new HashSet<IntPtr>();     // windows GlassDock has shaped at some point (a shape on them is its own)
        static readonly HashSet<IntPtr> ownShape = new HashSet<IntPtr>();    // windows that came with a shape the app gave them: not GlassDock's to replace
        static IntPtr dragged; static string draggedSize;                    // the window being moved or resized by hand, and its size when that began

        static string Record { get { return Path.Combine(Settings.DataDir, "rounded.txt"); } }

        public static void Start()
        {
            Recover();
            onChange = App.Guard((hk, ev, h, obj, child, t, time) =>
            {
                if (obj != 0 || child != 0 || h == IntPtr.Zero || !Active || IsChild(h)) return;   // (these events come for every control inside a window too)
                DateTime when;
                if (!last.TryGetValue(h, out when) || (DateTime.UtcNow - when).TotalMilliseconds > 8) One(h);
                else { dirty.Add(h); if (!settle.IsEnabled) settle.Start(); }
            });
            Native.SetWinEventHook(0x800B, 0x800B, IntPtr.Zero, onChange, 0, 0, 2);   // moved or resized
            Native.SetWinEventHook(0x8002, 0x8002, IntPtr.Zero, onChange, 0, 0, 2);   // shown
            Native.SetWinEventHook(0x8018, 0x8018, IntPtr.Zero, onChange, 0, 0, 2);   // back from another desktop
            Native.SetWinEventHook(0x0016, 0x0017, IntPtr.Zero, onChange, 0, 0, 2);   // minimized / restored
            onDrag = App.Guard((hk, ev, h, obj, child, t, time) =>
            {
                if (obj != 0 || child != 0) return;
                if (ev == 0x000A) { dragged = h; draggedSize = SizeOf(h); } else { dragged = IntPtr.Zero; if (Active) One(h); }
            });
            Native.SetWinEventHook(0x000A, 0x000B, IntPtr.Zero, onDrag, 0, 0, 2);     // a drag of its title bar or edge starts / ends
            settle = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(12) };
            settle.Tick += delegate { settle.Stop(); var now = dirty.ToList(); dirty.Clear(); foreach (var h in now) One(h); };
            sweep = new DispatcherTimer { Interval = TimeSpan.FromSeconds(0.75) };   // windows that never announced themselves
            sweep.Tick += delegate { Sweep(); };
            sweep.Start();
            Settings.Changed += Sweep;
            Sweep();
        }

        // The corner radius (physical px) GlassDock's cut-out gives this window right now, or 0 when it has Windows' own.
        public static double RadiusPx(IntPtr h)
        {
            string key;
            if (!done.TryGetValue(h, out key) || string.IsNullOrEmpty(key)) return 0;
            if (!RegionQueue.Busy(h) && ShapeOf(h) == 0) return 0;   // the app took its shape back
            double r; return radii.TryGetValue(h, out r) ? r : 0;
        }

        static bool Active { get { return Settings.RoundOtherWindows && Settings.WindowCorner > 8; } }

        static int Radius { get { return Math.Max(8, Math.Min(40, Settings.WindowCorner)); } }

        static bool IsChild(IntPtr h) { return (Native.GetWindowLong(h, Native.GWL_STYLE) & 0x40000000 /* WS_CHILD */) != 0; }

        static string SizeOf(IntPtr h) { Native.RECT r; return Native.GetWindowRect(h, out r) ? (r.Right - r.Left) + "x" + (r.Bottom - r.Top) : ""; }

        static void Sweep()
        {
            try
            {
                if (!Active) { PutBack(); return; }
                if (dragged != IntPtr.Zero && !ScreenMap.InMoveSize(dragged)) dragged = IntPtr.Zero;   // (let go without a word)
                foreach (var h in done.Keys.Concat(touched).Concat(ownShape).Concat(truces.Keys).Concat(last.Keys).Distinct().Where(k => !Native.IsWindow(k)).ToList())
                { done.Remove(h); radii.Remove(h); touched.Remove(h); ownShape.Remove(h); truces.Remove(h); last.Remove(h); WindowEdge.Remove(h); }
                foreach (var w in App.Wins) One(w.Hwnd);
                foreach (var h in done.Keys.Where(k => !App.Wins.Any(w => w.Hwnd == k)).ToList()) One(h);   // (dialogs aren't in the Dock's list)
                Save();
            }
            catch (Exception ex) { App.Log(ex); }
        }

        static CornerRules.Look LookAt(IntPtr h, Native.RECT frame)
        {
            var w = new CornerRules.Look { Child = IsChild(h), Resting = TrafficLights.Resting(h) };
            if (w.Child || w.Resting) return w;
            w.Ordinary = TrafficLights.Ordinary(h);
            w.Filled = Native.IsZoomed(h) || TrafficLights.FullScreen(h);
            // Chromium and Electron apps (Chrome, Opera, Claude, ChatGPT...) draw into a DirectComposition surface
            // (WS_EX_NOREDIRECTIONBITMAP) that Windows doesn't clip to a window shape: the cut-out would do nothing
            // there except switch off the rounding Windows itself gives them. They keep Windows' own corners.
            w.Unclippable = (Native.GetWindowLong(h, Native.GWL_EXSTYLE) & 0x00200000) != 0;
            w.Dragged = h == dragged;
            w.Resized = w.Dragged && SizeOf(h) != draggedSize;
            Native.RECT bounds = new Native.RECT(), work = new Native.RECT();
            w.Docked = ScreenMap.Real(() => ScreenMap.Bounds(Native.MonitorFromWindow(h, 2), out bounds, out work)) && CornerRules.Docked(frame, bounds, work);
            return w;
        }

        static void One(IntPtr h)
        {
            try
            {
                if (!Active) return;
                Native.RECT real, frame;
                if (!ScreenMap.Frame(h, out real, out frame)) return;
                last[h] = DateTime.UtcNow;
                var act = CornerRules.Decide(LookAt(h, frame));
                if (act == CornerRules.Act.Keep && done.ContainsKey(h)) WindowEdge.Follow(h);
                if (act == CornerRules.Act.Ignore || act == CornerRules.Act.Keep || ownShape.Contains(h)) return;
                if (act == CornerRules.Act.Plain) { Clear(h); return; }
                Truce truce; truces.TryGetValue(h, out truce);
                if (truce != null && truce.On(DateTime.UtcNow)) return;

                // The cut-out is made in the window's own pixels; its visible frame inside them:
                Native.RECT wr = ScreenMap.As(h, () => { Native.RECT r; Native.GetWindowRect(h, out r); return r; });
                double own = (wr.Right - wr.Left) / (double)Math.Max(1, real.Right - real.Left);
                int l = (int)Math.Round((frame.Left - real.Left) * own), t = (int)Math.Round((frame.Top - real.Top) * own);
                int w = (int)Math.Round((frame.Right - frame.Left) * own), v = (int)Math.Round((frame.Bottom - frame.Top) * own);
                uint dpi = TrafficLights.DpiOf(h);
                int d = (int)Math.Round(2 * Radius * (dpi == 0 ? 96 : dpi) / 96.0);
                bool smooth = Settings.SmoothCorners && Math.Abs(own - 1) < 0.001;
                string key = w + "x" + v + "/" + l + "," + t + (smooth ? "s" : "") + "/" + d;
                string was; bool bare = TopBar.Over(h), wasBare = false;
                if (done.TryGetValue(h, out was)) wasBare = was.EndsWith(Bare);
                if (bare) { if (!wasBare) BareFrames.Measure(h); key += Bare; }
                if (done.TryGetValue(h, out was) && was == key)
                {
                    // still cut the way it was made? Some apps put their own shape back whenever they like
                    if (RegionQueue.Busy(h) || HasOurShape(h, w, v)) { WindowEdge.Follow(h); return; }
                    if (truce == null) truces[h] = truce = new Truce();
                    if (truce.Lost(DateTime.UtcNow)) { Forget(h); return; }   // its own shape stays; only Windows' rounding and outline come back
                }
                bool first = was == null;
                if (first && touched.Add(h) && ShapeOf(h) == 3 /* COMPLEXREGION */) { touched.Remove(h); ownShape.Add(h); return; }   // a window with a shape of its own (a media player's skin): replacing it would lose it
                // The part a window grows by was never painted while it was cut off, so then it's painted again. (Not when it
                // only shrank: a second paint flashes.)
                bool paint = first || Grew(was, w, v) || bare != wasBare;
                RegionQueue.Set(h, new RegionQueue.Cut { Left = l, Top = t, Right = l + w, Bottom = t + v, Radius = d / 2.0, Least = smooth ? 0.999 : 0.5, Paint = paint, Outline = first || bare != wasBare, Bare = bare });
                done[h] = key; radii[h] = d / 2.0 / own;
                if (first) Save();
                WindowEdge.Show(h, smooth, frame, d / 2.0);
            }
            catch (Exception ex) { App.Log(ex); }
        }

        const string Bare = "b";   // (at the end of what's noted in `done`: Windows doesn't draw this one's title bar)

        // The cover over a window's title bar came or went.
        public static void CoverChanged(IntPtr h)
        {
            string key;
            if (!done.TryGetValue(h, out key)) return;
            if (TopBar.Over(h)) { One(h); return; }
            if (!key.EndsWith(Bare)) return;
            done[h] = key.Substring(0, key.Length - Bare.Length);
            if (Native.IsWindow(h)) RegionQueue.Set(h, new RegionQueue.Cut { FrameOnly = true, Paint = true, Outline = true });
        }

        internal static bool Grew(string key, int w, int h)
        {
            int x = key.IndexOf('x'), slash = key.IndexOf('/'), a, b;
            if (x < 0 || slash < x || !int.TryParse(key.Substring(0, x), out a) || !int.TryParse(key.Substring(x + 1, slash - x - 1), out b)) return true;
            return w > a || h > b;
        }

        // The kind of shape a window has: 0 none, 2 a rectangle, 3 anything else.
        static int ShapeOf(IntPtr h)
        {
            var probe = Native.CreateRoundRectRgn(0, 0, 1, 1, 0, 0);
            int kind = GetWindowRgn(h, probe); Native.DeleteObject(probe);
            return kind;
        }

        // Does the window have a cut-out of the size it should (its visible frame)?
        internal static bool HasOurShape(IntPtr h, int width, int height)
        {
            var probe = Native.CreateRoundRectRgn(0, 0, 1, 1, 0, 0);
            try
            {
                if (GetWindowRgn(h, probe) <= 2) return false;   // none, or a plain rectangle
                Native.RECT box; GetRgnBox(probe, out box);
                return Math.Abs((box.Right - box.Left) - width) <= 1 && Math.Abs((box.Bottom - box.Top) - height) <= 1;
            }
            finally { Native.DeleteObject(probe); }
        }

        // One window back to exactly as Windows draws it. (Nothing at all for a window that was never rounded: this is asked
        // on every move of every window.)
        static void Clear(IntPtr h)
        {
            WindowEdge.Remove(h);
            if (!done.Remove(h)) return;
            if (Native.IsWindow(h)) RegionQueue.Set(h, new RegionQueue.Cut { None = true, Paint = true, Outline = true });
            Save();
        }

        // The app keeps its own shape: only what GlassDock told Windows about its frame is taken back.
        static void Forget(IntPtr h)
        {
            WindowEdge.Remove(h); done.Remove(h);
            RegionQueue.Outline(h, false, false);
            Save();
        }

        static void PutBack()
        {
            foreach (var h in done.Keys.ToList()) Clear(h);
            truces.Clear(); ownShape.Clear();
            Save();
        }

        // Every window as it was, before GlassDock goes: waits a moment for the apps to take it (one that isn't answering
        // stays written down, for the next start).
        public static void Restore() { PutBack(); RegionQueue.Wait(1500); Save(); }

        // The windows rounded so far, for the next start if this GlassDock never gets to put them back.
        static string saved;
        static void Save()
        {
            string now = string.Join("\r\n", done.Keys.Concat(RegionQueue.Pending()).Distinct().Select(h => h.ToInt64().ToString()).OrderBy(x => x).ToArray());
            if (now == saved) return;   // (written only when it changes)
            try
            {
                if (now == "") { if (File.Exists(Record)) File.Delete(Record); }
                else File.WriteAllText(Record, now);
                saved = now;
            }
            catch { }
        }

        public static void Recover()
        {
            try
            {
                if (!File.Exists(Record)) return;
                foreach (var line in File.ReadAllLines(Record))
                {
                    long v; if (!long.TryParse(line, out v)) continue;
                    var h = new IntPtr(v);
                    if (!Native.IsWindow(h)) continue;
                    touched.Add(h);
                    RegionQueue.Set(h, new RegionQueue.Cut { None = true, Paint = true, Outline = true });
                }
                RegionQueue.Wait(1500);
                Save();
            }
            catch (Exception ex) { App.Log(ex); }
        }
    }

    // Changing another program's window shape waits for that program to take it in, so it's done off the UI thread: an app
    // that's slow (or resizing something heavy) doesn't hold up the Dock and the traffic lights. One change per window at a
    // time, and only the newest of the ones that came in meanwhile.
    static class RegionQueue
    {
        public class Cut
        {
            public bool None;      // no cut-out: the whole window
            public int Left, Top, Right, Bottom; public double Radius, Least;
            public bool Paint;     // have the window painted again
            public bool Outline;   // Windows' own rounding and outline change with it (off with a cut-out, back on without)
            public bool Bare;      // Windows doesn't draw the title bar (there's a cover over it)
            public bool FrameOnly; // the cut-out stays as it is: only the title bar is drawn again
        }

        static readonly Dictionary<IntPtr, Cut> waiting = new Dictionary<IntPtr, Cut>();
        static readonly HashSet<IntPtr> running = new HashSet<IntPtr>();
        internal static Action<IntPtr, Cut> Do = Apply;   // (the checks put their own here)

        public static bool Busy(IntPtr h) { lock (waiting) return running.Contains(h); }
        public static List<IntPtr> Pending() { lock (waiting) return running.ToList(); }

        public static void Set(IntPtr h, Cut cut)
        {
            lock (waiting)
            {
                Cut older;
                if (waiting.TryGetValue(h, out older))
                {
                    if (cut.FrameOnly && !older.FrameOnly) { older.Bare = false; older.Outline = older.Paint = true; cut = older; }
                    cut.Outline |= older.Outline; cut.Paint |= older.Paint;
                }
                waiting[h] = cut;
                if (!running.Add(h)) return;
            }
            ThreadPool.QueueUserWorkItem(delegate { Run(h); });
        }

        static void Run(IntPtr h)
        {
            while (true)
            {
                Cut cut;
                lock (waiting)
                {
                    if (!waiting.TryGetValue(h, out cut)) { running.Remove(h); Monitor.PulseAll(waiting); return; }
                    waiting.Remove(h);
                }
                try { Do(h, cut); } catch (Exception ex) { App.Log(ex); }
            }
        }

        public static bool Wait(int ms)
        {
            var until = DateTime.UtcNow.AddMilliseconds(ms);
            lock (waiting)
                while (running.Count > 0)
                {
                    int left = (int)(until - DateTime.UtcNow).TotalMilliseconds;
                    if (left <= 0 || !Monitor.Wait(waiting, left)) return running.Count == 0;
                }
            return true;
        }

        // Windows' own rounding and outline would show as a fringe outside a cut-out. (Told once per window, not on every
        // step of a resize: each time, Windows draws the frame again, which flickers.)
        public static void Outline(IntPtr h, bool cut, bool bare)
        {
            int policy = bare ? 1 /* DWMNCRP_DISABLED */ : 0 /* DWMNCRP_USEWINDOWSTYLE */; Native.DwmSetWindowAttribute(h, 2 /* DWMWA_NCRENDERING_POLICY */, ref policy, 4);
            int round = cut ? 1 /* DWMWCP_DONOTROUND */ : 2 /* DWMWCP_ROUND */; Native.DwmSetWindowAttribute(h, 33, ref round, 4);
            int border = unchecked((int)(cut ? 0xFFFFFFFE /* DWMWA_COLOR_NONE */ : 0xFFFFFFFF /* DWMWA_COLOR_DEFAULT */)); Native.DwmSetWindowAttribute(h, 34, ref border, 4);
        }

        static void Apply(IntPtr h, Cut c)
        {
            if (!Native.IsWindow(h)) return;
            if (!c.None && c.Outline) Outline(h, true, c.Bare);
            if (c.FrameOnly) return;
            ScreenMap.As(h, () =>
            {
                var rgn = c.None ? IntPtr.Zero : CornerShape.Region(c.Left, c.Top, c.Right, c.Bottom, c.Radius, c.Least);
                if (!c.None && rgn == IntPtr.Zero) return false;
                if (Native.SetWindowRgn(h, rgn, c.Paint) != 0) return true;   // (Windows owns the region now)
                if (rgn != IntPtr.Zero) Native.DeleteObject(rgn);
                return false;
            });
            if (c.None && c.Outline) Outline(h, false, false);
        }
    }
}
