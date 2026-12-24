using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;

namespace OpenDock
{
    // The top of a window, the Mac way: the lights on the left, right on the window, and no separate bar.
    //
    // A Mac window has a strip above its content too; you don't see it because it has the colour of what's under it. So
    // that's what a Windows title bar gets here: a picture in the colours right below it is laid over the bar, with the
    // window's name in the middle. The picture lets every click through, so the real title bar under it still drags,
    // maximizes, snaps and opens its menu, and nothing about the app itself is changed: when GlassDock goes, however it
    // goes, the window is as it was.
    //
    // Apps that draw their own top (Chrome, Explorer, Office...) already have no bar to hide, but they have tabs and
    // buttons there. Their lights go to the left only if that corner is empty; otherwise they stay on the right.
    static class TopRules
    {
        public const double Room = 84;   // the lights on the left with their margins (DIP)

        public struct Look
        {
            public bool Left;     // the lights fit on the left
            public int Bar;       // the height of Windows' own title bar, or 0 when the app draws its own (px)
            public int Free;      // how far from the left edge the app's own top is empty title bar (px)
        }

        // A stretch of a window's width with one colour (0xRRGGBB) under the title bar: a sidebar, the page beside it.
        public struct Span { public int Left, Right, Color; }

        // Windows draws this title bar if the app's own part starts below it. `content` is the top of the app's part (or of
        // its menu, which belongs to Windows too).
        public static int BarHeight(int style, int frameTop, int content, double k)
        {
            if ((style & 0x00C00000) != 0x00C00000 /* WS_CAPTION */) return 0;
            int bar = content - frameTop;
            return bar >= 20 * k && bar <= 60 * k ? bar : 0;
        }

        // How much of the top from the left edge is empty title bar, by what the window says it is there (0 if it's less
        // than the lights need; -1 when it isn't answering). Tabs, menus and buttons answer something else.
        public static int FreeLeft(Func<int, int, int> at, int left, int top, int height, int most, double k)
        {
            int mid = top + height / 2, room = (int)Math.Ceiling(Room * k), free = 0;
            int[] rows = { mid - (int)Math.Round(6 * k), mid + (int)Math.Round(6 * k) };
            for (int x = (int)Math.Round(9 * k); x <= most; x += Math.Max(1, (int)Math.Round(10 * k)))
            {
                foreach (int y in rows)
                {
                    int r = at(left + x, y);
                    if (r == -1) return -1;
                    if (r != 2 /* HTCAPTION */ && r != 3 /* HTSYSMENU: the app's icon */) return free >= room ? free : 0;
                }
                free = x;
            }
            return free >= room ? free : 0;
        }

        // Is Windows' title bar only that, with nothing of the app's own drawn in it (an old ribbon puts buttons there)?
        public static bool JustATitle(Func<int, int, int> at, int left, int right, int y, double k)
        {
            for (int i = 1; i <= 12; i++)
            {
                int r = at(left + (int)((right - left) * (i / 13.0)), y);
                if (r != 2 /* HTCAPTION */ && r != 3 /* HTSYSMENU */) return false;
            }
            return true;
        }

        // Where the lights' spot can end without cutting through the app's icon or name there: at least `need`, at most
        // `free` pixels from the left; 0 when there is no clean gap. named: something is written there (past where
        // an icon would be).
        public static int CleanEnd(byte[] px, int W, int H, byte[] rows, int need, int free, int gap, out bool named)
        {
            named = false;
            int clean = 0; free = Math.Min(free, W);
            for (int x = 0; x < free; x++)
            {
                bool ink = false;
                for (int y = 3; y < H - 3 && !ink; y++)
                {
                    int i = (y * W + x) * 4, r = y * 4;
                    ink = Math.Abs(px[i] - rows[r]) + Math.Abs(px[i + 1] - rows[r + 1]) + Math.Abs(px[i + 2] - rows[r + 2]) > 60;
                }
                clean = ink ? 0 : clean + 1;
                if (ink && x > need * 2 / 5) named = true;
                if (x + 1 >= need && clean >= gap) return x + 1;
            }
            return 0;
        }

