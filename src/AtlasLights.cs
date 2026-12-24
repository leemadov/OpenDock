// Atlas Lights for C# apps: the macOS 27 close, minimize and full screen buttons as pixels. One file, no dependencies.
// For WPF use the ready control in AtlasWpf.cs. Elsewhere:
//
//     var lights = new Atlas.Lights { Dark = true, Active = true };
//     lights.Move(x, y); lights.Down(); var what = lights.Up();        // pointer, in points from the row's top left corner
//     if (lights.Update(dt)) pixels = lights.Render(w, h, scale, left, top);
//
// Lengths are points: a button is 14 wide and the next one starts 23 further on, so the row is 60 x 14.
// The drawing is src/atlas_lights.cpp in C#. Change both together: tests/ compares them pixel by pixel.
// Written for the C# compiler that ships with Windows (C# 5).
//
// Added for GlassDock: Near (buttons of a gray row that light up one by one, with a fade) and Signs (symbols without a pointer over
// them, for touch). With neither set the pixels are the same as in the original.
using System;

namespace Atlas
{
    public enum Light { None = -1, Close = 0, Minimize = 1, FullScreen = 2, Zoom = 3 }      // Zoom: the green button while it shows a plus

    public sealed class Lights
    {
        public const float Button = 14, Pitch = 23, Width = 60;
        public const float Margin = 6;           // room to leave around the row: a held button grows and has a faint glow

        // Set these any time, then keep calling Update until it returns false.
        public bool Dark, Active = true, FullScreen, GreenZooms, Edited, Option, Calm;
        public readonly bool[] Disabled = new bool[3];
        public readonly bool[] Near = new bool[3];       // in a gray row: this button shows its color, by kind
        public bool Signs;                               // the symbols show without a pointer
        public readonly int[] Order = { 0, 1, 2 };       // which button stands where, left to right. A Mac has close, minimize, full screen

        sealed class Tween
        {
            float from, to, t = 1;
            public float Value { get { return (float)(from + (float)((to - from) * Ease(t))); } }
            public void Aim(float v) { if (v != to) { from = Value; to = v; t = 0; } }
            public bool Run(float step) { if (t >= 1) return false; t += step; if (t > 1) t = 1; return true; }
        }
        struct Pose { public float A, B, D, X, Y; }     // symmetric matrix (A B, B D) and shift
        static readonly Pose Rest = new Pose { A = 1, D = 1 };
        sealed class Bead { public readonly Tween Sign = new Tween(), Lit = new Tween(), Wake = new Tween(); public Pose From = Rest, Now = Rest; public float T = 1; }

        readonly Bead[] beads = { new Bead(), new Bead(), new Bead() };      // by kind, not by place
        bool over, first = true;
        int held = -1;
        float mx, my;
        uint last;

        int Place(int kind) { return Order[0] == kind ? 0 : Order[1] == kind ? 1 : 2; }
        int KindAt(int slot) { return Math.Min(2, Math.Max(0, Order[slot])); }

        public bool Hovered { get { return over || held >= 0; } }

        // Which button lies there. The areas touch, so the row has no dead spots.
        public Light At(float x, float y)
        {
            if (!(y >= -3) || y >= 17 || !(x >= -4.5f) || x >= Width + 4.5f) return Light.None;
            return (Light)KindAt(Math.Min(2, Math.Max(0, (int)((x + 4.5f) / Pitch))));
        }
        public void Move(float x, float y) { mx = x; my = y; over = At(x, y) != Light.None; }
        public void Leave() { over = false; if (held < 0) Option = false; }
        public void Down()
        {
            int k = (int)At(mx, my);
            if (k < 0 || Disabled[k]) return;
            held = k;
            beads[k].From = beads[k].Now; beads[k].T = 0;
        }
        // The button to act on, or None.
        public Light Up()
        {
            int k = held;
            Cancel();
            if (k < 0 || (int)At(mx, my) != k) return Light.None;
            return k == 2 && !FullScreen && GreenZooms != Option ? Light.Zoom : (Light)k;
        }
        // The press is lost, without an action.
        public void Cancel()
        {
            if (held < 0) return;
            beads[held].From = beads[held].Now; beads[held].T = 0;
            held = -1;
        }

        const float Grow = 1.143f, Pull = 1.7f, Stretch = .085f, Reach = 26;     // held down: size, how far it follows the pointer, how far it stretches

