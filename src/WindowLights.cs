using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace OpenDock
{
    // The window buttons as GlassDock uses them, on its own windows and over other apps': Atlas Lights (AtlasLights.cs) draws and
    // animates them, this adds what GlassDock does with them. Holding or resting on the green one opens Move & Resize, a finger
    // makes them grow, and in a window in the background they light up one by one as the pointer comes near.
    class WindowLights : Border
    {
        public static bool On = true;   // false: the round beads GlassDock drew before these

        public const double Diameter = 14;   // as on a Mac
        public readonly Atlas.LightsControl Row = new Atlas.LightsControl();
        public event Action<int> Press;      // 0 close, 1 minimize, 2 the green one
        public event Action Tiles, Finger;   // held or rested on green; touched by a finger or pen
        readonly DispatcherTimer hold = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(550) }, rest = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(650) };
        bool onGreen, ready;   // ready: the pointer is over the row, came without a button pressed, and nothing has been pressed yet

        // `order`: left to right, 0 close, 1 minimize, 2 green
        public WindowLights(double diameter, int[] order)
        {
            Child = Row; Row.GreenZooms = true;
            Place(diameter, order);
            Row.Clicked += Click;
            hold.Tick += delegate { hold.Stop(); Row.LetGo(); Open(); };
            rest.Tick += delegate { rest.Stop(); if (onGreen && Mouse.LeftButton != MouseButtonState.Pressed) Open(); };
            Unloaded += delegate { hold.Stop(); rest.Stop(); };
        }

        // Another size or order, for a row that moves to the window's other side.
        public void Place(double diameter, int[] order)
        {
            Row.Diameter = diameter;
            Row.SetOrder((Atlas.Light)order[0], (Atlas.Light)order[1], (Atlas.Light)order[2]);
        }

        void Click(Atlas.Light what) { if (Press != null) Press(what == Atlas.Light.Close ? 0 : what == Atlas.Light.Minimize ? 1 : 2); }
        void Open() { if (Tiles != null) Tiles(); }

        protected override void OnPreviewMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            base.OnPreviewMouseLeftButtonDown(e);
            rest.Stop(); ready = false;
            if (e.StylusDevice != null && Finger != null) Finger();
            if (Row.At(e.GetPosition(Row)) == Atlas.Light.FullScreen) hold.Start();
        }
        protected override void OnPreviewMouseLeftButtonUp(MouseButtonEventArgs e)
        {
            base.OnPreviewMouseLeftButtonUp(e); hold.Stop();
            if (!ready) return;
            // Let go here without a press: while Move & Resize is open, the press closes it and never arrives. It was a click all the same.
            ready = false;
            var what = Row.At(e.GetPosition(Row));
            if (what != Atlas.Light.None) { e.Handled = true; Click(what); }
        }
        protected override void OnMouseEnter(MouseEventArgs e) { base.OnMouseEnter(e); ready = e.LeftButton != MouseButtonState.Pressed; }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (e.LeftButton != MouseButtonState.Pressed) ready = true;
            bool now = Row.At(e.GetPosition(Row)) == Atlas.Light.FullScreen;
            if (now == onGreen) return;
            onGreen = now;
            if (!now) { hold.Stop(); rest.Stop(); }
            else if (e.LeftButton != MouseButtonState.Pressed) rest.Start();
        }
        protected override void OnMouseLeave(MouseEventArgs e) { base.OnMouseLeave(e); onGreen = ready = false; hold.Stop(); rest.Stop(); }

        // Under the green button, in screen pixels: where Move & Resize opens.
        public Point UnderGreen() { return Row.PointToScreen(new Point(Row.LeftOf(Atlas.Light.FullScreen), Row.ActualHeight)); }

        // active: the front window. dark: its title bar. big: grown for a finger, with the symbols showing. lit: how many of the row, from
        // the left, show their color in a window in the background.
        public void Show(bool active, bool dark, bool big, bool filled, int lit)
        {
            Row.Active = active; Row.Dark = dark; Row.Signs = big; Row.Detail = big ? 2 : 1; Row.FullScreen = filled;
            for (int i = 0; i < 3; i++) Row.Near(i, i < lit);
        }
    }
}
