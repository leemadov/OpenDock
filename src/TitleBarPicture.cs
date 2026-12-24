using System;
using System.Collections.Generic;

namespace OpenDock
{
    // A picture of the title bar under the traffic lights with Windows' own buttons taken out of it (pixels as blue,
    // green, red, unused). Each row's background is the colour most of that row has (the symbols are thin lines, a small
    // part of it); pixels that stand out from it are painted over, everything else stays as it is.
    class TitleBarPicture
    {
        public byte[] Pixels; public int W, H;
        public byte[] Rows;        // each row's background, 4 bytes a row
        public bool Black;         // mostly pure black: a failed picture, unless the title bar really is black
        public bool Plain;         // looks like a title bar: most rows are mostly one colour
        public bool Light;
        public long Hash;

        // edgeTop / edgeRight: the picture reaches the window's top / right edge, so its outline is in it and is kept.
        public static TitleBarPicture Clean(byte[] px, int W, int H, bool edgeTop, bool edgeRight, bool black)
        {
            int stride = W * 4;
            var p = new TitleBarPicture { Pixels = px, W = W, H = H, Black = black, Rows = new byte[H * 4] };
            var odd = new bool[W * H];
            var count = new Dictionary<int, int>();
            long lum = 0; int clear = 0;
            for (int r = 0; r < H; r++)
            {
                count.Clear();
                int best = 0, most = 0;
                for (int c = 0; c < W; c++)
                {
                    int i = r * stride + c * 4, key = Key(px, i), n;
                    count.TryGetValue(key, out n); count[key] = ++n;
                    if (n > most) { most = n; best = key; }
                }
                if (most * 10 >= W * 4) clear++;   // at least 40% of the row is one colour: title bar, not a picture
                long sb = 0, sg = 0, sr = 0; int m = 0;
                for (int c = 0; c < W; c++)
                {
                    int i = r * stride + c * 4;
                    if (Key(px, i) != best) continue;
                    sb += px[i]; sg += px[i + 1]; sr += px[i + 2]; m++;
                }
                int B0 = (int)(sb / m), G0 = (int)(sg / m), R0 = (int)(sr / m);
                p.Rows[r * 4] = (byte)B0; p.Rows[r * 4 + 1] = (byte)G0; p.Rows[r * 4 + 2] = (byte)R0; p.Rows[r * 4 + 3] = 255;
                lum += R0 + G0 + B0;
                for (int c = 0; c < W; c++)
                {
                    int i = r * stride + c * 4;
                    odd[r * W + c] = Math.Abs(px[i] - B0) + Math.Abs(px[i + 1] - G0) + Math.Abs(px[i + 2] - R0) > 14;
                }
            }
            p.Plain = clear * 10 >= H * 8;
            // a pixel's width around each symbol too, so no faint outline of it is left behind
            long hash = 17;
            for (int r = 0; r < H; r++)
                for (int c = 0; c < W; c++)
                {
                    bool near = false;
                    for (int dr = -1; dr <= 1 && !near; dr++)
                        for (int dc = -1; dc <= 1 && !near; dc++)
                        {
                            int rr = r + dr, cc = c + dc;
                            near = rr >= 0 && rr < H && cc >= 0 && cc < W && odd[rr * W + cc];
                        }
                    int i = r * stride + c * 4;
                    // the window's outline along the top and right edge and its rounded corner stay exactly as captured
                    bool edge = (edgeTop && r < 2) || (edgeRight && c >= W - 3);
                    if (near && !edge) { px[i] = p.Rows[r * 4]; px[i + 1] = p.Rows[r * 4 + 1]; px[i + 2] = p.Rows[r * 4 + 2]; }
                    px[i + 3] = 255;
                    hash = hash * 31 + (px[i] | px[i + 1] << 8 | px[i + 2] << 16);
                }
            p.Hash = hash * 31 + W * 7919 + H;
            p.Light = lum / H > 3 * 128;
            return p;
        }

        static int Key(byte[] px, int i) { return (px[i + 2] >> 3) << 10 | (px[i + 1] >> 3) << 5 | (px[i] >> 3); }
    }

    // Which pictures of a title bar to believe. One taken at the wrong moment (the window still opening, a video under it,
    // the screen black after a graphics reset, an app that draws itself differently when asked to) would stay on the title
    // bar as a patch of the wrong colour.
    class PictureJudge
    {
        long shown, waiting, printed; bool any, shownPrinted, shownActive;
        int blackSeen; bool wasBlack;   // the title bar really is black (seen on screen): black pictures of it are fine
        public bool WasBlack { get { return wasBlack; } }
        public bool Again { get; private set; }   // not sure yet: worth another look soon

        // fromScreen: taken off the screen, rather than drawn by the window when asked. active: the window was in front.
        public bool Accept(TitleBarPicture p, bool fromScreen, bool active)
        {
            Again = false;
            // (a black picture is believed only when the screen shows it three times in a row)
            if (p.Black && !wasBlack && (!fromScreen || ++blackSeen < 3)) { Again = fromScreen; return false; }
            if (!p.Black) blackSeen = 0;
            if (fromScreen) wasBlack = p.Black;
            // something that doesn't look like a plain title bar: only if it's still exactly the same at the next look
            if (!p.Plain && p.Hash != waiting) { waiting = p.Hash; Again = !any || fromScreen; return false; }
            if (p.Plain) waiting = 0;
            if (!fromScreen)
            {
                // What a window draws when asked can differ from what the screen shows (no see-through material behind it),
                // so it doesn't replace the real thing just because a menu passed over; only when it changed itself.
                bool changed = printed != 0 && p.Hash != printed; printed = p.Hash;
                if (any && !shownPrinted && shownActive == active && !changed) return false;
            }
            if (any && p.Hash == shown) { shownActive = active; return false; }   // the same as what's there: nothing to redraw
            any = true; shown = p.Hash; shownPrinted = !fromScreen; shownActive = active;
            return true;
        }

        // The spot changed (maximized, another display): the next picture counts even if it's the same.
        public void Forget() { shown = 0; waiting = 0; printed = 0; any = false; shownPrinted = false; }
    }
}
