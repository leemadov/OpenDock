using System;
using System.Collections.Generic;

namespace OpenDock
{
    // Lights on the left and Windows' title bar under a cover: which windows, which colours, and the cover's picture.
    static class WindowTopChecks
    {
        static void Need(bool ok, string what) { if (!ok) throw new Exception("window top: " + what); }

        public static void Run() { Which(); Colours(); Corner(); Picture(); }

        static void Which()
        {
            foreach (double k in new[] { 1.0, 1.25, 1.5, 2.0 })
            {
                int bar = (int)(31 * k);
                Need(TopRules.BarHeight(0x00CF0000, 100, 100 + bar, k) == bar, "a standard title bar isn't recognized");
                Need(TopRules.BarHeight(0x00CF0000, 100, 100, k) == 0 && TopRules.BarHeight(0x00CF0000, 100, 101, k) == 0, "an app that draws its own top would be covered");
                Need(TopRules.BarHeight(0x000F0000, 100, 100 + bar, k) == 0, "a window without a caption would be covered");
                Need(TopRules.BarHeight(0x00CF0000, 100, 100 + (int)(150 * k), k) == 0, "a whole ribbon would be covered");
                int top = 100, room = (int)Math.Ceiling(TopRules.Room * k);
                Func<int, Func<int, int, int>> tabsFrom = t => (x, y) => x < 50 + t ? 2 : 1;
                Need(TopRules.FreeLeft((x, y) => 2, 50, top, bar, (int)(320 * k), k) >= room, "an empty corner isn't free");
                Need(TopRules.FreeLeft((x, y) => x < 50 + 30 * k ? 3 : 2, 50, top, bar, (int)(320 * k), k) >= room, "the app's icon keeps the lights away");
                Need(TopRules.FreeLeft(tabsFrom((int)(8 * k)), 50, top, bar, (int)(320 * k), k) == 0 && TopRules.FreeLeft(tabsFrom((int)(60 * k)), 50, top, bar, (int)(320 * k), k) == 0, "lights over tabs");
                Need(TopRules.FreeLeft((x, y) => -1, 50, top, bar, (int)(320 * k), k) == -1, "a busy app counts as one with tabs");
                Need(TopRules.FreeLeft((x, y) => 2, 50, top, bar, (int)(60 * k), k) == 0, "lights in a window too narrow for them");
            }
            Need(TopRules.JustATitle((x, y) => x < 30 ? 3 : 2, 0, 800, 15, 1) && !TopRules.JustATitle((x, y) => x > 200 && x < 400 ? 1 : 2, 0, 800, 15, 1), "buttons an app draws in its title bar would be covered");
        }

        static byte[] Band(int W, int H, Func<int, int, int> color)
        {
            var px = new byte[W * H * 4];
            for (int y = 0; y < H; y++) for (int x = 0; x < W; x++) { int c = color(x, y), i = (y * W + x) * 4; px[i] = (byte)c; px[i + 1] = (byte)(c >> 8); px[i + 2] = (byte)(c >> 16); px[i + 3] = 255; }
            return px;
        }

        static void Colours()
        {
            var one = TopRules.Spans(Band(900, 4, (x, y) => 0xF9F9F9), 900, 4, 1);
            Need(one.Count == 1 && one[0].Left == 0 && one[0].Right == 900 && one[0].Color == 0xF9F9F9, "one colour");
            foreach (int edge in new[] { 200, 243, 317 })
            {
                var two = TopRules.Spans(Band(900, 4, (x, y) => x < edge ? 0xE8E8EC : 0xFFFFFF), 900, 4, 1);
                Need(two.Count == 2 && two[0].Right == edge && two[1].Left == edge && two[1].Right == 900, "a sidebar's edge at " + edge);
            }
            var button = TopRules.Spans(Band(900, 4, (x, y) => x >= 400 && x < 440 ? 0x0066CC : 0xFFFFFF), 900, 4, 1);
            Need(button.Count == 1 && button[0].Color == 0xFFFFFF, "a button makes a stripe in the title bar");
            var text = TopRules.Spans(Band(900, 4, (x, y) => x > 20 && x < 300 && x % 7 < 2 ? 0x202020 : 0xFFFFFF), 900, 4, 1);
            Need(text.Count == 1 && text[0].Color == 0xFFFFFF, "a menu's letters count as a colour");
            var many = TopRules.Spans(Band(900, 4, (x, y) => (x / 100) % 2 == 0 ? 0x336699 : 0xDDEEFF), 900, 4, 1);
            Need(many == null || many.Count <= 3, "stripes");
            var rnd = new Random(5); Need(TopRules.Spans(Band(900, 4, (x, y) => rnd.Next(0x1000000)), 900, 4, 1) == null, "a photo counts as plain");
            Need(TopRules.Spans(Band(900, 4, (x, y) => 0xF0F0F0 + (x / 300)), 900, 4, 1).Count == 1, "a faint gradient falls apart");
            var fit = TopRules.Fit(TopRules.Spans(Band(900, 4, (x, y) => x < 240 ? 0xE8E8EC : 0xFFFFFF), 900, 4, 1), 1200);
            Need(fit.Count == 2 && fit[0].Right == 240 && fit[1].Right == 1200 && TopRules.Fit(fit, 200).Count == 1 && TopRules.Fit(fit, 200)[0].Right == 200, "another width");
        }

