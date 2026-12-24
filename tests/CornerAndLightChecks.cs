using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Windows;

namespace OpenDock
{
    // The rounded corners and the traffic lights over other apps' windows: everything about them that can be checked
    // without a window on the screen.
    static class CornerAndLightChecks
    {
        static void Need(bool ok, string what) { if (!ok) throw new Exception(what); }
        static Native.RECT R(int l, int t, int r, int b) { return new Native.RECT { Left = l, Top = t, Right = r, Bottom = b }; }

        public static void Run() { Shape(); Rules(); Peace(); Queue(); Places(); Pictures(); Edge(); }

        static void Shape()
        {
            foreach (double radius in new[] { 9.0, 20, 25, 30, 40, 80 })
                foreach (double least in new[] { 0.5, 0.999 })
                {
                    int w = 401, h = 300, x0 = 7, y0 = 1;
                    var rects = CornerShape.Rects(x0, y0, x0 + w, y0 + h, radius, least);
                    var inside = new bool[w, h];
                    foreach (var r in rects)
                        for (int y = r.Top; y < r.Bottom; y++) for (int x = r.Left; x < r.Right; x++) { Need(!inside[x - x0, y - y0], "cut-out covers a pixel twice"); inside[x - x0, y - y0] = true; }
                    for (int y = 0; y < h; y++)
                        for (int x = 0; x < w; x++)
                        {
                            Need(inside[x, y] == inside[w - 1 - x, y] && inside[x, y] == inside[x, h - 1 - y], "the four corners differ");
                            if (x < h && y < w) Need(inside[x, y] == inside[y, x] || Math.Max(x, y) > 100, "the curve isn't the same both ways");
                            Need(inside[x, y] == (CornerShape.Cover(Math.Min(x, w - 1 - x), Math.Min(y, h - 1 - y), radius) >= least), "cut-out and smooth edge disagree about a pixel");
                        }
                    for (int i = 1; i < rects.Count; i++) Need(rects[i].Top == rects[i - 1].Bottom, "rows out of order");   // (Windows refuses regions that aren't sorted)
                    var data = CornerShape.RegionData(rects);
                    Need(BitConverter.ToInt32(data, 0) == 32 && BitConverter.ToInt32(data, 8) == rects.Count && data.Length == 32 + 16 * rects.Count, "region header");
                    Need(BitConverter.ToInt32(data, 16) == x0 && BitConverter.ToInt32(data, 20) == y0 && BitConverter.ToInt32(data, 24) == x0 + w && BitConverter.ToInt32(data, 28) == y0 + h, "region doesn't reach the window's edges");
                }
            Need(CornerShape.Rects(0, 0, 10, 6, 20, 0.5).Sum(r => (r.Right - r.Left) * (r.Bottom - r.Top)) > 30, "tiny window cut away");
            Need(CornerShape.Rects(0, 0, 0, 5, 20, 0.5).Count == 0, "empty window");
            Need(WindowCorners.Grew("100x80/7,0/40", 101, 80) && WindowCorners.Grew("100x80/7,0/40", 90, 81) && !WindowCorners.Grew("100x80/7,0/40", 100, 80) && !WindowCorners.Grew("100x80/7,0/40", 60, 80), "which part has to be painted again");
        }

        static void Rules()
        {
            Func<CornerRules.Look, CornerRules.Act> d = CornerRules.Decide;
            Need(d(new CornerRules.Look { Ordinary = true }) == CornerRules.Act.Round, "ordinary window isn't rounded");
            Need(d(new CornerRules.Look { Ordinary = true, Child = true }) == CornerRules.Act.Ignore, "a control inside a window would be cut");
            Need(d(new CornerRules.Look { Resting = true }) == CornerRules.Act.Keep, "minimizing or a busy moment takes the corners off");
            Need(d(new CornerRules.Look { Ordinary = true, Filled = true }) == CornerRules.Act.Plain && d(new CornerRules.Look { Ordinary = true, Docked = true }) == CornerRules.Act.Plain && d(new CornerRules.Look { Ordinary = true, Unclippable = true }) == CornerRules.Act.Plain, "maximized, snapped or Chromium window is cut");
            Need(d(new CornerRules.Look { Ordinary = true, Dragged = true, Docked = true }) == CornerRules.Act.Keep, "corners change while a window is only being moved");
            Need(d(new CornerRules.Look { Ordinary = true, Dragged = true, Resized = true }) == CornerRules.Act.Plain, "a window being resized keeps a cut-out that's a frame late");

            var bounds = R(0, 0, 1920, 1080); var work = R(0, 30, 1920, 1080);
            Need(CornerRules.Docked(R(0, 30, 960, 1080), bounds, work) && CornerRules.Docked(R(960, 30, 1920, 555), bounds, work) && CornerRules.Docked(R(0, 30, 1920, 1080), bounds, work) && CornerRules.Docked(R(640, 30, 1280, 1080), bounds, work), "snapped windows");
            Need(!CornerRules.Docked(R(0, 30, 700, 500), bounds, work) && !CornerRules.Docked(R(300, 200, 1200, 900), bounds, work) && !CornerRules.Docked(R(8, 38, 956, 1072), bounds, work), "a floating window counts as snapped");
            Need(CornerRules.Docked(R(-1920, 0, -960, 1080), R(-1920, 0, 0, 1080), R(-1920, 0, 0, 1080)), "snapped on a display to the left");

            Need(TrafficLights.Styled(0x00CF0000, 0) && TrafficLights.Styled(0x00030000, 0), "app window left out");
            Need(!TrafficLights.Styled(0x50010000, 0) && !TrafficLights.Styled(0x50020000, 0), "a control that stops at Tab passes for a window");
            Need(!TrafficLights.Styled(0x00CF0000, Native.WS_EX_TOOLWINDOW) && !TrafficLights.Styled(unchecked((int)0x90000000), 0), "a tool window or a plain popup passes for an app window");
        }