        Pose Goal(int kind)
        {
            var p = Rest;
            if (held != kind) return p;
            p.A = p.D = Grow;
            float dx = mx - (Place(kind) * Pitch + 7), dy = my - 7, far = (float)Math.Sqrt(dx * dx + dy * dy);
            if (far < 1 || Calm) return p;
            // Pulled like a drop: longer towards the pointer, thinner across, same area.
            float t = (float)Math.Tanh(far / Reach), k = 1 + Stretch * t, along = Grow * k, across = Grow / k, cx = dx / far, cy = dy / far;
            p.A = across + (along - across) * cx * cx; p.B = (along - across) * cx * cy; p.D = across + (along - across) * cy * cy;
            p.X = cx * Pull * t; p.Y = cy * Pull * t;
            return p;
        }

        uint State()
        {
            uint s = 0; int i = 0;
            foreach (bool b in new[] { Dark, Active, FullScreen, GreenZooms, Edited, Option, Disabled[0], Disabled[1], Disabled[2], Hovered }) { if (b) s |= 1u << i; i++; }
            return s | (uint)(Order[0] & 3) << 10 | (uint)(Order[1] & 3) << 12 | (uint)(Order[2] & 3) << 14
                | (Near[0] ? 1u << 16 : 0) | (Near[1] ? 1u << 17 : 0) | (Near[2] ? 1u << 18 : 0) | (Signs ? 1u << 19 : 0);
        }

        // Moves the animations on by dt seconds. True when the picture changed: draw again, and call it again next frame.
        public bool Update(float dt)
        {
            bool changed = first || State() != last;
            dt = Math.Min(Math.Max(dt, 0f), .1f);
            for (int k = 0; k < 3; k++)
            {
                var b = beads[k];
                float dx = mx - (Place(k) * Pitch + 7), dy = my - 7;
                b.Sign.Aim((Hovered || Signs) && !Disabled[k] ? 1 : 0);
                b.Wake.Aim(Near[k] ? 1 : 0);
                b.Lit.Aim(held == k && dx * dx + dy * dy < 100 ? 1 : 0);
                bool still = Calm || first;
                changed |= b.Sign.Run(still ? 1 : dt / .1f); changed |= b.Lit.Run(still ? 1 : dt / .18f); changed |= b.Wake.Run(still ? 1 : dt / .3f);
                bool moving = b.T < 1;
                if (moving) b.T = still ? 1 : Math.Min(1f, b.T + dt / (held == k ? .22f : .5f));
                Pose g = Goal(k), old = b.Now, f = b.From;
                if (b.T < 1)
                {
                    float e = Between(SpringAt, SpringV, b.T);
                    b.Now = new Pose { A = f.A + (g.A - f.A) * e, B = f.B + (g.B - f.B) * e, D = f.D + (g.D - f.D) * e, X = f.X + (g.X - f.X) * e, Y = f.Y + (g.Y - f.Y) * e };
                }
                else b.Now = g;
                changed |= moving || old.A != b.Now.A || old.B != b.Now.B || old.D != b.Now.D || old.X != b.Now.X || old.Y != b.Now.Y;
            }
            first = false;
            last = State();
            return changed;
        }

        // ---- Drawing -----------------------------------------------------------------------------------------------

