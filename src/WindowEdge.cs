using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace OpenDock
{
    // What a cut-out takes away from a window, drawn back in behind it: its shadow, a hairline around it, and the pixels
    // of the curve that are only partly inside, so the corner looks smooth instead of stepped.
    //
    // It's drawn by GlassDock in four thin strips right behind the window (nothing is put into the app). They let every
    // click through and are only painted again when the window's size changes. They follow a window that's being dragged,
    // a frame behind it at most speeds: that's as close as one program can follow another's window.
    static class EdgeArt
    {
        public const int Side = 26, Up = 18, Down = 36;   // how far the shadow reaches at 100%
        const double Shadow = 0.24, Line = 0.14;

        // One pixel of the ring around a w x h window, as blue, green, red and alpha (colours already multiplied by alpha).
        // x and y count from the window's top-left corner. Pixels wholly inside the window stay empty: the window covers them.
        public static void Pixel(int x, int y, int w, int h, double radius, double k, int body, out byte b, out byte g, out byte r, out byte a)
        {
            b = g = r = a = 0;
            double inside = Inside(x, y, w, h, radius);
            if (inside >= 0.999) return;
            // the shadow: the same shape a little lower, fading out
            double off = Distance(x + 0.5, y + 0.5 - 7 * k, w, h, radius), reach = 27 * k;
            double fade = Math.Max(0, Math.Min(1, 1 - off / reach));
            double shade = Shadow * fade * fade;
            // the hairline: one pixel wide, just outside the edge
            double d = Distance(x + 0.5, y + 0.5, w, h, radius);
            double line = Line * Math.Max(0, 1 - Math.Abs(d - 0.5));
            double under = 1 - (1 - shade) * (1 - line);
            double alpha = inside + (1 - inside) * under;
            a = (byte)Math.Round(alpha * 255);
            b = (byte)Math.Round((body & 255) * inside); g = (byte)Math.Round((body >> 8 & 255) * inside); r = (byte)Math.Round((body >> 16 & 255) * inside);
        }

        // How much of a pixel belongs to the window (exactly what the cut-out is made from).
        static double Inside(int x, int y, int w, int h, double radius)
        {
            if (x < 0 || y < 0 || x >= w || y >= h) return 0;
            return CornerShape.Cover(Math.Min(x, w - 1 - x), Math.Min(y, h - 1 - y), radius);
        }

        // How far a point is outside the rounded window (negative inside).
        static double Distance(double x, double y, int w, int h, double radius)
        {
            double qx = Math.Abs(x - w / 2.0) - w / 2.0 + radius, qy = Math.Abs(y - h / 2.0) - h / 2.0 + radius;
            double ox = Math.Max(qx, 0), oy = Math.Max(qy, 0);
            return Math.Sqrt(ox * ox + oy * oy) + Math.Min(Math.Max(qx, qy), 0) - radius;
        }

        // The four strips around a window, relative to its top-left corner: above and below (corners included), left and right.
        public static Native.RECT[] Strips(int w, int h, double radius, double k)
        {
            int side = (int)Math.Ceiling(Side * k), up = (int)Math.Ceiling(Up * k), down = (int)Math.Ceiling(Down * k), c = Math.Min((int)Math.Ceiling(radius), h / 2);
            return new[]
            {
                new Native.RECT { Left = -side, Top = -up, Right = w + side, Bottom = c },
                new Native.RECT { Left = -side, Top = h - c, Right = w + side, Bottom = h + down },
                new Native.RECT { Left = -side, Top = c, Right = 0, Bottom = h - c },
                new Native.RECT { Left = w, Top = c, Right = w + side, Bottom = h - c }
            };
        }

        // A strip as a picture (premultiplied BGRA). `bodies`: the window's own colour near its four corners, top-left,
        // top-right, bottom-left, bottom-right.
        public static byte[] Paint(Native.RECT s, int w, int h, double radius, double k, int[] bodies)
        {
            int W = s.Right - s.Left, H = s.Bottom - s.Top;
            var px = new byte[Math.Max(0, W * H * 4)];
            int flatL = (int)Math.Ceiling(radius + 60 * k), flatR = w - flatL;   // between the corners every column is alike
            for (int y = 0; y < H; y++)
                for (int x = 0; x < W; x++)
                {
                    int wx = x + s.Left, wy = y + s.Top, i = (y * W + x) * 4;
                    if (wx > flatL && wx < flatR) { px[i] = px[i - 4]; px[i + 1] = px[i - 3]; px[i + 2] = px[i - 2]; px[i + 3] = px[i - 1]; continue; }
                    Pixel(wx, wy, w, h, radius, k, bodies[(wy < h / 2 ? 0 : 2) + (wx < w / 2 ? 0 : 1)], out px[i], out px[i + 1], out px[i + 2], out px[i + 3]);
                }
            return px;
        }
    }

    // A window that's only a picture: it lets every click through, never takes the focus and isn't in the taskbar.
    static class Layered
    {
        [StructLayout(LayoutKind.Sequential)] struct BLEND { public byte Op, Flags, Alpha, Format; }
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr CreateWindowEx(int ex, string cls, string name, uint style, int x, int y, int w, int h, IntPtr parent, IntPtr menu, IntPtr inst, IntPtr p);
        [DllImport("user32.dll")] public static extern bool DestroyWindow(IntPtr h);
        [DllImport("user32.dll")] static extern bool UpdateLayeredWindow(IntPtr h, IntPtr dst, ref Native.POINT at, ref Native.SIZE size, IntPtr src, ref Native.POINT from, uint key, ref BLEND blend, uint flags);
        [DllImport("gdi32.dll")] static extern IntPtr CreateDIBSection(IntPtr dc, ref Native.BITMAPINFOHEADER info, uint usage, out IntPtr bits, IntPtr section, uint offset);

        public static IntPtr Create(string name)
        {
            return ScreenMap.Real(() => CreateWindowEx(0x80000 /* LAYERED */ | 0x20 /* TRANSPARENT */ | 0x80 /* TOOLWINDOW */ | 0x8000000 /* NOACTIVATE */, "Static", name, 0x80000000 /* WS_POPUP */, 0, 0, 1, 1, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero));
        }

        // Its picture and place (premultiplied BGRA, the displays' real pixels).
        public static void Put(IntPtr h, int x, int y, int w, int v, byte[] px)
        {
            IntPtr screen = Native.GetDC(IntPtr.Zero), dc = Native.CreateCompatibleDC(screen), bits;
            var info = new Native.BITMAPINFOHEADER { biSize = 40, biWidth = w, biHeight = -v, biPlanes = 1, biBitCount = 32 };
            IntPtr bmp = CreateDIBSection(screen, ref info, 0, out bits, IntPtr.Zero, 0), old = IntPtr.Zero;
            try
            {
                if (bmp == IntPtr.Zero) return;
                Marshal.Copy(px, 0, bits, px.Length);
                old = Native.SelectObject(dc, bmp);
                var at = new Native.POINT { X = x, Y = y }; var from = new Native.POINT(); var size = new Native.SIZE(w, v);
                var blend = new BLEND { Alpha = 255, Format = 1 /* AC_SRC_ALPHA */ };
                ScreenMap.Real(() => UpdateLayeredWindow(h, screen, ref at, ref size, dc, ref from, 0, ref blend, 2 /* ULW_ALPHA */));
            }
            finally { if (old != IntPtr.Zero) Native.SelectObject(dc, old); if (bmp != IntPtr.Zero) Native.DeleteObject(bmp); Native.DeleteDC(dc); Native.ReleaseDC(IntPtr.Zero, screen); }
        }
    }

    static class WindowEdge
    {
        class Ring { public IntPtr[] Strips = new IntPtr[4]; public Native.RECT[] At; public int W, H, X, Y; public double Radius, K; public int[] Bodies; public bool Shown, Sampled; public DateTime Settled; }

        static readonly Dictionary<IntPtr, Ring> rings = new Dictionary<IntPtr, Ring>();
        static Native.WinEventProc onStack;
        static DispatcherTimer look;

        [DllImport("user32.dll")] static extern IntPtr BeginDeferWindowPos(int n);
        [DllImport("user32.dll")] static extern IntPtr DeferWindowPos(IntPtr info, IntPtr h, IntPtr after, int x, int y, int w, int v, uint flags);
        [DllImport("user32.dll")] static extern bool EndDeferWindowPos(IntPtr info);

        // The window was cut (again): its ring, painted for this size.
        public static void Show(IntPtr target, bool on, Native.RECT frame, double radius)
        {
            if (!on) { Remove(target); return; }
            Start();
            Ring ring; bool made = !rings.TryGetValue(target, out ring);
            if (made)
            {
                rings[target] = ring = new Ring { Bodies = Guess(target) };
                for (int i = 0; i < 4; i++)
                    ring.Strips[i] = Layered.Create("GlassDock Window Edge");
            }
            ring.W = frame.Right - frame.Left; ring.H = frame.Bottom - frame.Top; ring.Radius = radius;
            uint dpi = TrafficLights.DpiOf(target); ring.K = (dpi == 0 ? 96 : dpi) / 96.0;
            ring.Settled = DateTime.UtcNow; ring.Sampled = false;
            Draw(ring, frame.Left, frame.Top);
            Place(target, ring, frame);
        }

        // Its window moved, changed places in the stack, or went out of sight.
        public static void Follow(IntPtr target)
        {
            Ring ring; if (!rings.TryGetValue(target, out ring)) return;
            Native.RECT window, frame;
            if (!Native.IsWindow(target)) { Remove(target); return; }
            if (!Native.IsWindowVisible(target) || Native.IsIconic(target) || Native.IsCloaked(target) || !ScreenMap.Frame(target, out window, out frame)) { Hide(ring); return; }
            Place(target, ring, frame);
        }

        public static void Remove(IntPtr target)
        {
            Ring ring; if (!rings.TryGetValue(target, out ring)) return;
            rings.Remove(target);
            foreach (var s in ring.Strips) if (s != IntPtr.Zero) Layered.DestroyWindow(s);
        }

        static void Start()
        {
            if (onStack != null) return;
            bool queued = false; var ui = Dispatcher.CurrentDispatcher;
            onStack = App.Guard((hk, ev, h, obj, child, t, time) =>
            {
                if (queued || rings.Count == 0) return;
                queued = true;
                ui.BeginInvoke(new Action(() => { queued = false; foreach (var k in new List<IntPtr>(rings.Keys)) Follow(k); }), DispatcherPriority.Render);
            });
            Native.SetWinEventHook(0x0003, 0x0003, IntPtr.Zero, onStack, 0, 0, 2);   // brought forward
            Native.SetWinEventHook(0x8004, 0x8004, IntPtr.Zero, onStack, 0, 0, 2);   // changed places
            Native.SetWinEventHook(0x8017, 0x8018, IntPtr.Zero, onStack, 0, 0, 2);   // another desktop
            look = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
            look.Tick += delegate { try { Sample(); } catch (Exception ex) { App.Log(ex); } };
            look.Start();
        }

        static void Hide(Ring ring)
        {
            if (!ring.Shown) return;
            ring.Shown = false;
            foreach (var s in ring.Strips) Native.SetWindowPos(s, IntPtr.Zero, 0, 0, 0, 0, 0x80 /* HIDEWINDOW */ | Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE | 0x4 /* NOZORDER */);
        }

        static void Place(IntPtr target, Ring ring, Native.RECT frame)
        {
            if (frame.Right - frame.Left != ring.W || frame.Bottom - frame.Top != ring.H) { Hide(ring); return; }   // another size: painted anew when it's cut
            bool behind = Native.GetWindow(target, 2 /* GW_HWNDNEXT */) == ring.Strips[0];
            if (ring.Shown && behind && ring.X == frame.Left && ring.Y == frame.Top) return;
            ring.X = frame.Left; ring.Y = frame.Top; ring.Shown = true;
            ScreenMap.Real(() =>
            {
                var all = BeginDeferWindowPos(4);
                var after = target;
                for (int i = 0; i < 4 && all != IntPtr.Zero; i++)
                {
                    all = DeferWindowPos(all, ring.Strips[i], after, frame.Left + ring.At[i].Left, frame.Top + ring.At[i].Top, 0, 0, Native.SWP_NOSIZE | Native.SWP_NOACTIVATE | 0x40 /* SHOWWINDOW */);
                    after = ring.Strips[i];
                }
                return all != IntPtr.Zero && EndDeferWindowPos(all);
            });
        }

        static void Draw(Ring ring, int x, int y)
        {
            ring.At = EdgeArt.Strips(ring.W, ring.H, ring.Radius, ring.K);
            for (int i = 0; i < 4; i++)
            {
                var s = ring.At[i];
                int w = s.Right - s.Left, h = s.Bottom - s.Top;
                if (w <= 0 || h <= 0) continue;
                var px = EdgeArt.Paint(s, ring.W, ring.H, ring.Radius, ring.K, ring.Bodies);
                Layered.Put(ring.Strips[i], x + s.Left, y + s.Top, w, h, px);
            }
        }

        // Until it can be looked at: light, or dark if the window asked Windows for a dark title bar.
        static int[] Guess(IntPtr target)
        {
            int dark; bool d = Native.DwmGetWindowAttribute(target, 20, out dark, 4) == 0 && dark != 0;
            int c = d ? 0x202020 : 0xF3F3F3;
            return new[] { c, c, c, c };
        }

        // The front window, once it has been still for a moment: the colour it really has just inside each corner.
        static void Sample()
        {
            var front = Native.GetAncestor(Native.GetForegroundWindow(), 2);
            Ring ring; if (!rings.TryGetValue(front, out ring) || ring.Sampled || !ring.Shown || (DateTime.UtcNow - ring.Settled).TotalMilliseconds < 500) return;
            ring.Sampled = true;
            double scale; var f = ScreenMap.ToOwn(new Native.RECT { Left = ring.X, Top = ring.Y, Right = ring.X + ring.W, Bottom = ring.Y + ring.H }, Native.MonitorFromWindow(front, 2), out scale);
            int n = (int)Math.Ceiling(ring.Radius * scale * 0.3) + 2;
            var found = (int[])ring.Bodies.Clone(); var px = new byte[4];
            for (int i = 0; i < 4; i++)
            {
                int x = i % 2 == 0 ? f.Left + n : f.Right - 1 - n, y = i < 2 ? f.Top + n : f.Bottom - 1 - n;
                var top = i < 2 ? TrafficLights.TopColour(front, i == 1) : null;
                if (top != null) { found[i] = top.Value; continue; }
                if (Native.GetAncestor(Native.WindowFromPoint(new Native.POINT { X = x, Y = y }), 2) != front) continue;   // something is over it
                BitmapSource dot = Icons.CaptureScreen(x, y, 1, 1);
                dot.CopyPixels(px, 4, 0); found[i] = px[2] << 16 | px[1] << 8 | px[0];
            }
            bool same = true; for (int i = 0; i < 4; i++) if (found[i] != ring.Bodies[i]) same = false;
            if (same) return;
            ring.Bodies = found; Draw(ring, ring.X, ring.Y);
        }
    }
}