        static void Corner()
        {
            int W = 320, H = 31; bool named; var rows = new byte[H * 4]; for (int i = 0; i < rows.Length; i++) rows[i] = 0xF0;
            Func<int, int, byte[]> ink = (a, b) => Band(W, H, (x, y) => x >= a && x < b && x % 5 < 3 && y > 9 && y < 21 ? 0x303030 : 0xF0F0F0);
            Need(TopRules.CleanEnd(ink(0, 0), W, H, rows, 84, W, 12, out named) == 84 && !named, "an empty corner takes more room than the lights");
            Need(TopRules.CleanEnd(ink(12, 28), W, H, rows, 84, W, 12, out named) == 84 && !named, "an icon counts as a name");
            Need(TopRules.CleanEnd(ink(40, 70), W, H, rows, 84, W, 12, out named) == 84 && named, "a short name gets lost under the lights");
            int end = TopRules.CleanEnd(ink(40, 140), W, H, rows, 84, W, 12, out named); Need(end >= 150 && end <= 156 && named, "a name cut in half");
            Need(TopRules.CleanEnd(ink(40, 320), W, H, rows, 84, W, 12, out named) == 0, "a line that never ends");
        }

        static void Picture()
        {
            var spans = new List<TopRules.Span> { new TopRules.Span { Left = 0, Right = 240, Color = 0xE8E8EC }, new TopRules.Span { Left = 240, Right = 600, Color = 0x1E1E1E } };
            foreach (double radius in new[] { 0.0, 8, 20 })
                foreach (int rim in new[] { 0, 1 })
                {
                    int w = 600, h = 31; var px = TopArt.Paint(w, h, spans, "", true, radius, rim, 84, 1);
                    Func<int, int, int> alpha = (x, y) => px[(y * w + x) * 4 + 3];
                    Need(px.Length == w * h * 4 && alpha(300, 15) == 255 && alpha(rim, 28) == 255 && alpha(300, rim) == 255, "the cover has holes");
                    if (radius > 0) Need(alpha(0, 0) == 0 && alpha(w - 1, 0) == 0, "square corners on a round window");
                    if (rim > 0) Need(alpha(300, 0) == 0 && alpha(0, 28) == 0 && alpha(w - 1, 28) == 0, "the window's outline is covered");
                    for (int y = 0; y < h; y++) for (int x = 0; x < w; x++) { int i = (y * w + x) * 4; Need(px[i] <= px[i + 3] && px[i + 1] <= px[i + 3] && px[i + 2] <= px[i + 3], "colours brighter than their alpha"); Need(alpha(x, y) == alpha(w - 1 - x, y), "left and right corner differ"); }
                    int a = (28 * w + 100) * 4, b = (28 * w + 400) * 4; Need(px[a + 2] == 0xE8 && px[b + 2] == 0x1E, "the colours aren't the window's");
                }
            // the name is in the middle, clear of the lights, and leaves out what doesn't fit
            foreach (var title in new[] { "Notes", new string('W', 200) })
            {
                var with = TopArt.Paint(600, 31, new List<TopRules.Span> { spans[0] }, title, true, 0, 0, 84, 1); bool any = false;
                for (int y = 0; y < 31; y++) for (int x = 0; x < 600; x++) if (with[(y * 600 + x) * 4 + 2] != 0xE8) { any = true; Need(x >= 82 && x <= 518, "the name runs under the lights"); }
                Need(any, "no name");
            }
        }
    }
}