        struct Rgba
        {
            public float R, G, B, A;
            public Rgba(float r, float g, float b, float a) { R = r; G = g; B = b; A = a; }
            public Rgba(int v, float a) { R = (v >> 16 & 255) / 255f; G = (v >> 8 & 255) / 255f; B = (v & 255) / 255f; A = a; }
        }
        sealed class Theme
        {
            public readonly int[] Body; public readonly int Glow, Edge, Halo, Sign; public readonly float GlowA;
            public Theme(int[] body, int glow, float glowA, int edge, int halo, int sign) { Body = body; Glow = glow; GlowA = glowA; Edge = edge; Halo = halo; Sign = sign; }
        }
        static readonly Theme[] Themes =
        {
            new Theme(new[] { 0xf3726a, 0xfc7166, 0xfc776e, 0xfa8377, 0xe78b90 }, 0xf88f87, 1, 0x79050e, 0xff4650, 0x980000),       // light
            new Theme(new[] { 0xf1b844, 0xfbbf32, 0xfec533, 0xfecc39, 0xf0cc78 }, 0xfdd544, 1, 0x5f2300, 0xff963c, 0x9f4200),
            new Theme(new[] { 0x65c638, 0x6cd03f, 0x7cd655, 0x92d877, 0xa0ce84 }, 0xa4e47e, .77f, 0x033601, 0x5ad246, 0x217c06),
            new Theme(new[] { 0xf37566, 0xf4574d, 0xf05248, 0xea5951, 0xf06363 }, 0xef6f61, 1, 0xefd7d3, 0xff3c32, 0x8e0000),       // dark
            new Theme(new[] { 0xf2ba0a, 0xfab501, 0xfdb901, 0xf8c500, 0xfdcb1f }, 0xffffae, .23f, 0xeeffb5, 0xffbe00, 0xa83a00),
            new Theme(new[] { 0x65cc2c, 0x1cbe00, 0x01ba00, 0x16b700, 0x3bbe1a }, 0x6bcc44, 1, 0xccfac8, 0x00c800, 0x2a7a00)
        };
        static readonly float[] OffLight = { .045f, .053f, .057f, .048f, .07f }, OffDark = { .19f, .19f, .165f, .145f, .135f };
        static readonly float[] BodyAt = { .04f, .25f, .5f, .74f, .95f }, EdgeAt = { 0, .07f, .25f, .47f, .53f, .75f, .93f, 1 };
        static readonly float[][] EdgeV =          // light, dark, and both switched off
        {
            new[] { .03f, .06f, .31f, .94f, .94f, .42f, .1f, .06f }, new[] { .89f, .47f, .28f, .14f, .14f, .1f, .47f, .89f },
            new[] { .05f, .06f, .23f, .46f, .46f, .29f, .07f, .07f }, new[] { .27f, .13f, 0, 0, 0, 0, .13f, .27f }
        };
        static readonly float[] SpringAt = { 0, .08f, .18f, .28f, .35f, .48f, .62f, .76f, 1 }, SpringV = { 0, .32f, .82f, 1.09f, 1.13f, 1.05f, .985f, .996f, 1 };   // past the goal once, then back

        static float Clamp01(float v) { return v < 0 ? 0 : v > 1 ? 1 : v; }
        static float Between(float[] at, float[] v, float x)
        {
            if (x <= at[0]) return v[0];
            for (int i = 1; i < at.Length; i++) if (x < at[i]) return v[i - 1] + (v[i] - v[i - 1]) * (x - at[i - 1]) / (at[i] - at[i - 1]);
            return v[v.Length - 1];
        }
        static Rgba Over(Rgba t, Rgba u)            // t on top of u, colors not multiplied by their opacity
        {
            float a = t.A + u.A * (1 - t.A);
            if (a <= 0) return new Rgba();
            float k = t.A / a;
            return new Rgba(u.R + (t.R - u.R) * k, u.G + (t.G - u.G) * k, u.B + (t.B - u.B) * k, a);
        }
        static float Ease(float x)                  // CSS "ease"
        {
            if (x <= 0) return 0;
            if (x >= 1) return 1;
            float t = x;
            for (int i = 0; i < 8; i++)             // where the curve is at time x
            {
                float f = 3 * .25f * t * (1 - t) * (1 - t) + 3 * .25f * t * t * (1 - t) + t * t * t - x;
                float d = .75f * (1 - t) * (1 - t) + 3 * t * t * .75f;
                t -= f / Math.Max(d, 1e-3f);
            }
            return 3 * .1f * t * (1 - t) * (1 - t) + 3 * t * t * (1 - t) + t * t * t;
        }
        // How dark a round, soft shadow is: distance out from the edge, sigma.
        static float Soft(float d, float sigma) { float x = d / sigma; return x > 6 ? 0 : x < -6 ? 1 : 1 / (1 + (float)Math.Exp(1.5976f * x + .07056f * x * x * x)); }

        static float Line(float x, float y, float ax, float ay, float bx, float by)
        {
            float px = x - ax, py = y - ay, dx = bx - ax, dy = by - ay, t = Clamp01((px * dx + py * dy) / (dx * dx + dy * dy));
            return (float)Math.Sqrt((px - dx * t) * (px - dx * t) + (py - dy * t) * (py - dy * t));
        }
        static float Shape(float x, float y, float[] p)       // signed distance to a polygon, negative inside
        {
            float d = 1e9f; bool inside = false;
            int n = p.Length / 2;
            for (int i = 0, j = n - 1; i < n; j = i++)
            {
                float ax = p[i * 2], ay = p[i * 2 + 1], bx = p[j * 2], by = p[j * 2 + 1];
                d = Math.Min(d, Line(x, y, ax, ay, bx, by));
                if ((ay > y) != (by > y) && x < (bx - ax) * (y - ay) / (by - ay) + ax) inside = !inside;
            }
            return inside ? -d : d;
        }
        static readonly float[] InArrow = { 8.15f, 4.25f, 4.25f, 8.15f, 4.25f, 4.75f, 4.288f, 4.559f, 4.396f, 4.396f, 4.559f, 4.288f, 4.75f, 4.25f };
        static readonly float[] OutArrow = { 6.25f, 6.25f, 3.1f, 6.25f, 6.25f, 3.1f };

