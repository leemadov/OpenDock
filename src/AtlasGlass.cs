// Atlas Glass for C# apps: liquid glass from a picture of what lies behind it. One file, no dependencies.
//
//     byte[] glass = Atlas.LiquidGlass.Render(shot, shotWidth, shotHeight, x, y, w, h, outWidth, outHeight,
//                                             new Atlas.GlassPane { Radius = 20, Scale = 1.5, Dark = true });
//
// In: BGRA or BGRX pixels, top row first. Out: premultiplied BGRA (WPF: PixelFormats.Pbgra32).
// If atlas_glass_c.dll lies next to the app it does the work, two to four times quicker. Without it this file does, with the same picture.
// Written for the C# compiler that ships with Windows (.NET Framework 4.8, C# 5), without "unsafe".
//
// The drawing here is src/atlas_glass_pixels.cpp in C#. Change both together: tests/ compares them pixel by pixel.
using System;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace Atlas
{
    public enum GlassLook
    {
        Regular = 0,         // bars, buttons, menus
        Clear = 1,           // more of the page comes through. For large panels
        Lens = 2,            // a magnifier without frost
        ControlCenter = 3,   // for glass over a picture: more color, the same in light and dark
        Gray = 4             // like Regular, but still visible on a white page
    }

    // The material's numbers. Start from GlassStyle.Of(look), change what you like, and set GlassPane.Style. Lengths are points.
    [StructLayout(LayoutKind.Sequential)]
    public struct GlassStyle
    {
        public float Blur, Softness, BendDepth, BendAmount, BendCurve;           // BendAmount and BendCurve are not used here
        public float Gain, Lift, DarkGain, DarkLift, Saturation, DarkSaturation; // color * gain + lift
        public float Rim, DarkRim, RimWidth;                                     // strength of the edge light
        public float Shadow, ShadowBlur, Magnify, Fringe;
        public float Pull, Flow, FlowEdge;                                       // Pull: the soft curve, used when Turn is 0
        public float Turn, Reach, Most, Angle;                                   // how far the page moves at the edge, and where the light comes from
        public float LineWidth, LineCore, LineFall, LineSoft, LineLength, LineFocus, LineFar, LineStep;
        public float Outline;

        public static GlassStyle Of(GlassLook look)
        {
            var s = new GlassStyle
            {
                Blur = 3, Softness = .6f, BendDepth = 19, BendAmount = 20.9f, BendCurve = 1.6f,
                Gain = .60f, Lift = .39f, DarkGain = .45f, DarkLift = .085f, Saturation = 1, DarkSaturation = 1.35f,
                Rim = .44f, DarkRim = .44f, RimWidth = .95f, Shadow = .18f, ShadowBlur = 8.5f, Magnify = 1,
                Turn = 42, Reach = .42f, Most = .75f, Angle = 90,
                LineWidth = 1, LineCore = .47f, LineFall = .25f, LineSoft = .53f, LineLength = 1.65f, LineFocus = 2.6f, LineFar = .88f, LineStep = .5f
            };
            switch (look)
            {
                case GlassLook.Gray: s.Gain = .526f; s.Lift = .372f; break;
                case GlassLook.Clear:
                    s.Gain = s.DarkGain = .95f; s.Lift = s.DarkLift = .09f; s.Saturation = s.DarkSaturation = 1.05f;
                    s.Shadow = .10f; s.Turn = 36; s.BendDepth = 32; break;
                case GlassLook.ControlCenter:
                    s.Gain = s.DarkGain = .67f; s.Lift = s.DarkLift = .133f; s.Saturation = s.DarkSaturation = 1.82f;
                    s.Shadow = .03f; s.ShadowBlur = 5; s.Outline = .5f; break;
                case GlassLook.Lens:
                    s.Blur = 0; s.BendDepth = 34; s.BendAmount = 17.5f; s.BendCurve = 0; s.Pull = .3f; s.FlowEdge = .04f; s.Turn = s.Reach = s.Most = 0; s.Angle = 135;
                    s.Gain = s.DarkGain = 1; s.Lift = s.DarkLift = .02f; s.Saturation = s.DarkSaturation = 1; s.Rim = s.DarkRim = .45f;
                    s.Shadow = .22f; s.ShadowBlur = 7; s.Magnify = 1.08f;
                    s.LineWidth = s.LineCore = s.LineFall = s.LineSoft = s.LineLength = s.LineFocus = s.LineFar = s.LineStep = 0; break;
            }
            return s;
        }
    }

    public sealed class GlassPane
    {
        public GlassLook Look = GlassLook.Regular;
        public bool Dark;
        public double Scale = 1;            // output pixels per point: 1.5 on a display at 150 %
        public double Radius = -1;          // corner radius in points. Negative: a capsule
        public int Pad;                     // empty pixels to leave around the glass, for its shadow. 0: no shadow. 2 * ShadowBlur * Scale shows all of it
        public double Blurred;              // if the picture is already blurred: how much, as a Gaussian sigma in points
        public float TintRed, TintGreen, TintBlue, TintStrength;     // 0..1
        public GlassStyle? Style;           // instead of the look's own numbers
    }

    public static class LiquidGlass
    {
        // Set to false to always use the C# code below.
        public static bool UseDll = true;
        static volatile bool missing;

        // x, y, w, h: the part of the picture behind the glass, in its pixels. It may be smaller than the output (a quarter-size capture).
        // The result is outW x outH pixels, Pad included. Null when the numbers make no sense.
        public static byte[] Render(byte[] src, int srcW, int srcH, double x, double y, double w, double h, int outW, int outH, GlassPane pane)
        {
            if (src == null || pane == null || srcW < 1 || srcH < 1 || (long)srcW * srcH * 4 > src.Length || outW < 1 || outH < 1 || pane.Pad < 0) return null;
            int W = outW - 2 * pane.Pad, H = outH - 2 * pane.Pad;
            if (W < 1 || H < 1 || W > 16384 || H > 16384 || !(w > 0) || !(h > 0) || w > 1e6 || h > 1e6 || !(Math.Abs(x) < 1e7) || !(Math.Abs(y) < 1e7) || !(pane.Scale > 0)) return null;
            var style = pane.Style ?? GlassStyle.Of(pane.Look);
            if (style.Turn <= 0 && style.Pull <= 0) return null;
            var dst = new byte[checked(outW * outH * 4)];
            if (UseDll && !missing && Native(src, srcW, srcH, x, y, w, h, dst, outW, outH, pane, style)) return dst;
            new Work { src = src, srcW = srcW, srcH = srcH, gx = (float)x, gy = (float)y, gw = (float)w, gh = (float)h, dst = dst, dstW = outW, dstH = outH, pad = pane.Pad, s = (float)pane.Scale,
                radius = (float)pane.Radius, blurred = (float)pane.Blurred, dark = pane.Dark, st = style, tint = new[] { (double)pane.TintBlue, pane.TintGreen, pane.TintRed, pane.TintStrength } }.Run();
            return dst;
        }

        // ---- The DLL -----------------------------------------------------------------------------------------------

        [StructLayout(LayoutKind.Sequential)]
        struct PixelGlass
        {
            public IntPtr Src; public int SrcW, SrcH, SrcStride; public float X, Y, W, H;
            public IntPtr Dst; public int DstW, DstH, DstStride, Pad; public float Scale, Radius; public int Variant, Dark;
            public float TintR, TintG, TintB, TintA, Blurred; public IntPtr Style;
        }

        [DllImport("atlas_glass_c", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.ApplicationDirectory)]
        static extern int atlas_glass_render_pixels(ref PixelGlass g);

        static bool Native(byte[] src, int srcW, int srcH, double x, double y, double w, double h, byte[] dst, int outW, int outH, GlassPane p, GlassStyle style)
        {
            GCHandle a = GCHandle.Alloc(src, GCHandleType.Pinned), b = GCHandle.Alloc(dst, GCHandleType.Pinned), c = GCHandle.Alloc(style, GCHandleType.Pinned);
            try
            {
                var g = new PixelGlass
                {
                    Src = a.AddrOfPinnedObject(), SrcW = srcW, SrcH = srcH, SrcStride = srcW * 4, X = (float)x, Y = (float)y, W = (float)w, H = (float)h,
                    Dst = b.AddrOfPinnedObject(), DstW = outW, DstH = outH, DstStride = outW * 4, Pad = p.Pad, Scale = (float)p.Scale, Radius = (float)p.Radius,
                    Variant = (int)p.Look, Dark = p.Dark ? 1 : 0, TintR = p.TintRed, TintG = p.TintGreen, TintB = p.TintBlue, TintA = p.TintStrength,
                    Blurred = (float)p.Blurred, Style = c.AddrOfPinnedObject()
                };
                return atlas_glass_render_pixels(ref g) != 0;
            }
            catch (DllNotFoundException) { missing = true; return false; }
            catch (BadImageFormatException) { missing = true; return false; }          // a 32-bit app with the 64-bit file, say
            catch (EntryPointNotFoundException) { missing = true; return false; }      // an older one
            finally { a.Free(); b.Free(); c.Free(); }
        }

        // ---- The same in C# ----------------------------------------------------------------------------------------

        static double Clamp(double v, double a, double b) { return v < a ? a : v > b ? b : v; }
        static byte ByteOf(float v) { return (byte)(int)((v < 0 ? 0 : v > 255 ? 255 : v) + .5f); }

        // Rows (or columns) in a few parts at once. Small pieces are not worth it.
        static void Parts(int n, long pixels, Action<int, int> run)
        {
            int parts = pixels < 24000 ? 1 : Math.Min(Environment.ProcessorCount, Math.Min(8, Math.Max(1, n / 8)));
            if (parts < 2) { run(0, n); return; }
            Parallel.For(0, parts, i => run((int)((long)n * i / parts), (int)((long)n * (i + 1) / parts)));
        }

        // A box with soft ends. Three in a row are as good as a Gaussian, at any size.
        static void BoxFor(double sigma, out int r, out float mid, out float end)
        {
            double v = sigma * sigma / 3;
            r = (int)Math.Floor((Math.Sqrt(12 * v + 1) - 1) / 2);
            double a = (2 * r + 1) * (r * (r + 1) - 3 * v) / (6 * (v - (r + 1.0) * (r + 1.0)));
            mid = (float)(1 / (2 * r + 1 + 2 * a));
            end = (float)(a * mid);
        }

        static void BlurRows(ushort[] a, ushort[] o, int w, int from, int to, int r, float mid, float end)
        {
            for (int y = from; y < to; y++)
            {
                int at = y * w * 4;
                for (int c = 0; c < 3; c++)
                {
                    int first = at + c, last = at + (w - 1) * 4 + c, s = 0;
                    for (int i = -r; i <= r; i++) s += a[at + Math.Max(0, Math.Min(w - 1, i)) * 4 + c];
                    for (int x = 0, p = first; x < w; x++, p += 4)
                    {
                        int lo = x - r - 1 > 0 ? a[p - (r + 1) * 4] : a[first], hi = x + r + 1 < w ? a[p + (r + 1) * 4] : a[last];
                        o[p] = (ushort)(int)((float)((float)((float)(s * mid) + (float)((lo + hi) * end)) + .5f));
                        s += hi - (x - r > 0 ? a[p - r * 4] : a[first]);
                    }
                }
            }
        }

        static void BlurColumns(ushort[] a, ushort[] o, int w, int h, int from, int to, int r, float mid, float end)
        {
            int n = w * 4; from *= 4; to *= 4;
            var s = new int[to - from];
            for (int i = -r; i <= r; i++) { int p = Math.Max(0, Math.Min(h - 1, i)) * n + from; for (int x = 0; x < s.Length; x++) s[x] += a[p + x]; }
            for (int y = 0; y < h; y++)
            {
                int lo = Math.Max(0, y - r - 1) * n + from, hi = Math.Min(h - 1, y + r + 1) * n + from, old = Math.Max(0, y - r) * n + from, q = y * n + from;
                for (int x = 0; x < s.Length; x++)
                {
                    int u = a[hi + x];
                    o[q + x] = (ushort)(int)((float)((float)((float)(s[x] * mid) + (float)((a[lo + x] + u) * end)) + .5f));
                    s[x] += u - a[old + x];
                }
            }
        }

        static void Blur(ushort[] a, int w, int h, double sx, double sy)
        {
            if (sx < .15 && sy < .15) return;
            var t = new ushort[a.Length];
            int rx, ry; float mx, ex, my, ey;
            BoxFor(Math.Max(sx, .01), out rx, out mx, out ex); BoxFor(Math.Max(sy, .01), out ry, out my, out ey);
            long n = (long)w * h;
            for (int i = 0; i < 3; i++)
            {
                Parts(h, n, (from, to) => BlurRows(a, t, w, from, to, rx, mx, ex));
                Parts(w, n, (from, to) => BlurColumns(t, a, w, h, from, to, ry, my, ey));
            }
        }

        sealed class Work
        {
            public byte[] src, dst; public int srcW, srcH, dstW, dstH, pad;
            public float gx, gy, gw, gh, radius, blurred, s; public bool dark; public GlassStyle st; public double[] tint;
            double r, depth, amount, lit0, lit1;

            // Distance in from the edge and the outward direction, corner at the top left.
            static void Corner(double x, double y, double r, out double d, out double dx, out double dy)
            {
                double qx = r - x, qy = r - y;
                if (qx <= 0 || qy <= 0)
                {
                    if (qx > qy) { d = r - qx; dx = -1; dy = 0; } else { d = r - qy; dx = 0; dy = -1; }
                    return;
                }
                double l = Math.Max(Math.Sqrt(qx * qx + qy * qy), 1e-4);
                d = r - l; dx = -qx / l; dy = -qy / l;
            }

            // How far the view moves toward the inside, points.
            double Shift(double d) { double t = Clamp(1 - d / depth, 0, 1); return amount * t * t; }

            // Edge light, 0..1. dx, dy is the outward direction.
            float Light(double d, double dx, double dy)
            {
                double lit = dx * lit0 + dy * lit1, a = Math.Abs(lit), at = Math.Max(d, 0.0);
                if (st.LineWidth <= 0)
                {
                    double side = .14 + .86 * Math.Pow(a, 1.2) * (lit > 0 ? .78 : 1);
                    return (float)(side * Math.Exp(-(at / st.RimWidth) * (at / st.RimWidth)));
                }
                if (a < 1e-3) return 0;
                double f = Math.Pow(a, st.LineFocus), a2 = a * a, a4 = a2 * a2, from = st.LineStep * (1 - a4 * a4);
                double line = Clamp((st.LineWidth + from - at) * s + .5, 0, 1) * Clamp((at - from) * s + .5, 0, 1) * (1 - st.LineFall * at) * st.LineCore;
                return (float)(Clamp(f * (line + st.LineSoft * Math.Exp(-at / st.LineLength)), 0, 1) * (lit > 0 ? 1 : st.LineFar));
            }

            public void Run()
            {
                int W = dstW - 2 * pad, H = dstH - 2 * pad;
                double s = this.s, kx = gw / W, ky = gh / H, thin = Math.Min(W, H) / s;
                r = radius < 0 ? thin / 2 : Math.Min(radius, thin / 2);
                if (st.Turn > 0)
                {
                    depth = Math.Max(Math.Min(st.BendDepth, st.Reach * thin), .5);
                    amount = Math.Min(st.Turn, st.Most * thin);
                }
                else                                      // a big panel bends over a wider edge and stretches less
                {
                    double b = Clamp((thin - 56) / 114, 0, 1); b = b * b * (3 - 2 * b);
                    depth = Math.Max(Math.Min(st.BendDepth * (1 + .9 * b), thin / 2), .5);
                    amount = Clamp(st.Pull * (1 - .35 * b), 0, .47) * depth;
                }
                double angle = st.Angle * Math.PI / 180;
                lit0 = Math.Cos(angle); lit1 = -Math.Sin(angle);
                if (Math.Abs(lit0) < 1e-6) lit0 = 0;

                // Frost: most of it before the bend, the rest after, where it rounds off the turned lines.
                double all = st.Blur * Clamp(Math.Sqrt(thin / 80), 1, 3), rest = Math.Max(all * st.Softness, .8 / s);
                double first = Math.Sqrt(Math.Max(all * all - rest * rest - (double)blurred * blurred, 0.0));

                // 1. The part of the picture that is needed, frosted at its own size. Colors are 0..16320 inside: 8 bits and 6 more.
                double fx = first * s * kx, fy = first * s * ky;
                int mx = (int)Math.Ceiling(3 * fx) + 2, my = (int)Math.Ceiling(3 * fy) + 2;
                int x0 = (int)Clamp(Math.Floor(gx) - mx, 0, srcW - 1), x1 = (int)Clamp(Math.Ceiling(gx + gw) + mx, x0 + 1, srcW);
                int y0 = (int)Clamp(Math.Floor(gy) - my, 0, srcH - 1), y1 = (int)Clamp(Math.Ceiling(gy + gh) + my, y0 + 1, srcH);
                int aw = x1 - x0, ah = y1 - y0;
                var a = new ushort[aw * ah * 4];
                for (int y = 0; y < ah; y++)
                    for (int i = 0, p = ((y + y0) * srcW + x0) * 4, q0 = y * aw * 4; i < aw * 4; i++) a[q0 + i] = (ushort)(src[p + i] << 6);
                Blur(a, aw, ah, fx, fy);

                // 2. How each pixel bends and shines. Edges are the same all along, so only one corner is worked out in full.
                int hx = (W + 1) / 2, hy = (H + 1) / 2;
                int q = (int)Math.Ceiling((Math.Max(Math.Max(r, depth), st.LineWidth > 0 ? 6.0 * st.LineLength : 3.0 * st.RimWidth) + 1) * s), qx = Math.Min(q, hx), qy = Math.Min(q, hy);
                float[] ox = new float[qx * qy], oy = new float[qx * qy], cover = new float[qx * qy], light = new float[qx * qy * 4];       // light: tl, tr, br, bl
                for (int j = 0; j < qy; j++) for (int i = 0; i < qx; i++)
                {
                    int e = j * qx + i;
                    double X = (i + .5) / s, Y = (j + .5) / s, d, dx, dy, bd, bx, by;
                    Corner(X, Y, r, out d, out dx, out dy);
                    Corner(X, Y, Math.Max(r, depth), out bd, out bx, out by);     // a bend deeper than the corner follows a rounder corner
                    double m = Shift(bd) * s;
                    ox[e] = (float)(-bx * m); oy[e] = (float)(-by * m);
                    cover[e] = (float)Clamp(d * s + .5, 0, 1);
                    light[e * 4] = Light(d, dx, dy); light[e * 4 + 1] = Light(d, -dx, dy); light[e * 4 + 2] = Light(d, -dx, -dy); light[e * 4 + 3] = Light(d, dx, -dy);
                }
                int n = Math.Max(qx, qy);
                float[] move = new float[n], side = new float[n * 4];               // side: top, right, bottom, left
                for (int i = 0; i < n; i++)
                {
                    double d = (i + .5) / s;
                    move[i] = (float)(Shift(d) * s);
                    side[i * 4] = Light(d, 0, -1); side[i * 4 + 1] = Light(d, 1, 0); side[i * 4 + 2] = Light(d, 0, 1); side[i * 4 + 3] = Light(d, -1, 0);
                }
                float zoom = (float)(1 - 1 / Math.Max(.1, st.Magnify));

                // 3. The view through the bend.
                var v = new ushort[W * H * 4];
                bool exact = zoom == 0 && kx == 1 && ky == 1 && gx == Math.Floor(gx) && gy == Math.Floor(gy) && gx >= x0 && gy >= y0 && gx + W <= x1 && gy + H <= y1;
                Parts(H, (long)W * H, (from, to) =>
                {
                    for (int j = from; j < to; j++)
                    {
                        int v0 = Math.Min(j, H - 1 - j), o = j * W * 4;
                        bool low = j > H - 1 - j, inY = v0 < qy;
                        float zy = -(j + .5f - H * .5f) * zoom, rowMove = inY ? (low ? -move[v0] : move[v0]) : 0;
                        for (int i = 0; i < W; i++, o += 4)
                        {
                            int u0 = Math.Min(i, W - 1 - i);
                            bool right = i > W - 1 - i;
                            float mxx = 0, myy = 0;
                            if (u0 < qx)
                            {
                                if (inY) { int e = v0 * qx + u0; mxx = right ? -ox[e] : ox[e]; myy = low ? -oy[e] : oy[e]; }
                                else mxx = right ? -move[u0] : move[u0];
                            }
                            else if (inY) myy = rowMove;
                            if (exact && u0 >= qx && myy == 0)                      // the flat middle of this row, all at once
                            {
                                int flat = W - 2 * qx;
                                Array.Copy(a, ((j + (int)gy - y0) * aw + i + (int)gx - x0) * 4, v, o, flat * 4);
                                i += flat - 1; o += (flat - 1) * 4;
                                continue;
                            }
                            double px = (i + .5 + (float)(mxx - (float)((float)(i + .5f - W * .5f) * zoom))) * kx + gx - x0 - .5, py = (j + .5 + (float)(myy + zy)) * ky + gy - y0 - .5;
                            int X = (int)(Clamp(px, 0, aw - 1) * 256 + .5), Y = (int)(Clamp(py, 0, ah - 1) * 256 + .5);
                            int ix = X >> 8, iy = Y >> 8, wx = X & 255, wy = Y & 255;
                            int p = (iy * aw + ix) * 4, rt = ix + 1 < aw ? 4 : 0, down = iy + 1 < ah ? aw * 4 : 0;
                            for (int c = 0; c < 3; c++, p++)
                            {
                                int t = a[p] * (256 - wx) + a[p + rt] * wx, b = a[p + down] * (256 - wx) + a[p + rt + down] * wx;
                                v[o + c] = (ushort)((t * (256 - wy) + b * wy + 32768) >> 16);
                            }
                        }
                    }
                });
                double after = Math.Sqrt(Math.Max(rest * rest * s * s - .17, 0.0));     // reading between two pixels blurs a little by itself
                Blur(v, W, H, after, after);

                // 4. Color, tint and light.
                double gain = dark ? st.DarkGain : st.Gain, lift = dark ? st.DarkLift : st.Lift, sat = dark ? st.DarkSaturation : st.Saturation, ta = Clamp(tint[3], 0, 1);
                double[] L = { .0722, .7152, .2126 }, y4 = new double[4];
                var tone = new double[3, 4]; var f = new float[12];
                for (int c = 0; c < 3; c++)
                {
                    for (int j = 0; j < 3; j++) tone[c, j] = gain * (L[j] * (1 - sat) + (j == c ? sat : 0));
                    tone[c, 3] = lift;
                    for (int j = 0; j < 4; j++) y4[j] += L[c] * tone[c, j];
                }
                for (int c = 0; c < 3; c++) for (int j = 0; j < 4; j++)
                    f[c * 4 + j] = (float)((tone[c, j] * (1 - ta) + ta * tint[c] * (.5 * y4[j] + (j == 3 ? .72 : 0))) * (j == 3 ? 255 : 1 / 64.0));
                float rim = (float)((dark ? st.DarkRim : st.Rim) * 255.0);
                Parts(H, (long)W * H, (from, to) =>
                {
                    float f0 = f[0], f1 = f[1], f2 = f[2], f3 = f[3], f4 = f[4], f5 = f[5], f6 = f[6], f7 = f[7], f8 = f[8], f9 = f[9], f10 = f[10], f11 = f[11];
                    for (int j = from; j < to; j++)
                    {
                        int v0 = Math.Min(j, H - 1 - j), p = j * W * 4, o = ((j + pad) * dstW + pad) * 4;
                        bool low = j > H - 1 - j, inY = v0 < qy;
                        float rowLight = inY ? side[v0 * 4 + (low ? 2 : 0)] * rim : 0;
                        for (int i = 0; i < W; i++, p += 4, o += 4)
                        {
                            int u0 = Math.Min(i, W - 1 - i);
                            float add = rowLight, cov = 1;
                            if (u0 < qx)
                            {
                                bool right = i > W - 1 - i;
                                if (inY) { int e = v0 * qx + u0; add = light[e * 4 + (low ? (right ? 2 : 3) : (right ? 1 : 0))] * rim; cov = cover[e]; }
                                else add = side[u0 * 4 + (right ? 1 : 3)] * rim;
                            }
                            float b = v[p], g = v[p + 1], rd = v[p + 2];
                            dst[o] = Out(b * f0 + g * f1 + rd * f2 + f3, add, cov);
                            dst[o + 1] = Out(b * f4 + g * f5 + rd * f6 + f7, add, cov);
                            dst[o + 2] = Out(b * f8 + g * f9 + rd * f10 + f11, add, cov);
                            dst[o + 3] = ByteOf(255 * cov);
                        }
                    }
                });

                // 5. Shadow and outline, in the empty border and under the soft edge of the corners.
                if (pad == 0) return;
                double sg = Math.Max(st.ShadowBlur, .5);
                for (int j = 0; j < dstH; j++)
                {
                    int J = j - pad, v0 = Math.Min(J, H - 1 - J), o = j * dstW * 4;
                    for (int i = 0; i < dstW; i++, o += 4)
                    {
                        int I = i - pad, u0 = Math.Min(I, W - 1 - I);
                        if (u0 >= 0 && v0 >= 0)                                      // inside: only the soft edge of the corners is left to do
                        {
                            int next = v0 >= qy ? W : u0 >= qx ? W - qx : I;
                            if (next == I && cover[v0 * qx + u0] >= 1) next++;
                            if (next > I) { i += next - I - 1; o += (next - I - 1) * 4; continue; }
                        }
                        double d, dx, dy;
                        Corner((u0 + .5) / s, (v0 + .5) / s, r, out d, out dx, out dy);
                        double away = Math.Max(-d, 0.0) / sg;
                        double sh = st.Shadow * Math.Max(.5 * Math.Exp(-(.717 + .416 * away) * away) - .0107, 0.0);
                        if (st.Outline > 0) sh = 1 - (1 - sh) * (1 - st.Outline * Clamp((d + .5 * Math.Abs(dx)) * s + .5, 0, 1));
                        dst[o + 3] = ByteOf((float)(dst[o + 3] + (255 - dst[o + 3]) * sh));
                    }
                }
            }

            static byte Out(float t, float add, float cover)
            {
                t = (t < 0 ? 0 : t > 255 ? 255 : t) + add;
                return ByteOf((t > 255 ? 255 : t) * cover);
            }
        }
    }
}
