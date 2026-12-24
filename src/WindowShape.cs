using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace OpenDock
{
    // The rounded corner as arithmetic: one circle, the same in all four corners. The cut-out Windows clips a window to,
    // the smooth edge drawn behind it and the traffic lights' patch all come from this, so they always meet.
    static class CornerShape
    {
        // How much of a pixel is inside the curve (0..1). x and y count from the window's edges into the corner.
        public static double Cover(int x, int y, double radius)
        {
            double dx = radius - (x + 0.5), dy = radius - (y + 0.5);
            if (dx <= 0 || dy <= 0) return 1;
            return Math.Max(0, Math.Min(1, radius - Math.Sqrt(dx * dx + dy * dy) + 0.5));
        }

        // How many pixels the curve takes off a row (row 0 is the window's edge). `least` is how much of a pixel has to be
        // inside for it to stay: half of it for a plain cut-out, all of it when the smooth edge draws the rest.
        public static int Inset(int row, double radius, double least)
        {
            int n = 0, most = (int)Math.Ceiling(radius);
            while (n < most && Cover(n, row, radius) < least) n++;
            return n;
        }

        // The rounded window as rectangles, top to bottom (rows that are alike share one). Right and bottom are exclusive.
        public static List<Native.RECT> Rects(int left, int top, int right, int bottom, double radius, double least)
        {
            var list = new List<Native.RECT>();
            int w = right - left, h = bottom - top;
            if (w <= 0 || h <= 0) return list;
            radius = Math.Max(0, Math.Min(radius, Math.Min(w, h) / 2));
            int curve = Math.Min((int)Math.Ceiling(radius), h / 2);
            for (int y = 0; y < h; y++)
            {
                int row = Math.Min(y, h - 1 - y);
                if (row >= curve && curve < h - curve) { y = h - curve - 1; Add(list, left, top + curve, right, top + h - curve); continue; }
                int n = Inset(row, radius, least);
                Add(list, left + n, top + y, right - n, top + y + 1);
            }
            return list;
        }

        static void Add(List<Native.RECT> list, int l, int t, int r, int b)
        {
            if (r <= l || b <= t) return;
            if (list.Count > 0)
            {
                var last = list[list.Count - 1];
                if (last.Left == l && last.Right == r && last.Bottom == t) { last.Bottom = b; list[list.Count - 1] = last; return; }
            }
            list.Add(new Native.RECT { Left = l, Top = t, Right = r, Bottom = b });
        }

        // The same as Windows' RGNDATA: a 32-byte header, then the rectangles.
        public static byte[] RegionData(List<Native.RECT> rects)
        {
            var box = new Native.RECT { Left = int.MaxValue, Top = int.MaxValue, Right = int.MinValue, Bottom = int.MinValue };
            foreach (var r in rects)
            {
                box.Left = Math.Min(box.Left, r.Left); box.Top = Math.Min(box.Top, r.Top);
                box.Right = Math.Max(box.Right, r.Right); box.Bottom = Math.Max(box.Bottom, r.Bottom);
            }
            var data = new List<byte>(32 + rects.Count * 16);
            foreach (int v in new[] { 32, 1 /* RDH_RECTANGLES */, rects.Count, rects.Count * 16 }) data.AddRange(BitConverter.GetBytes(v));
            Put(data, box);
            foreach (var r in rects) Put(data, r);
            return data.ToArray();
        }

        static void Put(List<byte> data, Native.RECT r) { foreach (int v in new[] { r.Left, r.Top, r.Right, r.Bottom }) data.AddRange(BitConverter.GetBytes(v)); }

        [DllImport("gdi32.dll")] static extern IntPtr ExtCreateRegion(IntPtr xform, int bytes, byte[] data);
        public static IntPtr Region(int left, int top, int right, int bottom, double radius, double least)
        {
            var data = RegionData(Rects(left, top, right, bottom, radius, least));
            return ExtCreateRegion(IntPtr.Zero, data.Length, data);
        }
    }

    // What to do with a window's corners, from what it looks like right now.
    static class CornerRules
    {
        public enum Act
        {
            Ignore,   // never GlassDock's to shape
            Keep,     // leave it exactly as it is for now
            Plain,    // Windows' own corners
            Round
        }

        public struct Look
        {
            public bool Child;         // a control inside a window
            public bool Ordinary;      // an app window GlassDock may restyle
            public bool Resting;       // minimized, hidden, on another desktop, or not answering
            public bool Filled;        // maximized or full screen
            public bool Unclippable;   // draws straight to the screen (Chromium, Electron): Windows can't clip it
            public bool Docked;        // snapped to the screen's edges
            public bool Dragged;       // being moved or resized by hand right now...
            public bool Resized;       // ...and no longer the size it was when that began
        }

        public static Act Decide(Look w)
        {
            if (w.Child) return Act.Ignore;
            // out of sight or busy: nothing would be seen of a change now, except its corners flashing as it comes back
            // (and an app that isn't answering would hold up whoever asks it to change its shape)
            if (w.Resting) return Act.Keep;
            if (!w.Ordinary || w.Filled || w.Unclippable) return Act.Plain;
            // A cut-out is always a frame behind a window that's growing, which shaves its edge. So a window being
            // resized has Windows' own corners until it's let go.
            if (w.Dragged) return w.Resized ? Act.Plain : Act.Keep;
            return w.Docked ? Act.Plain : Act.Round;
        }

        // Snapped rather than floating: as tall or as wide as the screen, or filling a quarter of it. (A window that only
        // happens to sit in a corner of the screen is still floating.)
        public static bool Docked(Native.RECT f, Native.RECT bounds, Native.RECT work)
        {
            return Fills(f.Top, f.Bottom, bounds.Top, bounds.Bottom, work.Top, work.Bottom) || Fills(f.Left, f.Right, bounds.Left, bounds.Right, work.Left, work.Right)
                || ((Near(f.Left, bounds.Left, work.Left) || Near(f.Right, bounds.Right, work.Right)) && (Near(f.Top, bounds.Top, work.Top) || Near(f.Bottom, bounds.Bottom, work.Bottom))
                    && Share(f.Bottom - f.Top, work.Bottom - work.Top, bounds.Bottom - bounds.Top) && Share(f.Right - f.Left, work.Right - work.Left, bounds.Right - bounds.Left));
        }
        static bool Near(int v, int a, int b) { return Math.Abs(v - a) <= 3 || Math.Abs(v - b) <= 3; }
        static bool Fills(int a, int b, int b0, int b1, int w0, int w1) { return Near(a, b0, w0) && Near(b, b1, w1); }
        // the parts Windows' Snap Layouts are made of
        static bool Share(int size, int work, int bounds)
        {
            foreach (int whole in new[] { work, bounds })
                foreach (double part in new[] { 1 / 4.0, 1 / 3.0, 1 / 2.0, 2 / 3.0 })
                    if (Math.Abs(size - whole * part) <= 4) return true;
            return false;
        }
    }

    // An app that keeps taking its own shape back is left in peace: for a while, then longer, then for good. (Trying again
    // every few seconds made its corners blink for as long as it was open.)
    class Truce
    {
        readonly List<DateTime> lost = new List<DateTime>();
        int times; DateTime until = DateTime.MinValue;

        public bool On(DateTime now) { return now < until; }

        // The app took its shape back. True: that's enough, let it be.
        public bool Lost(DateTime now)
        {
            lost.RemoveAll(t => (now - t).TotalSeconds > 5);
            lost.Add(now);
            if (lost.Count < 4) return false;
            lost.Clear(); times++;
            until = times == 1 ? now.AddSeconds(15) : times == 2 ? now.AddMinutes(2) : DateTime.MaxValue;
            return true;
        }
    }

    // Windows whose frame Windows has stopped drawing (see WindowCorners: only then does a cut-out round the title bar's corners
    // too). It then counts the invisible border you resize a window by as part of what you see; here it's taken off again.
    static class BareFrames
    {
        struct Border { public int Left, Right, Bottom; public uint Dpi; }
        static readonly Dictionary<IntPtr, Border> known = new Dictionary<IntPtr, Border>();

        // Before the frame goes: how wide that border is.
        public static void Measure(IntPtr h)
        {
            Native.RECT w, f; if (Off(h) || !ScreenMap.Frame(h, out w, out f)) return;
            var b = new Border { Left = Edge(f.Left - w.Left), Right = Edge(w.Right - f.Right), Bottom = Edge(w.Bottom - f.Bottom), Dpi = TrafficLights.DpiOf(h) };
            lock (known) { known[h] = b; if (known.Count > 200) foreach (var gone in new List<IntPtr>(known.Keys)) if (!Native.IsWindow(gone)) known.Remove(gone); }
        }
        static int Edge(int v) { return Math.Max(0, Math.Min(40, v)); }

        static bool Off(IntPtr h) { int on; return Native.DwmGetWindowAttribute(h, 1 /* DWMWA_NCRENDERING_ENABLED */, out on, 4) == 0 && on == 0; }

        public static void Trim(IntPtr h, ref Native.RECT r)
        {
            Border b; lock (known) if (!known.TryGetValue(h, out b)) return;
            if (!Off(h)) return;
            uint dpi = TrafficLights.DpiOf(h); double k = b.Dpi == 0 || dpi == 0 ? 1 : dpi / (double)b.Dpi;
            r.Left += (int)Math.Round(b.Left * k); r.Right -= (int)Math.Round(b.Right * k); r.Bottom -= (int)Math.Round(b.Bottom * k);
        }
    }

    // Where windows are, in one kind of pixel. On a second display with another scale, Windows answers some questions in that
    // display's real pixels and others in GlassDock's own; mixing the two puts things in the wrong place.
    static class ScreenMap
    {
        [DllImport("user32.dll")] static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);
        [StructLayout(LayoutKind.Sequential)] struct MONITORINFO { public int cbSize; public Native.RECT Bounds, Work; public uint Flags; }
        [DllImport("user32.dll")] static extern bool GetMonitorInfo(IntPtr m, ref MONITORINFO info);

        [DllImport("user32.dll")] static extern IntPtr GetWindowDpiAwarenessContext(IntPtr h);

        // Runs with every coordinate in the displays' real pixels.
        public static T Real<T>(Func<T> f) { return With((IntPtr)(-4) /* per monitor, v2 */, f); }

        // Runs with every coordinate in that window's own pixels (an old app that Windows enlarges counts in smaller ones).
        public static T As<T>(IntPtr h, Func<T> f)
        {
            IntPtr c = IntPtr.Zero;
            try { c = GetWindowDpiAwarenessContext(h); } catch (EntryPointNotFoundException) { }
            return With(c, f);
        }

        static T With<T>(IntPtr context, Func<T> f)
        {
            IntPtr before = IntPtr.Zero;
            try { if (context != IntPtr.Zero) before = SetThreadDpiAwarenessContext(context); } catch (EntryPointNotFoundException) { }
            try { return f(); }
            finally { if (before != IntPtr.Zero) SetThreadDpiAwarenessContext(before); }
        }

        public static bool Bounds(IntPtr monitor, out Native.RECT bounds, out Native.RECT work)
        {
            var info = new MONITORINFO { cbSize = Marshal.SizeOf(typeof(MONITORINFO)) };
            bool ok = GetMonitorInfo(monitor, ref info);
            bounds = info.Bounds; work = info.Work; return ok;
        }

        // The window as you see it (without its invisible resize border), in real pixels.
        public static bool Frame(IntPtr h, out Native.RECT window, out Native.RECT frame)
        {
            Native.RECT wr = new Native.RECT(), fr = new Native.RECT();
            bool ok = Real(() => { if (!Native.GetWindowRect(h, out wr)) return false; if (Native.DwmGetWindowAttribute(h, 9, out fr, 16) != 0) fr = wr; return true; });
            window = wr; frame = fr; return ok;
        }

        // A place in real pixels, in GlassDock's own (the same thing unless the display's scale differs from the main one's).
        public static Native.RECT ToOwn(Native.RECT r, IntPtr monitor, out double scale)
        {
            scale = 1;
            Native.RECT own, real = new Native.RECT(), work;
            if (!Bounds(monitor, out own, out work) || !Real(() => { Native.RECT ignored; return Bounds(monitor, out real, out ignored); })) return r;
            return Map(r, real, own, out scale);
        }

        public static Native.RECT Map(Native.RECT r, Native.RECT from, Native.RECT to, out double scale)
        {
            scale = 1;
            int a = from.Right - from.Left, b = to.Right - to.Left;
            if (a <= 0 || b <= 0 || (a == b && from.Left == to.Left && from.Top == to.Top)) return r;
            double k = scale = b / (double)a;
            return new Native.RECT { Left = to.Left + (int)Math.Round((r.Left - from.Left) * k), Top = to.Top + (int)Math.Round((r.Top - from.Top) * k),
                Right = to.Left + (int)Math.Round((r.Right - from.Left) * k), Bottom = to.Top + (int)Math.Round((r.Bottom - from.Top) * k) };
        }

        // Is the user moving or resizing this window right now? (Windows' own answer: the "finished" event can be missed.)
        [StructLayout(LayoutKind.Sequential)] struct GUITHREADINFO { public int cbSize; public uint flags; public IntPtr a, b, c, d, move, f; public Native.RECT caret; }
        [DllImport("user32.dll")] static extern bool GetGUIThreadInfo(uint thread, ref GUITHREADINFO info);
        public static bool InMoveSize(IntPtr h)
        {
            uint pid; var info = new GUITHREADINFO { cbSize = Marshal.SizeOf(typeof(GUITHREADINFO)) };
            return GetGUIThreadInfo(Native.GetWindowThreadProcessId(h, out pid), ref info) && (info.flags & 0x2 /* GUI_INMOVESIZE */) != 0;
        }
    }
}