        // Distance to the symbol. kind 0 cross, 1 minus, 2 full screen, 3 leave full screen, 4 plus, 5 dot
        static float Symbol(int kind, float x, float y)
        {
            switch (kind)
            {
                case 0: return Math.Min(Line(x, y, 4.45f, 4.45f, 9.55f, 9.55f), Line(x, y, 9.55f, 4.45f, 4.45f, 9.55f)) - 1;
                case 1: return Line(x, y, 4, 7, 10, 7) - 1;
                case 2: return Math.Min(Shape(x, y, InArrow), Shape(14 - x, 14 - y, InArrow)) - .25f;
                case 3: return Math.Min(Shape(x, y, OutArrow), Shape(14 - x, 14 - y, OutArrow)) - .25f;
                case 4: return Math.Min(Line(x, y, 4, 7, 10, 7), Line(x, y, 7, 4, 7, 10)) - 1;
                default: return (float)Math.Sqrt((x - 7) * (x - 7) + (y - 7) * (y - 7)) - 2;
            }
        }

        // One pixel of a button, gray (off) or in color.
        static Rgba Pixel(Theme c, int theme, bool off, float ux, float uy, float r, float n, float disc, float ring, float flash, float shine, float sign, int mark, bool dot)
        {
            bool Dark = theme == 1;
            var o = new Rgba();
            if (disc < 1 && !off)                                                 // the faint glow around it
            {
                float a = Dark ? .22f * Soft(r - 7, .25f) : .2f * Soft(r - 7, .3f);
                if (!Dark) { float q = (float)Math.Sqrt(ux * ux + (uy - .8f) * (uy - .8f)); a = 1 - (1 - a) * (1 - .1f * Soft(q - 7, 1.1f)); }
                o = new Rgba(c.Halo, a * (1 - disc));
            }
            if (disc > 0)
            {
                float v = (uy + 7) / 14;
                Rgba f;
                if (off) f = Dark ? new Rgba(1, 1, 1, Between(BodyAt, OffDark, v)) : new Rgba(0x0a0a18, Between(BodyAt, OffLight, v));
                else
                {
                    int i = 0;
                    while (i < 3 && v > BodyAt[i + 1]) i++;
                    Rgba s = new Rgba(c.Body[i], 1), e = new Rgba(c.Body[i + 1], 1);
                    float t = Clamp01((v - BodyAt[i]) / (BodyAt[i + 1] - BodyAt[i]));
                    f = new Rgba(s.R + (e.R - s.R) * t, s.G + (e.G - s.G) * t, s.B + (e.B - s.B) * t, 1);
                }
                float gy = uy - (Dark ? 3.5f : 4.2f), glow = Clamp01(1 - (float)Math.Sqrt(ux * ux + gy * gy) / (Dark ? 4.6f : 5.6f));
                if (!off) f = Over(new Rgba(c.Glow, c.GlowA * glow), f);
                else if (!Dark) f = Over(new Rgba(1, 1, 1, .2f * glow), f);
                float edge = Clamp01((r - ring) * n + .5f) * Between(EdgeAt, EdgeV[theme + (off ? 2 : 0)], v);
                f = Over(new Rgba(off ? (Dark ? 0xffffff : 0x595958) : c.Edge, edge), f);
                if (flash > 0) f = Over(new Rgba(1, 1, 1, flash), f);
                f.R = Math.Min(1f, f.R * shine); f.G = Math.Min(1f, f.G * shine); f.B = Math.Min(1f, f.B * shine);
                if (sign > 0 || dot && !off)
                {
                    float q = Clamp01(.5f - Symbol(sign > 0 ? mark : 5, ux + 7, uy + 7) * n) * (sign > 0 ? sign : 1);
                    if (q > 0) f = Over(new Rgba(c.Sign, q), f);
                }
                f.A *= disc;
                // The glow and the button share the pixels at the edge, side by side.
                float a = f.A + o.A;
                if (a > 0) o = new Rgba((f.R * f.A + o.R * o.A) / a, (f.G * f.A + o.G * o.A) / a, (f.B * f.A + o.B * o.A) / a, Math.Min(1f, a));
            }
            return o;
        }