        static void Peace()
        {
            var t = new Truce(); var now = new DateTime(2026, 1, 1);
            Need(!t.Lost(now) && !t.Lost(now.AddSeconds(1)) && !t.Lost(now.AddSeconds(2)) && t.Lost(now.AddSeconds(3)), "gives up too early or too late");
            Need(t.On(now.AddSeconds(10)) && !t.On(now.AddSeconds(30)), "first pause");
            for (int i = 0; i < 4; i++) t.Lost(now.AddSeconds(30 + i));
            Need(t.On(now.AddSeconds(140)) && !t.On(now.AddMinutes(5)), "second pause");
            for (int i = 0; i < 4; i++) t.Lost(now.AddMinutes(5).AddSeconds(i));
            Need(t.On(now.AddYears(1)), "an app that always takes its shape back is fought with forever");
            var calm = new Truce(); for (int i = 0; i < 20; i++) Need(!calm.Lost(now.AddSeconds(i * 6)), "an app that lost its shape now and then is given up on");
        }

        static void Queue()
        {
            var real = RegionQueue.Do;
            var gate = new ManualResetEvent(false); var began = new ManualResetEvent(false); var made = new List<string>();
            try
            {
                RegionQueue.Do = (h, c) => { began.Set(); if (h == (IntPtr)1) gate.WaitOne(5000); lock (made) made.Add(h + ":" + c.Right + (c.Outline ? "o" : "")); };
                RegionQueue.Set((IntPtr)1, new RegionQueue.Cut { Right = 1 }); began.WaitOne(5000);
                RegionQueue.Set((IntPtr)1, new RegionQueue.Cut { Right = 2, Outline = true }); RegionQueue.Set((IntPtr)1, new RegionQueue.Cut { Right = 3 });
                RegionQueue.Set((IntPtr)2, new RegionQueue.Cut { Right = 9 });
                for (int i = 0; i < 200 && RegionQueue.Busy((IntPtr)2); i++) Thread.Sleep(10);
                Need(made.SequenceEqual(new[] { "2:9" }) && RegionQueue.Busy((IntPtr)1), "one stuck app holds up the others");
                Need(!RegionQueue.Wait(30) && RegionQueue.Pending().SequenceEqual(new[] { (IntPtr)1 }), "a stuck app isn't written down for the next start");
                gate.Set();
                Need(RegionQueue.Wait(5000) && made.SequenceEqual(new[] { "2:9", "1:1", "1:3o" }), "changes to one window out of order: " + string.Join(" ", made.ToArray()));
            }
            finally { gate.Set(); RegionQueue.Do = real; }
        }

        static void Places()
        {
            double scale;
            var same = ScreenMap.Map(R(10, 20, 30, 40), R(0, 0, 1920, 1080), R(0, 0, 1920, 1080), out scale);
            Need(scale == 1 && same.Left == 10 && same.Bottom == 40, "a place moved on a single-scale desktop");
            var other = ScreenMap.Map(R(1920 + 1200, 300, 1920 + 1500, 600), R(1920, 0, 1920 + 3840, 2160), R(1920, 0, 1920 + 2560, 1440), out scale);
            Need(Math.Abs(scale - 2 / 3.0) < 1e-9 && other.Left == 1920 + 800 && other.Right == 1920 + 1000 && other.Top == 200, "a second display with another scale");

            // three 46 px buttons at the top right of a window whose right edge is at 1000
            Func<int, int, int> at = (x, y) => y < 0 || y >= 30 || x >= 1000 || x < 1000 - 138 ? 2 : x >= 954 ? 20 : x >= 908 ? 9 : 8;
            Need(TrafficLights.StillThere(at, 1000, 0, new Rect(-138, 0, 138, 30), 1) == true, "buttons that never moved");
            Need(TrafficLights.StillThere(at, 1000, 0, new Rect(-120, 0, 120, 30), 1) == false, "lights too narrow for the buttons");
            Need(TrafficLights.StillThere(at, 1000, 0, new Rect(-160, 0, 160, 30), 1) == false, "lights wider than the buttons");
            Need(TrafficLights.StillThere((x, y) => 1, 1000, 0, new Rect(-138, 0, 138, 30), 1) == false, "buttons that went away");
            Need(TrafficLights.StillThere((x, y) => -1, 1000, 0, new Rect(-138, 0, 138, 30), 1) == null, "a busy app counts as one without buttons");
        }

