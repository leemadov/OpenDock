using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Threading;

namespace OpenDock
{
    // `checks.exe --gallery`: opens the Control Center, Spotlight and a Finder window for real over whatever is on this screen and
    // saves a picture of the screen after each into bin\qa\gallery (for looking at the glass by eye). Uses the checks' own isolated
    // settings, so nothing of the running GlassDock's is touched; it registers no work-area space.
    static class GalleryChecks
    {
        public static void Run()
        {
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            using (var g = Graphics.FromHwnd(IntPtr.Zero)) App.Dpi = g.DpiX / 96;
            Settings.HideTaskbar = false; Settings.FirstRun = false; Settings.LiveGlass = true;
            Theme.Init(app); Glass.Init(); Icons.Start(); Wallpaper.Load();
            string dir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "qa", "gallery"); Directory.CreateDirectory(dir);
            string fixture = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "qa", "fixture"); Directory.CreateDirectory(Path.Combine(fixture, "Documents"));
            File.WriteAllText(Path.Combine(fixture, "Read me.txt"), "Finder sample.");
            var steps = new System.Collections.Generic.List<Action>();
            SpotlightWindow spot = null; FinderWindow finder = null; var cc = typeof(ControlCenterWindow);
            var bounds = System.Windows.Forms.Screen.PrimaryScreen.Bounds;
            Action<string> shot = name =>
            {
                Glass.Lift(true); System.Threading.Thread.Sleep(400);   // (as when someone takes a screenshot: the glass windows show in it, keeping their last backdrop picture)
                using (var bmp = new Bitmap(bounds.Width, bounds.Height))
                {
                    using (var g = Graphics.FromImage(bmp)) g.CopyFromScreen(bounds.Location, System.Drawing.Point.Empty, bounds.Size);
                    bmp.Save(Path.Combine(dir, name + ".png"));
                }
                Glass.Lift(false);
                Console.WriteLine("gallery: " + name);
            };
            dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application"));
            bool bare = Environment.GetCommandLineArgs().Contains("--bare");   // minimize everything first, so the glass sits over the wallpaper (restored at the end)
            if (bare) steps.Add(() => shell.MinimizeAll());
            steps.Add(() => cc.GetMethod("Toggle", BindingFlags.Public | BindingFlags.Static).Invoke(null, null));
            steps.Add(() => shot("control-center"));
            steps.Add(() => cc.GetMethod("Toggle", BindingFlags.Public | BindingFlags.Static).Invoke(null, null));
            steps.Add(() => { spot = new SpotlightWindow(); App.Spotlight = spot; spot.Open(); });
            steps.Add(() => shot("spotlight"));
            steps.Add(() => spot.Close2(false));
            steps.Add(() => { finder = new FinderWindow(fixture); finder.Show(); });
            steps.Add(() => shot("finder"));
            steps.Add(() => finder.Close());
            if (bare) steps.Add(() => shell.UndoMinimizeALL());
            int step = 0;
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(2500) };
            timer.Tick += delegate
            {
                try { if (step < steps.Count) steps[step++](); else { timer.Stop(); app.Shutdown(); } }
                catch (Exception ex) { Console.WriteLine("gallery step " + step + " failed: " + ex); timer.Stop(); app.Shutdown(); }
            };
            app.Startup += delegate { timer.Start(); };
            app.Run();
        }
    }
}