        // The row as w x h pixels of premultiplied BGRA, its top left corner at (left, top) pixels. scale: pixels per point.
        // Pass an array of the right size to use it again.
        public byte[] Render(int w, int h, float scale, float left, float top, byte[] into = null)
        {
            if (w < 1 || h < 1 || !(scale > 0)) return null;
            byte[] dst = into != null && into.Length == w * h * 4 ? into : new byte[checked(w * h * 4)];
            Array.Clear(dst, 0, dst.Length);
            int theme = Dark ? 1 : 0;
            // A held button lies on top of its neighbors, so it is drawn last.
            for (int turn = 0; turn < 3; turn++)
            {
                int slot = held < 0 ? turn : (Place(held) + 1 + turn) % 3, k = KindAt(slot);
                var b = beads[k]; var c = Themes[theme * 3 + k];
                float wake = Disabled[k] ? 0 : Active || Hovered ? 1 : b.Wake.Value;       // 0 gray, 1 in color
                float lit = b.Lit.Value, sign = b.Sign.Value, shine = 1 + lit * (Dark ? .34f : .1f), flash = lit * (Dark ? .03f : .2f);
                int mark = k == 2 ? (FullScreen ? 3 : GreenZooms != Option ? 4 : 2) : k;
                bool dot = k == 0 && Edited && !Hovered;
                Pose p = b.Now;
                float det = p.A * p.D - p.B * p.B, ia = p.D / det, ib = -p.B / det, id = p.A / det;
                float cx = (float)Math.Floor(slot * Pitch * scale + .5f) / scale + 7 + p.X, cy = 7 + p.Y;       // points. At rest a button starts on a whole pixel
                float ring = 7 - (Dark ? .82f : .63f);
                int x0 = Math.Max(0, (int)Math.Floor((cx - 13) * scale + left)), x1 = Math.Min(w, (int)Math.Ceiling((cx + 13) * scale + left));
                int y0 = Math.Max(0, (int)Math.Floor((cy - 13) * scale + top)), y1 = Math.Min(h, (int)Math.Ceiling((cy + 13) * scale + top));
                for (int y = y0; y < y1; y++) for (int x = x0; x < x1; x++)
                {
                    float px = (x + .5f - left) / scale - cx, py = (y + .5f - top) / scale - cy;
                    float ux = ia * px + ib * py, uy = ib * px + id * py, r = (float)Math.Sqrt(ux * ux + uy * uy);
                    // How many pixels one point is, straight out from the middle: a stretched button is not the same everywhere.
                    float n = scale;
                    if (r > 1e-3f) { float gx = (ia * ux + ib * uy) / r, gy = (ib * ux + id * uy) / r; n = scale / (float)Math.Sqrt(gx * gx + gy * gy); }
                    float disc = Clamp01((7 - r) * n + .5f);
                    Rgba o;
                    if (wake <= 0 || wake >= 1) o = Pixel(c, theme, wake <= 0, ux, uy, r, n, disc, ring, flash, shine, sign, mark, dot);
                    else
                    {
                        Rgba g = Pixel(c, theme, true, ux, uy, r, n, disc, ring, flash, shine, sign, mark, dot), q = Pixel(c, theme, false, ux, uy, r, n, disc, ring, flash, shine, sign, mark, dot);
                        float a = g.A + (q.A - g.A) * wake, u = a <= 0 ? 0 : q.A * wake / a;
                        o = new Rgba(g.R + (q.R - g.R) * u, g.G + (q.G - g.G) * u, g.B + (q.B - g.B) * u, a);
                    }
                    if (o.A <= 0) continue;
                    int d = (y * w + x) * 4;
                    float keep = 1 - o.A;
                    dst[d] = (byte)(o.B * o.A * 255 + dst[d] * keep + .5f); dst[d + 1] = (byte)(o.G * o.A * 255 + dst[d + 1] * keep + .5f);
                    dst[d + 2] = (byte)(o.R * o.A * 255 + dst[d + 2] * keep + .5f); dst[d + 3] = (byte)(o.A * 255 + dst[d + 3] * keep + .5f);
                }
            }
            return dst;
        }
    }
}