        // a title bar with three symbols on it
        static byte[] Bar(int w, int h, byte shade, bool symbols)
        {
            var px = new byte[w * h * 4];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    int i = (y * w + x) * 4; byte v = symbols && y > 10 && y < 20 && x % 46 > 18 && x % 46 < 28 && x % 9 == y % 9 ? (byte)(255 - shade) : shade;
                    px[i] = px[i + 1] = px[i + 2] = v;
                }
            return px;
        }
        static byte[] Noise(int w, int h, int seed) { var px = new byte[w * h * 4]; new Random(seed).NextBytes(px); return px; }

        static void Pictures()
        {
            Func<byte[], bool, TitleBarPicture> clean = (px, black) => TitleBarPicture.Clean(px, 142, 31, true, true, black);
            var bar = clean(Bar(142, 31, 240, true), false);
            Need(bar.Plain && bar.Light && Enumerable.Range(0, 142 * 31).All(i => bar.Pixels[i * 4] == 240), "Windows' symbols still show under the lights");
            Need(bar.Rows.Length == 31 * 4 && bar.Rows[4 * 15] == 240, "row colours");
            Need(!clean(Noise(142, 31, 1), false).Plain, "noise passes for a title bar");

            var j = new PictureJudge();
            Need(!j.Accept(clean(Noise(142, 31, 1), false), true, true) && j.Again, "a picture taken while the window was still opening is believed");
            Need(!j.Accept(clean(Noise(142, 31, 2), false), true, true), "a moving picture is believed");
            Need(j.Accept(clean(Bar(142, 31, 240, true), false), true, true), "a title bar isn't believed");
            Need(!j.Accept(clean(Bar(142, 31, 240, true), false), true, true), "the same picture is put up again");
            Need(!j.Accept(clean(Noise(142, 31, 3), false), true, true) && j.Accept(clean(Noise(142, 31, 3), false), true, true), "a title bar with a still picture on it is never shown");
            Need(j.Accept(clean(Bar(142, 31, 240, true), false), true, true), "back to plain");
            // a menu over it: the window is asked to draw itself, and draws another shade than the screen shows
            Need(!j.Accept(clean(Bar(142, 31, 200, true), false), false, true) && !j.Accept(clean(Bar(142, 31, 200, true), false), false, true), "the colour changes when a menu passes over");
            Need(j.Accept(clean(Bar(142, 31, 90, true), false), false, true), "a real change under a menu is missed");
            Need(!j.Accept(clean(Bar(142, 31, 0, false), true), true, true) && !j.Accept(clean(Bar(142, 31, 0, false), true), true, true) && j.Accept(clean(Bar(142, 31, 0, false), true), true, true), "black: only when it stays");
            j.Forget(); Need(j.Accept(clean(Bar(142, 31, 0, false), true), true, true), "a black title bar at another size");
        }

        static void Edge()
        {
            int w = 300, h = 200; double radius = 20;
            var bodies = new[] { 0x112233, 0x112233, 0x112233, 0x112233 };
            var strips = EdgeArt.Strips(w, h, radius, 1);
            for (int a = 0; a < 4; a++) for (int b = a + 1; b < 4; b++)
                Need(strips[a].Right <= strips[b].Left || strips[b].Right <= strips[a].Left || strips[a].Bottom <= strips[b].Top || strips[b].Bottom <= strips[a].Top, "strips overlap: the shadow would be twice as dark there");
            foreach (var s in strips)
            {
                var px = EdgeArt.Paint(s, w, h, radius, 1, bodies); int W = s.Right - s.Left;
                Need(px.Length == W * (s.Bottom - s.Top) * 4, "strip size");
                for (int y = s.Top; y < s.Bottom; y++)
                    for (int x = s.Left; x < s.Right; x++)
                    {
                        int i = ((y - s.Top) * W + x - s.Left) * 4;
                        Need(px[i] <= px[i + 3] && px[i + 1] <= px[i + 3] && px[i + 2] <= px[i + 3], "colour brighter than its alpha");
                        bool inWindow = x >= 0 && y >= 0 && x < w && y < h && CornerShape.Cover(Math.Min(x, w - 1 - x), Math.Min(y, h - 1 - y), radius) >= 0.999;
                        if (inWindow) Need(px[i + 3] == 0, "something is drawn under the window itself");
                        byte pb, pg, pr, pa; EdgeArt.Pixel(x, y, w, h, radius, 1, bodies[0], out pb, out pg, out pr, out pa);
                        Need(Math.Abs(pa - px[i + 3]) <= 1, "a strip differs from the ring it's cut from");
                    }
                Need(Enumerable.Range(0, W).All(x => s.Top >= 0 || px[x * 4 + 3] <= 3), "the shadow is cut off at the top");
                if (s.Bottom > h) Need(Enumerable.Range(0, W).All(x => px[((s.Bottom - s.Top - 1) * W + x) * 4 + 3] <= 3), "the shadow is cut off at the bottom");
            }
        }
    }
}
