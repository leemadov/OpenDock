// Atlas for WPF: the window buttons as a control, and glass as a BitmapSource. Needs AtlasGlass.cs and AtlasLights.cs.
//
//     var lights = new Atlas.LightsControl { Dark = true };
//     lights.Clicked += what => { if (what == Atlas.Light.Close) window.Close(); };
//
// Written for the C# compiler that ships with Windows (.NET Framework 4.8, C# 5).
//
// Added for GlassDock: At, LeftOf, LetGo, Near, Signs and Detail, and a set value that didn't change no longer draws the row again.
using System;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Atlas
{
    public static class GlassImage
    {
        // Glass over the part (x, y, w, h) of a BGRA or BGRX picture, as an image of outW x outH pixels. Null when the numbers make no sense.
        // The result is frozen, so this can run on a worker thread.
        public static BitmapSource Render(byte[] picture, int pictureW, int pictureH, double x, double y, double w, double h, int outW, int outH, GlassPane pane)
        {
            byte[] px = LiquidGlass.Render(picture, pictureW, pictureH, x, y, w, h, outW, outH, pane);
            if (px == null) return null;
            var b = BitmapSource.Create(outW, outH, 96, 96, PixelFormats.Pbgra32, null, px, outW * 4);
            b.Freeze();
            return b;
        }

        // A WPF picture as BGRA bytes, for Render.
        public static byte[] Bytes(BitmapSource picture)
        {
            BitmapSource p = picture.Format == PixelFormats.Bgra32 || picture.Format == PixelFormats.Bgr32 ? picture : new FormatConvertedBitmap(picture, PixelFormats.Bgra32, null, 0);
            var px = new byte[p.PixelWidth * p.PixelHeight * 4];
            p.CopyPixels(px, p.PixelWidth * 4, 0);
            return px;
        }
    }

    // Close, minimize and full screen in one row, 60 x 14 at the usual size. The faint glow and a held button reach a few pixels past that.
    public sealed class LightsControl : FrameworkElement
    {
        readonly Lights model = new Lights();
        double size = Lights.Button;
        bool ticking, pressed;
        TimeSpan last;

        public event Action<Light> Clicked;

        public LightsControl()
        {
            SnapsToDevicePixels = true;
            Focusable = false;
            RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);   // (inside a picture that asks for hard pixels, and while it grows)
            Unloaded += delegate { Tick(false); };
            IsVisibleChanged += delegate { if (IsVisible) Wake(); else Tick(false); };
        }

        // Diameter of one button.
        public double Diameter { get { return size; } set { size = Math.Max(4, value); InvalidateMeasure(); InvalidateVisual(); } }
        public bool Dark { get { return model.Dark; } set { if (value == model.Dark) return; model.Dark = value; Wake(); } }
        // False for a window in the background: gray until the pointer comes.
        public bool Active { get { return model.Active; } set { if (value == model.Active) return; model.Active = value; Wake(); } }
        public bool FullScreen { get { return model.FullScreen; } set { if (value == model.FullScreen) return; model.FullScreen = value; Wake(); } }
        // The green button shows a plus and reports Zoom. Alt swaps the two.
        public bool GreenZooms { get { return model.GreenZooms; } set { if (value == model.GreenZooms) return; model.GreenZooms = value; Wake(); } }
        // The dot for unsaved changes.
        public bool Edited { get { return model.Edited; } set { model.Edited = value; Wake(); } }
        public void Disable(Light which, bool off) { if (which >= Light.Close && which <= Light.FullScreen) { model.Disabled[(int)which] = off; Wake(); } }
        // Left to right. On a Mac: Close, Minimize, FullScreen. Where Windows has its own: Minimize, FullScreen, Close.
        public void SetOrder(Light left, Light middle, Light right)
        {
            if ((1 << (int)left | 1 << (int)middle | 1 << (int)right) != 7) throw new ArgumentException("each of the three buttons once");
            model.Order[0] = (int)left; model.Order[1] = (int)middle; model.Order[2] = (int)right; Wake();
        }

        // The symbols show without a pointer (a finger has none).
        public bool Signs { get { return model.Signs; } set { if (value == model.Signs) return; model.Signs = value; Wake(); } }
        // In a gray row, the button at this place (0 to 2, from the left) shows its color.
        public void Near(int place, bool on) { int k = model.Order[place]; if (model.Near[k] == on) return; model.Near[k] = on; Wake(); }
        // Drawn this many times larger than shown: for a row that is scaled up.
        double detail = 1;
        public double Detail { get { return detail; } set { if (value == detail) return; detail = value; InvalidateVisual(); } }
        // Which button lies at a point of this control, and where a button starts.
        public Light At(Point p) { return model.At((float)(p.X / Unit), (float)(p.Y / Unit)); }
        public double LeftOf(Light which) { return Array.IndexOf(model.Order, (int)which) * Lights.Pitch * Unit; }
        // Ends a press without a click.
        public void LetGo() { if (pressed) ReleaseMouseCapture(); }

        double Unit { get { return size / Lights.Button; } }
        protected override Size MeasureOverride(Size available) { return new Size(Lights.Width * Unit, Lights.Button * Unit); }

        // Animations run only while something moves; a still row costs nothing.
        void Wake() { if (IsVisible) { InvalidateVisual(); Tick(true); } }
        void Tick(bool on)
        {
            if (on == ticking) return;
            ticking = on; last = TimeSpan.Zero;
            if (on) CompositionTarget.Rendering += Frame; else CompositionTarget.Rendering -= Frame;
        }
        void Frame(object sender, EventArgs e)
        {
            var now = ((RenderingEventArgs)e).RenderingTime;
            if (now == last) return;                              // WPF may ask twice for one frame
            float dt = last == TimeSpan.Zero ? .016f : (float)(now - last).TotalSeconds;
            last = now;
            model.Calm = !SystemParameters.ClientAreaAnimation;   // "Animation effects" in the Windows settings
            if (model.Update(dt)) InvalidateVisual(); else Tick(false);
        }

        protected override void OnRender(DrawingContext dc)
        {
            double u = Unit, dpi = VisualTreeHelper.GetDpi(this).DpiScaleX, scale = u * dpi * detail;
            // Takes the pointer between the buttons too, so the row has no dead spots.
            dc.DrawRectangle(Brushes.Transparent, null, new Rect(-4.5 * u, -3 * u, (Lights.Width + 9) * u, 20 * u));
            // Start on a whole screen pixel, or the picture is drawn soft.
            double dx = 0, dy = 0;
            var source = PresentationSource.FromVisual(this);
            if (source != null && source.RootVisual != null && source.RootVisual.IsAncestorOf(this))
            {
                var at = TransformToAncestor(source.RootVisual).Transform(new Point(0, 0));
                dx = Math.Round(at.X * dpi) / dpi - at.X; dy = Math.Round(at.Y * dpi) / dpi - at.Y;
            }
            int m = (int)Math.Ceiling(Lights.Margin * scale), w = (int)Math.Ceiling(Lights.Width * scale) + 2 * m, h = (int)Math.Ceiling(Lights.Button * scale) + 2 * m;
            var image = BitmapSource.Create(w, h, 96, 96, PixelFormats.Pbgra32, null, model.Render(w, h, (float)scale, m, m), w * 4);
            image.Freeze();
            double px = dpi * detail;
            dc.DrawImage(image, new Rect(dx - m / px, dy - m / px, w / px, h / px));
        }
        // The picture is wider than the buttons, for their halo: only the buttons and the gaps between them take the pointer.
        protected override HitTestResult HitTestCore(PointHitTestParameters p) { return At(p.HitPoint) == Light.None ? null : new PointHitTestResult(this, p.HitPoint); }
        protected override void OnDpiChanged(DpiScale before, DpiScale now) { base.OnDpiChanged(before, now); InvalidateVisual(); }

        void Pointer(MouseEventArgs e)
        {
            var p = e.GetPosition(this);
            model.Option = (Keyboard.Modifiers & ModifierKeys.Alt) != 0;
            model.Move((float)(p.X / Unit), (float)(p.Y / Unit));
            Wake();
        }
        protected override void OnMouseEnter(MouseEventArgs e) { base.OnMouseEnter(e); Pointer(e); }
        protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); Pointer(e); }
        protected override void OnMouseLeave(MouseEventArgs e) { base.OnMouseLeave(e); if (!pressed) { model.Leave(); Wake(); } }
        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            base.OnMouseLeftButtonDown(e);
            Pointer(e); model.Down();
            pressed = CaptureMouse();
            e.Handled = true;                                     // or the window would start to move
        }
        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
        {
            base.OnMouseLeftButtonUp(e);
            if (!pressed) return;
            pressed = false;
            Pointer(e);
            var what = model.Up();
            ReleaseMouseCapture();
            if (!model.Hovered) model.Leave();
            Wake();
            e.Handled = true;
            if (what != Light.None && Clicked != null) Clicked(what);
        }
        protected override void OnLostMouseCapture(MouseEventArgs e)
        {
            base.OnLostMouseCapture(e);
            if (!pressed) return;                                 // let go in the usual way
            pressed = false; model.Cancel(); model.Leave(); Wake();
        }
    }
}
