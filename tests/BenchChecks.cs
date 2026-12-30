using System;
using System.Diagnostics;
using System.Linq;
using System.Windows;

namespace OpenDock
{
    // `checks.exe --bench`: how long the glass takes to draw, per pane size, on this PC (median of several runs after a warm-up).
    // Numbers only; nothing is checked.
    static class BenchChecks
    {
        static double Median(Func<object> work, int runs)
        {
            work(); work();   // warm-up (JIT, caches)
            var t = new double[runs];
            for (int i = 0; i < runs; i++) { var sw = Stopwatch.StartNew(); work(); t[i] = sw.Elapsed.TotalMilliseconds; }
            Array.Sort(t); return t[runs / 2];
        }

        public static void Run()
        {
            int sw = 3440, sh = 1440;
            var src = new byte[sw * sh * 4];
            var rnd = new Random(1);
            for (int y = 0; y < sh; y++) for (int x = 0; x < sw; x++)
            {
                int o = (y * sw + x) * 4;
                src[o] = (byte)(120 + 100 * Math.Sin(x * 0.01) + rnd.Next(8)); src[o + 1] = (byte)(120 + 100 * Math.Sin(y * 0.013 + 1)); src[o + 2] = (byte)(120 + 100 * Math.Sin((x + y) * 0.007 + 2)); src[o + 3] = 255;
            }
            Console.WriteLine("glass draw time on this PC (ms, median), cores: " + Environment.ProcessorCount);
            foreach (var c in new[] {
                Tuple.Create("Dock bar (1100 x 104)", 1100, 104, 52.0, Atlas.GlassLook.Regular),
                Tuple.Create("Control Center, music tile (284 x 136)", 284, 136, 32.0, Atlas.GlassLook.ControlCenter),
                Tuple.Create("Control Center, small tile (64 x 64)", 64, 64, 32.0, Atlas.GlassLook.ControlCenter),
                Tuple.Create("Spotlight (680 x 70)", 680, 70, 20.0, Atlas.GlassLook.Regular),
                Tuple.Create("Window-sized pane (1400 x 900)", 1400, 900, 18.0, Atlas.GlassLook.Regular) })
            {
                var pane = new Atlas.GlassPane { Look = c.Item5, Dark = false, Scale = 1, Radius = c.Item4 };
                var rect = new Rect(200, 200, c.Item2, c.Item3);
                double cs = Median(() => Atlas.LiquidGlass.Render(src, sw, sh, rect.X, rect.Y, rect.Width, rect.Height, c.Item2, c.Item3, pane), 15);
                Console.WriteLine("  " + c.Item1.PadRight(42) + cs.ToString("0.00").PadLeft(8) + " ms");
            }
            // the whole Control Center at once (about 24 pieces of glass)
            var tiles = new[] { new[] { 284, 136 }, new[] { 136, 64 }, new[] { 64, 64 }, new[] { 64, 64 }, new[] { 136, 64 }, new[] { 64, 64 }, new[] { 64, 64 }, new[] { 284, 64 }, new[] { 284, 64 }, new[] { 64, 64 }, new[] { 64, 64 }, new[] { 64, 64 }, new[] { 64, 64 }, new[] { 136, 64 }, new[] { 64, 64 }, new[] { 64, 64 } };
            double all = Median(() =>
            {
                foreach (var t in tiles) Atlas.LiquidGlass.Render(src, sw, sh, 2500, 40, t[0], t[1], t[0], t[1], new Atlas.GlassPane { Look = Atlas.GlassLook.ControlCenter, Scale = 1, Radius = Math.Min(t[0], t[1]) / 2 });
                return null;
            }, 9);
            Console.WriteLine("  " + "Control Center, all 16 tiles".PadRight(42) + all.ToString("0.00").PadLeft(8) + " ms");
            // a screen grab (what the traffic lights and the menu bar do repeatedly while idle)
            double grab = Median(() => Icons.CaptureScreen(0, 0, 1200, 60), 15);
            Console.WriteLine("  " + "screen grab, 1200 x 60 (BitBlt)".PadRight(42) + grab.ToString("0.00").PadLeft(8) + " ms");
            double procs = Median(() => System.Diagnostics.Process.GetProcesses().Length, 9);
            Console.WriteLine("  " + "Process.GetProcesses() (Capture guard, every 2 s)".PadRight(42) + procs.ToString("0.00").PadLeft(8) + " ms");
        }
    }
}