        // The colours right under the title bar, from a picture of a few rows there: up to three stretches, or null when
        // there's nothing plain about it (a photo, a video).
        public static List<Span> Spans(byte[] px, int W, int H, double k)
        {
            int cell = Math.Max(4, (int)Math.Round(8 * k)), n = W / cell;
            if (n < 4 || H < 1) return null;
            var runs = new List<Span>(); int busy = 0;
            for (int c = 0; c < n; c++)
            {
                int color, x0 = c * cell, x1 = c == n - 1 ? W : x0 + cell;
                bool plain = MainColour(px, W, H, x0, x1, out color);
                if (!plain) busy++;
                var last = runs.Count > 0 ? runs[runs.Count - 1] : new Span();
                if (runs.Count > 0 && (!plain || Apart(last.Color, color) <= 9)) { last.Right = x1; runs[runs.Count - 1] = last; }
                else if (plain) runs.Add(new Span { Left = runs.Count == 0 ? 0 : x0, Right = x1, Color = color });
            }
            if (runs.Count == 0 || busy * 2 > n) return null;
            // something small (a button, a logo) isn't part of the window's layout: its neighbour runs on over it
            int least = Math.Min(W / 3, (int)Math.Round(72 * k));
            while (runs.Count > 1)
            {
                int s = 0;
                for (int i = 1; i < runs.Count; i++) if (Wide(runs[i]) < Wide(runs[s])) s = i;
                if (Wide(runs[s]) >= least && runs.Count <= 3) break;
                int to = s == 0 ? 1 : s == runs.Count - 1 ? s - 1 : Wide(runs[s - 1]) >= Wide(runs[s + 1]) ? s - 1 : s + 1;
                var grown = runs[to]; grown.Left = Math.Min(grown.Left, runs[s].Left); grown.Right = Math.Max(grown.Right, runs[s].Right);
                runs[to] = grown; runs.RemoveAt(s);
                for (int i = runs.Count - 1; i > 0; i--)
                    if (Apart(runs[i].Color, runs[i - 1].Color) <= 9) { var a = runs[i - 1]; a.Right = runs[i].Right; runs[i - 1] = a; runs.RemoveAt(i); }
            }
            // each border to the pixel
            for (int i = 1; i < runs.Count; i++)
            {
                Span a = runs[i - 1], b = runs[i]; int y = H / 2, edge = b.Left;
                for (int x = Math.Max(a.Left, b.Left - 2 * cell); x < Math.Min(b.Right, b.Left + cell); x++)
                {
                    int p = At(px, W, x, y);
                    if (Apart(p, b.Color) < Apart(p, a.Color)) { edge = x; break; }
                }
                a.Right = edge; b.Left = edge; runs[i - 1] = a; runs[i] = b;
            }
            var end = runs[runs.Count - 1]; end.Right = W; runs[runs.Count - 1] = end;
            return runs;
        }

        // The colour most of a block has; false when no colour has most of it.
        static bool MainColour(byte[] px, int W, int H, int x0, int x1, out int color)
        {
            var count = new Dictionary<int, int>(); int best = 0, most = 0, all = (x1 - x0) * H;
            for (int y = 0; y < H; y++)
                for (int x = x0; x < x1; x++) { int v = At(px, W, x, y), n; count.TryGetValue(v, out n); count[v] = ++n; if (n > most) { most = n; best = v; } }
            color = best;
            if (most * 2 >= all) return true;
            int near = 0;   // (a faint gradient is still plain)
            foreach (var c in count) if (Apart(c.Key, best) <= 9) near += c.Value;
            return near * 10 >= all * 6;
        }

        static int At(byte[] px, int W, int x, int y) { int i = (y * W + x) * 4; return px[i + 2] << 16 | px[i + 1] << 8 | px[i]; }
        static int Wide(Span s) { return s.Right - s.Left; }
        static int Apart(int a, int b) { return Math.Abs((a >> 16) - (b >> 16)) + Math.Abs((a >> 8 & 255) - (b >> 8 & 255)) + Math.Abs((a & 255) - (b & 255)); }
        public static bool IsLight(int c) { return (c >> 16) * 0.299 + (c >> 8 & 255) * 0.587 + (c & 255) * 0.114 > 128; }

        public static bool Same(List<Span> a, List<Span> b)
        {
            if (a == null || b == null || a.Count != b.Count) return a == b;
            for (int i = 0; i < a.Count; i++) if (a[i].Color != b[i].Color || Math.Abs(a[i].Left - b[i].Left) > 1) return false;
            return true;
        }

