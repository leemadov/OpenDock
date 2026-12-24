using System;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace OpenDock
{
    // Lee's own glass and window buttons (Atlas Glass, Atlas Lights) as GlassDock uses them.
    static class AtlasChecks
    {
        static void Need(bool ok, string what) { if (!ok) throw new Exception(what); }

        static byte[] Plain(int w, int h, byte b, byte g, byte r)
        {
            var px = new byte[w * h * 4];
            for (int i = 0; i < px.Length; i += 4) { px[i] = b; px[i + 1] = g; px[i + 2] = r; px[i + 3] = 255; }
            return px;
        }
        static byte[] Bytes(BitmapSource s) { var px = new byte[s.PixelWidth * s.PixelHeight * 4]; s.CopyPixels(px, s.PixelWidth * 4, 0); return px; }
        static double Linear(double v) { return v <= 0.04045 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4); }

        public static void Run()
        {
            Need(Liquid.Own && WindowLights.On, "Lee's glass and window buttons aren't the ones in use");
            Glass(); Reading(); Buttons(); Sides();
            Console.WriteLine("Lee's glass and window buttons: whole corners, no gray over the scene, readable text, slider, button places, both sides of a window passed");
        }

        static void Glass()
        {
            foreach (double k in new[] { 1.0, 1.25, 1.5, 2.0 })
            {
                int w = (int)(300 * k), h = (int)(120 * k);
                var glass = Liquid.Pane(Plain(w, h, 200, 90, 40), w, h, new Rect(20 * k, 20 * k, 260 * k, 64 * k), 32 * k, k, global::Atlas.GlassLook.ControlCenter, false);
                Need(glass != null && glass.PixelWidth == (int)Math.Round(260 * k) && glass.PixelHeight == (int)Math.Round(64 * k), "the glass has another size than its panel");
                var px = Bytes(glass);
                for (int i = 0; i < px.Length; i += 4) Need(px[i] + px[i + 1] + px[i + 2] > 60, "a hole in the glass's corner");
                int mid = (glass.PixelHeight / 2 * glass.PixelWidth + glass.PixelWidth / 2) * 4;
                Need(px[mid] - px[mid + 2] > 140, "the glass washes out the color behind it");
            }
            // over a small capture the glass still comes out at the screen's own size
            var big = Liquid.Pane(Plain(200, 60, 90, 90, 90), 200, 60, new Rect(10, 10, 180, 37), 10, 0.75, global::Atlas.GlassLook.ControlCenter, false, 360, 74, 1.4);
            Need(big.PixelWidth == 360 && big.PixelHeight == 74, "a half-size capture gives a half-size Dock");
        }

        static void Reading()
        {
            int keep = Settings.GlassTint;
            var old = new SolidColorBrush(Color.FromArgb(0x38, 0, 0, 0)); old.Freeze();
            try
            {
                Settings.GlassTint = 50;
                for (int v = 0; v <= 255; v += 15)
                {
                    foreach (bool dark in new[] { false, true })
                    {
                        // cards and menus: the glass is light under dark text and dark under white text by itself
                        var glass = Liquid.Pane(Plain(200, 100, (byte)v, (byte)v, (byte)v), 200, 100, new Rect(20, 10, 160, 80), 16, 1, global::Atlas.GlassLook.Regular, dark);
                        var menu = new SolidColorBrush(dark ? Color.FromArgb(0x8C, 0x2B, 0x2B, 0x2D) : Color.FromArgb(0x80, 0xF6, 0xF6, 0xF6)); menu.Freeze();
                        var veil = ((SolidColorBrush)Liquid.Veil(glass, !dark, menu)).Color;
                        var px = Bytes(glass); double g = px[(50 * 160 / 2 + 40 * 0 + 80) * 4] / 255.0, a = veil.A / 255.0, back = g * (1 - a) + veil.G / 255.0 * a;
                        double paper = Linear(back) + 0.05, ink = dark ? Linear(back * 0.05 + 0.95) + 0.05 : Linear(back * 0.1) + 0.05, contrast = dark ? ink / paper : paper / ink;
                        Need(contrast >= 4.2, "text on a " + (dark ? "dark" : "light") + " card can't be read over gray " + v + ": " + contrast);
                        Need(veil.A <= menu.Color.A, "more tint than before");
                    }
                }
                var night = Liquid.Pane(Plain(200, 100, 70, 50, 40), 200, 100, new Rect(20, 10, 160, 80), 16, 1, global::Atlas.GlassLook.ControlCenter, false);
                Need(((SolidColorBrush)Liquid.Veil(night, false, old)).Color.A == 0, "a tint where white text reads already");
                var day = Liquid.Pane(Plain(200, 100, 150, 150, 150), 200, 100, new Rect(20, 10, 160, 80), 16, 1, global::Atlas.GlassLook.ControlCenter, false);
                int at50 = ((SolidColorBrush)Liquid.Veil(day, false, old)).Color.A;
                Settings.GlassTint = 0; int at0 = ((SolidColorBrush)Liquid.Veil(day, false, old)).Color.A;
                Settings.GlassTint = 100; var solid = new SolidColorBrush(Color.FromArgb(242, 0, 0, 0)); int at100 = ((SolidColorBrush)Liquid.Veil(day, false, solid)).Color.A;
                Need(at0 == 0 && at50 > 0 && at50 <= 0x38 && at100 > 230, "the Liquid Glass slider: " + at0 + ", " + at50 + ", " + at100);
            }
            finally { Settings.GlassTint = keep; }
        }

        static void Buttons()
        {
            // over other apps: yellow, green, red; on GlassDock's own windows: red, yellow, green
            foreach (var order in new[] { new[] { 1, 2, 0 }, new[] { 0, 1, 2 } })
            {
                var w = new WindowLights(17, order);
                w.Row.Measure(new Size(200, 100)); w.Row.Arrange(new Rect(w.Row.DesiredSize));
                Need(w.Row.DesiredSize.Width <= LightsWindow.RowWidth - 14 + 4, "the row is wider than the space it is given");
                for (int i = 0; i < 3; i++)
                {
                    double x = w.Row.LeftOf((Atlas.Light)order[i]) + 8.5;
                    Need((int)w.Row.At(new Point(x, 8.5)) == order[i], "button " + i + " answers for another one");
                    if (i > 0) Need(x > w.Row.LeftOf((Atlas.Light)order[i - 1]) + 8.5 + 17, "buttons overlap");
                }
                Need(VisualTreeHelper.HitTest(w.Row, new Point(w.Row.LeftOf((Atlas.Light)order[1]) + 8, 8)) != null, "a button doesn't take the pointer");
                foreach (var beside in new[] { new Point(-8, 8), new Point(w.Row.DesiredSize.Width + 8, 8), new Point(20, 26) })
                    Need(VisualTreeHelper.HitTest(w.Row, beside) == null, "the halo takes the pointer from the title bar");
                Need(w.Row.At(new Point(-20, 8)) == Atlas.Light.None && w.Row.At(new Point(20, 40)) == Atlas.Light.None, "the row answers beside its buttons");
            }
            // one by one: a gray button that lights up is gray, then between, then exactly the colored one
            var gray = new Atlas.Lights { Active = false }; var full = new Atlas.Lights { Active = true };
            gray.Update(0.016f); full.Update(0.016f);
            var off = gray.Render(80, 26, 1, 6, 6); var on = full.Render(80, 26, 1, 6, 6);
            gray.Near[1] = true; gray.Update(0.1f); var half = gray.Render(80, 26, 1, 6, 6);
            for (int i = 0; i < 10; i++) gray.Update(0.1f);
            var lit = gray.Render(80, 26, 1, 6, 6);
            Func<int, int> px = place => (13 * 80 + 6 + place * 23 + 7) * 4;
            Need(!half.SequenceEqual(off) && !half.SequenceEqual(lit), "the color doesn't fade in");
            for (int c = 0; c < 4; c++) Need(lit[px(1) + c] == on[px(1) + c] && lit[px(0) + c] == off[px(0) + c] && lit[px(2) + c] == off[px(2) + c], "the wrong button lit up");
            Need(!gray.Update(0.1f), "a resting row keeps asking to be drawn");
        }

        static System.Collections.Generic.IEnumerable<DependencyObject> Inside(DependencyObject from)
        {
            yield return from;
            foreach (var o in LogicalTreeHelper.GetChildren(from).OfType<DependencyObject>()) foreach (var i in Inside(o)) yield return i;
        }

        // The window that carries the buttons over an app's: made for either side, moved to the other and back, with the new
        // buttons and with the old beads behind the switch. The buttons are there once, in that side's order.
        static void Sides()
        {
            bool was = WindowLights.On; var area = new Rect(0, 0, 146, 31); const BindingFlags inner = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
            try
            {
                foreach (bool now in new[] { true, false }) foreach (bool first in new[] { true, false })
                {
                    WindowLights.On = now;
                    var w = new LightsWindow(IntPtr.Zero, area, null, new TopRules.Look { Left = first, Bar = first ? 31 : 0, Free = 200 }, false, 96);
                    try
                    {
                        foreach (bool left in new[] { first, !first, first })
                        {
                            var type = typeof(LightsWindow).GetNestedType("Place", inner); var place = Activator.CreateInstance(type, true);
                            type.GetField("Found", inner).SetValue(place, area); type.GetField("Covered", inner).SetValue(place, area);
                            type.GetField("Top", inner).SetValue(place, new TopRules.Look { Left = left, Bar = left ? 31 : 0, Free = 200 });
                            typeof(LightsWindow).GetMethod("Use", inner).Invoke(w, new[] { place });
                            var all = Inside((DependencyObject)w.Content).ToList();
                            var own = all.OfType<WindowLights>().ToList(); var beads = all.OfType<System.Windows.Shapes.Ellipse>().Count();
                            Need(own.Count == (now ? 1 : 0) && beads == (now ? 0 : 9), "a window's buttons: " + own.Count + " rows, " + beads + " bead parts, left " + left);
                            if (now) Need(own[0].Row.LeftOf(Atlas.Light.Close) < 1 == left, "the red button is on the wrong end, left " + left);
                        }
                    }
                    finally { w.Close(); }
                }
            }
            finally { WindowLights.On = was; }
        }

        // build.bat check --glass-speed: what the glass costs, beside the glass before it.
        public static int Speed()
        {
            var random = new Random(5);
            int W = 1920, H = 700; var scene = new byte[W * H * 4];
            for (int y = 0; y < H; y++) for (int x = 0; x < W; x++) { int o = (y * W + x) * 4; scene[o] = (byte)(128 + 100 * Math.Sin(x / 37.0)); scene[o + 1] = (byte)(128 + 100 * Math.Sin(y / 23.0)); scene[o + 2] = (byte)random.Next(60, 200); scene[o + 3] = 255; }
            var half = new byte[960 * 60 * 4]; for (int i = 0; i < half.Length; i++) half[i] = scene[i];
            Console.WriteLine("{0} processors, {1}", Environment.ProcessorCount, IntPtr.Size == 8 ? "64-bit" : "32-bit");
            Time("Dock 928 x 70, half-size capture", 40, () =>
            {
                Liquid.Dock = true;
                try { return Liquid.Smear(Liquid.RenderLens(half, 960, 60, new Rect(10, 8, 464, 35), 10, 7, 13, false, 0, 1.5, 0.7, 0.55, 2.5, true), 10, 7, 1.5); } finally { Liquid.Dock = false; }
            }, () => Liquid.Pane(half, 960, 60, new Rect(10, 8, 464, 35), 10, 0.5, global::Atlas.GlassLook.ControlCenter, false, 928, 70, 1.4));
            Time("The same while something moves", 40, () => Liquid.RenderLens(half, 960, 60, new Rect(10, 8, 464, 35), 10, 7, 13, false, 0, 1.5, 0.7, 0.55, 2.5, true), () => Liquid.Pane(half, 960, 60, new Rect(10, 8, 464, 35), 10, 0.5, global::Atlas.GlassLook.ControlCenter, false, 0, 0, 1.4));
            Time("Control Center, 14 tiles", 12, () => { BitmapSource b = null; Liquid.Look = true; try { foreach (var t in Tiles) b = Liquid.RenderLens(scene, W, H, t, 32, 19, 38, false, 0, 1.5, 0, 1, 2.5, true); } finally { Liquid.Look = false; } return b; },
                () => { BitmapSource b = null; foreach (var t in Tiles) b = Liquid.Pane(scene, W, H, t, 32, 1, global::Atlas.GlassLook.ControlCenter, false); return b; });
            Time("Window 920 x 660, quarter-size capture", 40, () => Liquid.RenderLens(scene, W, H, new Rect(0, 0, 230, 165), 6, 0, 0, false, 0, 1.5, 0.5, 1, 0, true),
                () => Liquid.Pane(scene, W, H, new Rect(0, 0, 230, 165), 3, 0.25, global::Atlas.GlassLook.Regular, true, 0, 0, 2.4, false));
            return 0;
        }
        static readonly Rect[] Tiles = Enumerable.Range(0, 14).Select(i => i < 5 ? new Rect(20 + i * 160, 20, 140, 64) : new Rect(20 + i * 76, 120, 64, 64)).ToArray();

        static void Time(string what, int runs, Func<BitmapSource> before, Func<BitmapSource> now)
        {
            var ms = new double[2]; var cpu = new double[2]; var me = Process.GetCurrentProcess();
            for (int w = 0; w < 2; w++)
            {
                bool own = Liquid.Own; Liquid.Own = w == 1; var f = w == 0 ? before : now;
                for (int i = 0; i < 5; i++) f();
                var t = new double[runs]; me.Refresh(); var c0 = me.TotalProcessorTime;
                for (int i = 0; i < runs; i++) { var s = Stopwatch.StartNew(); f(); t[i] = s.Elapsed.TotalMilliseconds; }
                me.Refresh(); cpu[w] = (me.TotalProcessorTime - c0).TotalMilliseconds / runs; Array.Sort(t); ms[w] = t[runs / 2]; Liquid.Own = own;
            }
            Console.WriteLine("{0}: before {1:N1} ms ({2:N1} ms of processor), Lee's glass {3:N1} ms ({4:N1})", what, ms[0], cpu[0], ms[1], cpu[1]);
        }
    }
}