        // The stretches for another width (while it's being resized): a sidebar keeps its width, the last one gives.
        public static List<Span> Fit(List<Span> spans, int width)
        {
            var list = new List<Span>();
            foreach (var s in spans) if (s.Left < width) list.Add(new Span { Left = s.Left, Right = Math.Min(s.Right, width), Color = s.Color });
            if (list.Count > 0) { var end = list[list.Count - 1]; end.Right = width; list[list.Count - 1] = end; }
            return list;
        }

        [StructLayout(LayoutKind.Sequential)] struct MENUBARINFO { public int cbSize; public Native.RECT Bar; public IntPtr Menu, Wnd; public int Focused; }
        [DllImport("user32.dll")] static extern bool GetMenuBarInfo(IntPtr h, int obj, int item, ref MENUBARINFO info);
        [DllImport("user32.dll")] static extern IntPtr GetMenu(IntPtr h);
        [DllImport("user32.dll")] static extern bool ClientToScreen(IntPtr h, ref Native.POINT p);

        // What the top of this window is like. frame: the window as you see it; buttons: where its buttons were found,
        // from the frame's top-right corner. Asks the app a few questions, so not on the UI thread.
        public static Look LookAt(IntPtr h, Native.RECT frame, double buttonsLeft, double buttonsTop, double buttonsHeight, double k, Func<int, int, int> at)
        {
            var look = new Look();
            int content = ScreenMap.Real(() =>
            {
                var p = new Native.POINT(); if (!ClientToScreen(h, ref p)) return frame.Top;
                var menu = new MENUBARINFO { cbSize = Marshal.SizeOf(typeof(MENUBARINFO)) };
                if (GetMenu(h) != IntPtr.Zero && GetMenuBarInfo(h, -3 /* OBJID_MENU */, 0, ref menu) && menu.Bar.Bottom > menu.Bar.Top && menu.Bar.Top > frame.Top && menu.Bar.Top < p.Y) return menu.Bar.Top;
                return p.Y;
            });
            look.Bar = BarHeight(Native.GetWindowLong(h, Native.GWL_STYLE), frame.Top, content, k);
            int width = frame.Right - frame.Left, most = Math.Min((int)(320 * k), width + (int)buttonsLeft - (int)(6 * k));
            if (look.Bar > 0 && !JustATitle(at, frame.Left, frame.Right + (int)buttonsLeft, frame.Top + look.Bar / 2, k)) look.Bar = 0;
            if (look.Bar > 0) { look.Left = true; look.Free = most; return look; }
            look.Free = Math.Max(0, FreeLeft(at, frame.Left, frame.Top + (int)buttonsTop, (int)buttonsHeight, most, k));
            look.Left = look.Free > 0;
            return look;
        }
    }

    // What's laid over a title bar.
    static class TopArt
    {
        // the first of these that's installed (the system font in Finder and Settings, in its semibold)
        static readonly string[] Faces = { "SF Pro Text Semibold", "Segoe UI Variable Text Semibold", "Segoe UI Semibold", "Segoe UI", "Inter SemiBold", "DejaVu Sans" };
        static string face;
        static string Face
        {
            get
            {
                if (face == null) foreach (var f in Faces) try { using (new FontFamily(f)) { face = f; break; } } catch (ArgumentException) { }
                return face ?? (face = FontFamily.GenericSansSerif.Name);
            }
        }

        // w x h pixels, premultiplied BGRA. radius: the window's top corners; rim: how many pixels of the window's own
        // outline stay showing around it; room: what the lights take on the left.
        public static byte[] Paint(int w, int h, List<TopRules.Span> spans, string title, bool active, double radius, int rim, int room, double k)
        {
            var px = new byte[w * h * 4];
            using (var bmp = new Bitmap(w, h, PixelFormat.Format32bppRgb))
            {
                using (var g = Graphics.FromImage(bmp))
                {
                    foreach (var s in TopRules.Fit(spans, w))
                        using (var b = new SolidBrush(Color.FromArgb(255, s.Color >> 16 & 255, s.Color >> 8 & 255, s.Color & 255))) g.FillRectangle(b, s.Left, 0, s.Right - s.Left, h);
                    int free = w - 2 * room;
                    if (!string.IsNullOrEmpty(title) && free > 40 * k)
                    {
                        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                        int under = spans[0].Color; foreach (var s in spans) if (s.Left <= w / 2) under = s.Color;
                        int ink = TopRules.IsLight(under) ? 0 : 255;
                        using (var font = new Font(Face, (float)(12.5 * k), GraphicsUnit.Pixel))
                        using (var brush = new SolidBrush(Color.FromArgb(active ? 205 : 105, ink, ink, ink)))
                        using (var f = new StringFormat(StringFormatFlags.NoWrap) { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter })
                            g.DrawString(title, font, brush, new RectangleF(room, 0, free, h), f);
                    }
                }
                var data = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppRgb);
                try { for (int y = 0; y < h; y++) Marshal.Copy((IntPtr)(data.Scan0.ToInt64() + (long)y * data.Stride), px, y * w * 4, w * 4); }
                finally { bmp.UnlockBits(data); }
            }
            int curve = (int)Math.Ceiling(radius);
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    int i = (y * w + x) * 4, side = Math.Min(x, w - 1 - x);
                    double a = side < rim || y < rim ? 0 : side < curve && y < curve ? CornerShape.Cover(side - rim, y - rim, Math.Max(0, radius - rim)) : 1;
                    px[i + 3] = (byte)Math.Round(255 * a);
                    if (a < 1) { px[i] = (byte)Math.Round(px[i] * a); px[i + 1] = (byte)Math.Round(px[i + 1] * a); px[i + 2] = (byte)Math.Round(px[i + 2] * a); }
                }
            return px;
        }
    }

    // One window's cover for its title bar: right above it in the stack, under its lights.
    class TopBar
    {
        IntPtr hwnd, over; string painted; bool shown; int X, Y;
        public byte[] Picture; public int Width, Height;   // what it shows (premultiplied BGRA)
        static readonly HashSet<IntPtr> covered = new HashSet<IntPtr>();
        // Is there a cover over this window's title bar right now?
        public static bool Over(IntPtr window) { return covered.Contains(window); }
        void Mark(bool on)
        {
            if (on ? !covered.Add(over) : !covered.Remove(over)) return;
            WindowCorners.CoverChanged(over);
        }

        public void Show(IntPtr target, IntPtr lights, Native.RECT frame, int height, List<TopRules.Span> spans, string title, bool active, double radius, int rim, int room, double k)
        {
            int w = frame.Right - frame.Left; if (w < 8 || height < 8) { Hide(); return; }
            if (hwnd == IntPtr.Zero) { hwnd = Layered.Create("GlassDock Window Top"); Glass.Exclude(hwnd); }
            var look = new System.Text.StringBuilder();
            look.Append(w).Append('x').Append(height).Append(active).Append(radius).Append('/').Append(rim).Append('/').Append(room).Append(title);
            foreach (var s in spans) look.Append('|').Append(s.Left).Append(',').Append(s.Color);
            string now = look.ToString();
            if (now != painted) { painted = now; Picture = TopArt.Paint(w, height, spans, title, active, radius, rim, room, k); Width = w; Height = height; Layered.Put(hwnd, frame.Left, frame.Top, w, height, Picture); X = frame.Left; Y = frame.Top; }
            if (shown && X == frame.Left && Y == frame.Top && Native.GetWindow(hwnd, 2 /* GW_HWNDNEXT */) == target && Native.GetWindow(lights, 2) == hwnd) return;
            shown = true; X = frame.Left; Y = frame.Top;
            ScreenMap.Real(() => Native.SetWindowPos(hwnd, lights, X, Y, 0, 0, Native.SWP_NOSIZE | Native.SWP_NOACTIVATE | 0x40 /* SHOWWINDOW */));
            over = target; Mark(true);
        }

        public bool Is(IntPtr h) { return hwnd != IntPtr.Zero && h == hwnd; }

        public void Hide()
        {
            if (!shown) return;
            shown = false; Mark(false);
            Native.SetWindowPos(hwnd, IntPtr.Zero, 0, 0, 0, 0, 0x80 /* HIDEWINDOW */ | Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE | 0x4 /* NOZORDER */);
        }

        public void Close() { if (shown) { shown = false; Mark(false); } if (hwnd != IntPtr.Zero) Layered.DestroyWindow(hwnd); hwnd = IntPtr.Zero; painted = null; }
    }
}
