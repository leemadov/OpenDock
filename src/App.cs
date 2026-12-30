using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;

namespace OpenDock
{
    static class Settings
    {
        public static int DockPosition = 0;      // 0 = bottom, 1 = left, 2 = right
        public static bool DockOnAllDisplays = true;
        public static string DisplayDevice = ""; // empty = follow primary, otherwise Windows' display device name
        public static bool FinderDefault = false;    // Finder opens folders and drives, and Win+E, instead of File Explorer
        public static bool ShowHiddenFiles = false;  // Finder shows hidden files and dot-files (Ctrl+Shift+.)
        public static int FinderOrder = 0;           // Finder's sort: 0 date added (newest first), 1 name, 2 kind, 3 date modified, 4 size
        public static bool FinderColumns = false;    // Finder shows Columns view
        public static bool FinderFoldersFirst = false;   // folders on top (off: files and folders mixed, as macOS does by default)
        public static bool ShowInCaptures = false;  // GlassDock always shows in screenshots and screen sharing (else only while one is taken)
        public static bool LiveGlass = true;     // original live blur; excluded from screen capture to avoid feedback
        public static bool FinderListView = false;
        public static bool FolderIconsInWindows = false;   // a folder's colour and symbol from Finder also show in Windows (desktop, Explorer)
        public static bool RoundOtherWindows = true;   // the corner radius applies to other apps' windows too
        public static bool SmoothCorners = false;      // rounded windows get a smooth edge and a shadow, drawn behind them
        public static int WindowCorner = 20;          // corner radius (px) of GlassDock's own small windows; 8 = Windows 11's own
        public static bool FinderGallery = false;     // Finder's Gallery view (a big preview over a strip)
        public static int IconRevision = 0;
        public static bool IncludePreviewUpdates = true;
        public static bool UpdateBanner = true;    // a notification when GlassDock finds a newer release on GitHub
        public static string UpdateNotified = "";  // the release it last told you about (each is announced once)
        public static bool SetupDone = false;      // Mac Setup has been applied
        public static bool SetupOffered = false;   // the one-time "Make Windows feel like a Mac" notification was shown
        public static int IconSize = 60;          // dock slot size (DIP)
        public static int MagnifySize = 100;
        public static bool Magnify = true;
        public static bool AutoHide = false;
        public static bool HideTaskbar = true;
        public static bool ShowMenuBar = true;
        public static bool Spotlight = true;       // Alt+Space search; off gives the key back to Windows
        public static bool OpenAnimation = true;   // windows open with a macOS-style zoom
        public static bool CloseAnimation = true;  // ...fade as they close
        public static bool MinimizeAnimation = true;   // ...Genie into the Dock and zoom when maximizing
        public static bool DynamicIsland = false;  // optional: a black pill in the menu bar for media, timers and alerts
        public static int GlassTint = 50;          // Liquid Glass slider: 0 = clear, 50 = standard, 100 = tinted
        public static int MinimizeEffect = 0;      // 0 = Genie, 1 = Scale
        public static bool AppGenie = true;        // other apps' windows get the Genie and the close animation too
        public static bool Widgets = true;         // macOS desktop widgets
        public static string WidgetList = "";      // which, in order ("" = the starter set, "none" = none)
        public static string WidgetPos = "";       // "kind:fromRight,fromTop;..." in DIPs from the work area's top-right
        public static int WeatherUnit = 0;         // 0 = automatic (by region), 1 = Celsius, 2 = Fahrenheit
        public static string WeatherPlace = "";    // "Name|lat|lon" for the weather widget
        public static bool TilingKeys = true;      // Ctrl+Alt+arrows tile the front window; Ctrl+Alt+Up/Down = Mission Control / App Exposé
        public static bool DragTile = true;        // drag a window to a screen edge or corner to tile it (macOS 15)
        public static bool DragTileAlt = true;     // hold Alt while dragging a window to tile it anywhere (macOS: Option)
        public static bool TileMargins = true;     // tiled windows have margins
        public static bool RecentArrangeKey = true; // Ctrl+Alt+R lays out the windows you've been switching between most
        public static bool CycleWindowsKey = true; // Alt+` cycles the front app's windows (macOS: Cmd+`)
        public static bool StageManager = false;   // Stage Manager: the app you're using in the middle, recent apps in a strip
        public static bool TrafficLights = true;   // Mac traffic lights over every app window's own buttons
        public static bool MacTop = true;          // ...on the left, right on the window, with Windows' title bar out of sight (off: on the right, where Windows has its buttons)
        public static bool ScreenshotKeys = true;  // Ctrl+Shift+3 / 4 / 5: Mac-style screenshots to the Desktop
        public static string LockPasscode = "";    // the lock screen's passcode, hashed (see Passcode); empty = none
        public static bool CustomLockScreen = true;
        public static bool LockKey = true;          // Ctrl+Alt+Q opens GlassDock's lock screen (macOS: Ctrl+Cmd+Q)  // OpenDock's Mac-style lock screen, unlocked with Windows Hello
        public static bool AppSwitcher = true;     // Alt+Tab shows OpenDock's app switcher instead of Windows'
        public static int CornerTopLeft = 0, CornerTopRight = 0, CornerBottomLeft = 0, CornerBottomRight = 0;   // Hot Corners (HotCorners.Actions)
        public static bool CustomDesktop = false;   // GlassDock draws the desktop icons (a Mac-style grid and right-click menu); Windows' own are switched off
        public static bool DesktopIconsHidden = false;   // ...and they are all hidden
        public static bool VolumeHud = true;       // a Mac-style pill when the volume or brightness changes
        public static bool HideWindowsPopups = true;   // with banners on, Windows' own pop-up for each notification is switched off (one notification, not two)
        public static bool Banners = true;         // app notifications also appear as OpenDock banners at the top right
        public static int Focus = 0;               // 0 = off, else Focus.Modes
        public static string FocusUntil = "";      // when the Focus turns itself off (UTC ticks), empty = until turned off
        public static int FocusSavedToasts = -1;   // Windows' notification switch before a Focus turned it off
        public static int MenuBarHeight = 30;     // menu bar height (DIP)
        public static int DockSpacing = 0;        // extra space between dock icons (DIP)
        public static int ColorProfile = 0;       // index into ColorProfiles.Presets, or -1 = Custom
        public static int CustomSaturation = 100, CustomContrast = 100, CustomBrightness = 0, CustomWarmth = 0;   // percent
        public static bool Bounce = true;
        public static bool Indicators = true;
        public static bool IconTiles = true;
        public static int IconStyle = 0;           // 0 = Default (full colour), 1 = Tinted (every Dock icon in one colour), 2 = Clear, 3 = Liquid Glass in colour
        public static string IconTint = "#0A84FF"; // the Tinted colour
        public static bool OneColor = true;        // with Tinted icons: widgets, folders and accents in the same colour
        public static bool ShowRunning = true;
        public static int Appearance = 2;         // 0 = follow Windows, 1 = light, 2 = dark
        public static bool FirstRun = true;
        public static int TaskbarStateToRestore = -1; // survives a crash so the next exit can still restore it
        public static List<string> Pins = new List<string>(); // "Name|Target"
        public static List<string> Hidden = new List<string>(); // AppsFolder ids hidden from Launchpad
        public static List<string> Wallpapers = new List<string>(); // the wallpaper library (image paths), newest first
        public static bool WallpapersSeeded = false;            // the library was filled with the Windows wallpapers once

        public static event Action Changed;
        internal static string StorageDirectory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "GlassDock");
        // GlassDock was called OpenDock: its first start copies OpenDock's settings, wallpapers and widgets across
        // (the old folder stays as it was, as a backup), pointing the wallpaper library at the new copies.
        public static void Migrate()
        {
            try
            {
                string old = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "OpenDock");
                if (Directory.Exists(StorageDirectory) || !Directory.Exists(old)) return;
                foreach (var d in Directory.GetDirectories(old, "*", SearchOption.AllDirectories)) Directory.CreateDirectory(d.Replace(old, StorageDirectory));
                Directory.CreateDirectory(StorageDirectory);
                foreach (var f in Directory.GetFiles(old, "*", SearchOption.AllDirectories)) File.Copy(f, f.Replace(old, StorageDirectory), true);
                string s = Path.Combine(StorageDirectory, "settings.txt");
                if (File.Exists(s)) File.WriteAllText(s, File.ReadAllText(s).Replace(old + "\\", StorageDirectory + "\\"));
            }
            catch (Exception ex) { App.Log(ex); }
        }
        public static string DataDir { get { return StorageDirectory; } }
        public static string WallpaperDir { get { return Path.Combine(DataDir, "Wallpapers"); } }   // copies of photos you add
        static string file { get { return Path.Combine(DataDir, "settings.txt"); } }
        public static string LogFile { get { return Path.Combine(DataDir, "error.log"); } }

        static IEnumerable<FieldInfo> Fields()
        {
            return typeof(Settings).GetFields(BindingFlags.Public | BindingFlags.Static).Where(f => f.FieldType == typeof(int) || f.FieldType == typeof(bool) || f.FieldType == typeof(string));
        }

        // Set when settings.txt exists but couldn't be read (locked by another program, say): GlassDock runs on the
        // defaults but never writes them over your real settings.
        static bool unreadable;

        public static void Load()
        {
            if (!File.Exists(file)) return;
            string[] saved = null;
            for (int attempt = 0; saved == null; attempt++)
            {
                try { saved = File.ReadAllLines(file); }
                catch (Exception ex)
                {
                    if (attempt < 4 && (ex is IOException)) { System.Threading.Thread.Sleep(250); continue; }
                    App.Log(ex); unreadable = true; return;
                }
            }
            unreadable = false;
            Pins.Clear(); Hidden.Clear(); Wallpapers.Clear(); CustomIcons.Map.Clear();
            foreach (var line in saved)
            {
                int eq = line.IndexOf('=');
                if (eq < 0) continue;
                string k = line.Substring(0, eq), v = line.Substring(eq + 1);
                if (k == "pin") { Pins.Add(v); continue; }
                if (k == "hide") { Hidden.Add(v); continue; }
                if (k == "icon") { CustomIcons.Read(v); continue; }
                if (k == "wall") { Wallpapers.Add(v); continue; }
                var f = Fields().FirstOrDefault(x => x.Name == k);
                try { if (f != null) f.SetValue(null, Convert.ChangeType(v, f.FieldType)); } catch { }
            }
        }

        public static void Save()
        {
            if (unreadable) { App.Log("settings.txt couldn't be read at startup; not overwriting it"); return; }
            Directory.CreateDirectory(DataDir);
            var lines = Fields().Select(f => f.Name + "=" + f.GetValue(null)).ToList();
            lines.AddRange(Pins.Select(p => "pin=" + p));
            lines.AddRange(Hidden.Select(h => "hide=" + h));
            lines.AddRange(Wallpapers.Select(w => "wall=" + w));
            lines.AddRange(CustomIcons.SaveLines());
            Workspace.AtomicWrite(file,string.Join(Environment.NewLine,lines)+Environment.NewLine);
        }

        public static void Apply() { Save(); if (Changed != null) Changed(); }
    }

    // Reserves screen space like the Windows taskbar does, so maximized windows stop at the menu bar / dock.
    // Explorer hands that space out and may not be up yet, or be too busy to answer (at sign-in, above all). The bar
    // then goes where it belongs from the screen's own size, and asks again until Explorer says yes.
    class AppBar
    {
        readonly IntPtr hwnd; readonly uint msg; readonly Func<Native.RECT> bounds; uint edge; bool registered; int thickness; bool placing;
        bool wanted;    // space should be reserved, whether or not Explorer has agreed yet
        bool unsure;    // an unanswered request may still have gone through, and Explorer refuses a second one: take it back first
        int refusals; readonly DispatcherTimer again = new DispatcherTimer();
        internal delegate IntPtr ShellCall(uint message, ref Native.APPBARDATA data);
        internal static ShellCall Shell = (uint message, ref Native.APPBARDATA data) => Native.AppBar(message, ref data);   // (replaced in the checks)
        internal static Func<bool> ShellReady = Native.ShellReady;
        public Action<bool> FullScreen;
        public Action<Native.RECT> Placed;
        public bool IsPlacing { get { return placing; } }

        public AppBar(Window w, uint edge, Func<Native.RECT> bounds = null)
        {
            hwnd = new WindowInteropHelper(w).Handle;
            this.edge = edge;
            this.bounds = bounds ?? (() => DisplayLayout.Selected.Bounds);
            msg = Native.RegisterWindowMessage("OpenDockAppBar");
            HwndSource.FromHwnd(hwnd).AddHook(Hook);
            again.Tick += delegate { Retry(); };
        }

        Native.APPBARDATA Data() { return new Native.APPBARDATA { cbSize = Marshal.SizeOf(typeof(Native.APPBARDATA)), hWnd = hwnd, uCallbackMessage = msg, uEdge = edge }; }

        public void Reserve(int px)
        {
            if (placing) return;
            placing = true;
            try
            {
                thickness = px; wanted = true;
                if (!registered) Register();
                var d = Data();
                d.rc = bounds();
                if (registered) Shell(Native.ABM_QUERYPOS, ref d);
                if (edge == Native.ABE_TOP) d.rc.Bottom = d.rc.Top + px;
                else if (edge == Native.ABE_BOTTOM) d.rc.Top = d.rc.Bottom - px;
                else if (edge == Native.ABE_LEFT) d.rc.Right = d.rc.Left + px;
                else d.rc.Left = d.rc.Right - px;
                if (registered) Shell(Native.ABM_SETPOS, ref d);
                if (Placed != null) Placed(d.rc);
            }
            finally { placing = false; }
        }

        void Register()
        {
            var d = Data();
            if (unsure) { Shell(Native.ABM_REMOVE, ref d); d = Data(); }
            registered = Shell(Native.ABM_NEW, ref d) != IntPtr.Zero;
            App.Mark("appbar " + edge + " register: " + (registered ? "ok" : "no answer") + " (refusals " + refusals + ")");
            unsure = !registered;
            again.Stop();
            if (registered) { if (refusals > 0) App.Log("Appbar registered (failed before that: " + refusals + ")"); refusals = 0; return; }
            if (refusals++ == 0) App.Log("Appbar registration failed; placed without Explorer, trying again");
            again.Interval = TimeSpan.FromSeconds(Math.Min(30, 1 << Math.Min(refusals, 5)));   // 2, 4, 8... at most every 30 s: each try can hold the UI up for a moment
            again.Start();
        }

        // Only bothers Explorer once it answers, so a hung one costs next to nothing.
        internal void Retry()
        {
            if (!wanted || registered) { again.Stop(); return; }
            if (!ShellReady()) return;
            Register();
            if (registered) Reserve(thickness);   // (still refused: it stays where it is)
        }

        public void SetEdge(uint value) { if (edge != value) { Remove(); edge = value; } }

        public void Remove()
        {
            wanted = false; again.Stop(); refusals = 0;
            if (!registered && !unsure) return;
            registered = unsure = false;
            var d = Data();
            Shell(Native.ABM_REMOVE, ref d);
        }

        // Explorer has (re)started. Windows also says so when only the display scaling changed: the old registration is
        // then still there, so it's taken back first.
        public void Reregister() { if (wanted) { registered = false; unsure = true; Reserve(thickness); } }

        IntPtr Hook(IntPtr h, int m, IntPtr w, IntPtr l, ref bool handled)
        {
            if (m == 0x0047 /* WM_WINDOWPOSCHANGED */ && registered && !placing)
            {
                var data = Data();
                Shell(Native.ABM_WINDOWPOSCHANGED, ref data);
            }
            if (m == msg)
            {
                if ((int)w == Native.ABN_POSCHANGED && registered) Reserve(thickness);
                else if ((int)w == Native.ABN_FULLSCREENAPP && FullScreen != null) FullScreen(l != IntPtr.Zero);
            }
            return IntPtr.Zero;
        }
    }

    static class Taskbar
    {
        static bool hidden;

        static IEnumerable<IntPtr> Bars()
        {
            var main = Native.FindWindow("Shell_TrayWnd", null);
            if (main != IntPtr.Zero) yield return main;
            IntPtr h = IntPtr.Zero;
            while ((h = Native.FindWindowEx(IntPtr.Zero, h, "Shell_SecondaryTrayWnd", null)) != IntPtr.Zero) yield return h;
        }

        static void SetState(int state)
        {
            var d = new Native.APPBARDATA { cbSize = Marshal.SizeOf(typeof(Native.APPBARDATA)), hWnd = Native.FindWindow("Shell_TrayWnd", null), lParam = (IntPtr)state };
            Native.AppBar(Native.ABM_SETSTATE, ref d);
        }

        // Auto-hide releases the taskbar's reserved space; hiding the window removes the leftover sliver.
        public static void Hide()
        {
            var tb = Native.FindWindow("Shell_TrayWnd", null);
            if (tb == IntPtr.Zero) return;
            if (Settings.TaskbarStateToRestore < 0)
            {
                var d = new Native.APPBARDATA { cbSize = Marshal.SizeOf(typeof(Native.APPBARDATA)), hWnd = tb };
                Settings.TaskbarStateToRestore = (int)Native.AppBar(Native.ABM_GETSTATE, ref d);
                Settings.Save();
            }
            SetState(1 /* ABS_AUTOHIDE */);
            foreach (var b in Bars()) Native.ShowWindow(b, Native.SW_HIDE);
            hidden = true;
        }

        // Explorer occasionally re-shows the taskbar (after the auto-hide switch, Start menu, etc.).
        static DateTime pausedUntil;

        // The real Windows tray: Win+B focuses the notification area, Enter opens the hidden-icons flyout.
        // Clicking icons there does exactly what the apps intend (their own menus), even with the taskbar hidden.
        public static void OpenTrayFlyout()
        {
            pausedUntil = DateTime.Now.AddSeconds(20);
            foreach (var b in Bars()) Native.ShowWindow(b, Native.SW_SHOWNOACTIVATE);
            var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
            int step = 0;
            t.Tick += delegate
            {
                if (step++ == 0) Native.SendKeys(0x5B, 0x42);   // Win+B
                else { t.Stop(); Native.SendKeys(0x0D); }       // Enter
            };
            t.Start();
        }

        public static void Enforce()
        {
            if (!hidden || DateTime.Now < pausedUntil) return;
            foreach (var b in Bars()) if (Native.IsWindowVisible(b)) Native.ShowWindow(b, Native.SW_HIDE);
        }

        // On quit: the taskbar comes back as auto-hide only, so it stays out of sight at the next sign-in
        // (before OpenDock starts) yet is still reachable at the screen edge while OpenDock isn't running.
        public static void Release()
        {
            if (!hidden) return;
            ShowAgain();
            hidden = false;
        }

        // (also for a GlassDock that didn't hide it itself: the one that did has stopped)
        public static void ShowAgain() { foreach (var b in Bars()) Native.ShowWindow(b, Native.SW_SHOW); }

        // Turning the setting off puts the taskbar back exactly as it was.
        public static void Restore()
        {
            if (!hidden && Settings.TaskbarStateToRestore < 0) return;
            foreach (var b in Bars()) Native.ShowWindow(b, Native.SW_SHOW);
            if (Settings.TaskbarStateToRestore >= 0) SetState(Settings.TaskbarStateToRestore);
            Settings.TaskbarStateToRestore = -1;
            Settings.Save();
            hidden = false;
        }
    }

    static class App
    {
        public static double Dpi = 1;
        public static DockWindow Dock;
        public static readonly List<DockWindow> Docks = new List<DockWindow>();
        static bool reconcilingDocks;
        public static MenuBarWindow MenuBar;
        public static LaunchpadWindow Launchpad;
        public static SpotlightWindow Spotlight;
        public static readonly List<FinderWindow> Finders = new List<FinderWindow>();
        public static IntPtr LastForeground;                 // last app window the user was in (not ours)
        public static event Action<IntPtr> ForegroundChanged;
        public static event Action<IntPtr> WindowFlashed;     // an app asked for attention (what the taskbar shows as a flashing button)
        public static event Action<List<WinInfo>> WindowsChanged;
        public static List<WinInfo> Wins = new List<WinInfo>();

        static HwndSource msgWindow;
        static readonly List<Native.WinEventProc> hooks = new List<Native.WinEventProc>(); // keep delegates alive
        static DispatcherTimer refresh;
        static bool cleaned;

        const string OneInstance = "OpenDock.SingleInstance";

        [STAThread]
        static void Main(string[] args)
        {
            if (args.Contains("--recover")) { Recover(); return; }
            bool first;
            using (var mutex = new Mutex(true, OneInstance, out first))
            {
                if (!first && args.Contains("--restart"))
                {
                    try { first = mutex.WaitOne(15000); } catch (AbandonedMutexException) { first = true; } // previous copy is on its way out
                }
                if (!first || args.Contains("--quit"))
                {
                    // "GlassDock.exe --quit" asks the running copy to exit cleanly (restores the taskbar).
                    var host = Native.FindWindow(null, "OpenDockHost");
                    if (host != IntPtr.Zero && args.Contains("--quit")) Native.PostMessage(host, Native.WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
                    // "GlassDock.exe --snapshot-dock" asks the running copy to save a picture of its Dock as drawn
                    // (screenshots can't see it: Live glass keeps it out of screen capture).
                    if (host != IntPtr.Zero && args.Contains("--snapshot-dock")) Native.PostMessage(host, Native.RegisterWindowMessage("OpenDockSnapshot"), IntPtr.Zero, IntPtr.Zero);
                    // "GlassDock.exe --open <folder>" (Finder as the default file manager) opens it in the running copy's Finder
                    var openReq = FinderDefault.Requested(args);
                    if (openReq != null) FinderDefault.Forward(host, openReq);   // (no running copy that answers: Explorer opens it)
                    // "GlassDock.exe --lock-screen" shows OpenDock's lock screen (for a keyboard shortcut of your own)
                    if (host != IntPtr.Zero && args.Contains("--lock-screen")) Native.PostMessage(host, Native.RegisterWindowMessage("OpenDockLock"), IntPtr.Zero, IntPtr.Zero);
                    // "GlassDock.exe --mac-accent" / "--mac-restore" apply or undo just the Mac-blue accent from Mac Setup.
                    if (host != IntPtr.Zero && args.Contains("--mac-accent")) Native.PostMessage(host, Native.RegisterWindowMessage("OpenDockMacAccent"), IntPtr.Zero, IntPtr.Zero);
                    if (host != IntPtr.Zero && args.Contains("--mac-restore")) Native.PostMessage(host, Native.RegisterWindowMessage("OpenDockMacRestore"), IntPtr.Zero, IntPtr.Zero);
                    return;
                }
                pendingOpen = FinderDefault.Requested(args);   // started by opening a folder: show it once GlassDock is up
                var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                var started = DateTime.Now;
                app.DispatcherUnhandledException += (s, e) =>
                {
                    Log(e.Exception);
                    e.Handled = true;
                    // If the graphics driver resets, WPF's render thread dies and every window freezes. Start fresh.
                    var com = e.Exception as COMException;
                    if (com != null && com.ErrorCode == unchecked((int)0x88980406) && (DateTime.Now - started).TotalSeconds > 30 && !cleaned)
                    {
                        Cleanup();
                        System.Diagnostics.Process.Start(Assembly.GetExecutingAssembly().Location, "--restart");
                        Environment.Exit(0);
                    }
                };
                AppDomain.CurrentDomain.UnhandledException += (s, e) => { Log(e.ExceptionObject); Cleanup(); };
                SystemEvents.SessionEnding += delegate { Cleanup(); };
                using (var g = System.Drawing.Graphics.FromHwnd(IntPtr.Zero)) Dpi = g.DpiX / 96.0;

                Mark("process running, mutex held");
                Settings.Migrate();
                Settings.Load(); Workspace.Load(); Mark("settings loaded");
                Theme.Init(app); Mark("theme");
                GlassKnobs.Init();   // switches and sliders: Liquid Glass knobs while touched
                Glass.Init(); Mark("glass init");
                Outside.Init();
                Icons.Start(); Mark("icons");
                Apps.Refresh(true); Mark("apps list");
                Wallpaper.Load(); Mark("wallpaper");
                SystemEvents.UserPreferenceChanged += (s, e) => { if (e.Category == UserPreferenceCategory.Desktop) Wallpaper.Load(); };
                SystemEvents.DisplaySettingsChanged += delegate
                {
                    app.Dispatcher.BeginInvoke(new Action(() =>
                    {
                        Wallpaper.Load();
                        if (MenuBar != null) MenuBar.Place();
                        Island.Place(); CustomDesktop.Place();
                        ReconcileDocks();
                        foreach (var dock in Docks) dock.Place();
                        if (Launchpad != null && Launchpad.IsOpen) Launchpad.Close2(null);
                        if (Spotlight != null && Spotlight.IsVisible) Spotlight.Close2();
                    }));
                };

                // If the core (menu bar, Dock, hotkeys) can't start, quit cleanly instead of running on invisibly
                // while holding the single-instance lock.
                app.Startup += delegate
                {
                    try { Start(); }
                    catch (Exception ex) { Log("Startup failed: " + ex); Cleanup(); app.Shutdown(); }
                };
                app.Run();
                Cleanup();
            }
        }

        static string pendingOpen;
        static int pinged, answered;

        // If the UI thread stops answering (stuck waiting on another app, a driver hiccup...), start a fresh copy
        // instead of leaving a frozen dock and menu bar. Each ping is checked on its own, so sleep/hibernate
        // (where the clock jumps) can't trigger it.
        static void StartWatchdog(Dispatcher ui)
        {
            var t = new Thread(() =>
            {
                Thread.Sleep(30000);   // let startup finish
                int misses = 0;
                while (true)
                {
                    int id = Interlocked.Increment(ref pinged);
                    ui.BeginInvoke(new Action(() => Volatile.Write(ref answered, id)));
                    Thread.Sleep(2000);
                    misses = Volatile.Read(ref answered) == id ? 0 : misses + 1;
                    // ~12 s normally; a long job the UI is doing on purpose (a big copy, a delete) gets ~10 minutes,
                    // so a slow transfer isn't killed halfway
                    if (misses < (Volatile.Read(ref busy) > 0 ? 300 : 6)) continue;
                    bool again = MayRestart();
                    Log(again ? "UI unresponsive for ~12s; restarting" : "UI unresponsive again; restarted too often, so stopping");
                    Emergency();
                    // a fresh copy also puts back everything else as it starts; when there won't be one, a helper does
                    try { System.Diagnostics.Process.Start(Assembly.GetExecutingAssembly().Location, again ? "--restart" : "--recover"); }
                    catch (Exception ex) { Log(ex); }   // (the stuck copy goes either way)
                    System.Diagnostics.Process.GetCurrentProcess().Kill();   // the stuck thread can't run a clean exit
                }
            }) { IsBackground = true, Name = "GlassDock watchdog" };
            t.Start();
        }

        // What can be put right from outside the stuck UI thread before the process goes: the taskbar comes back,
        // and a lock screen that was up hands over to Windows' own lock. (The rest: Recover, or the next start.)
        static void Emergency()
        {
            try { if (LockScreen.Active) Native.LockWorkStation(); } catch { }
            try { Taskbar.Release(); } catch { }
            try { FocusMode.Suspend(); } catch { }
        }

        // "GlassDock.exe --recover": GlassDock hung once too often and won't be restarted. Once it's gone, this puts back what
        // it had written down but couldn't undo from outside its stuck thread, and says what happened.
        static void Recover()
        {
            Native.SetProcessDPIAware();   // window positions were saved in real pixels
            bool done;
            using (var mutex = new Mutex(false, OneInstance))
            {
                bool mine;
                try { mine = mutex.WaitOne(15000); } catch (AbandonedMutexException) { mine = true; }   // the hung copy is gone
                if (!mine) return;   // a GlassDock is running after all: it puts things back itself
                Settings.Load();
                // off to the side: Explorer (its desktop icons) may be what hung, and the message below should still come
                var work = new Thread(PutBackSaved) { IsBackground = true };
                work.Start();
                done = work.Join(10000);
                mutex.ReleaseMutex();
            }
            Native.MessageBox(IntPtr.Zero, "GlassDock kept getting stuck, so it has closed instead of starting again.\n\n"
                + (done ? "The Windows taskbar, notifications, windows and desktop icons it had changed should be back as they were. " : "Not everything it had changed could be put back; opening GlassDock and quitting it does the rest. ")
                + "You can open GlassDock again whenever you like.\n\nWhat happened is in " + Settings.LogFile, "GlassDock", 0x30 /* warning */ | 0x10000 /* SETFOREGROUND */ | 0x40000 /* TOPMOST */);
        }

        static void PutBackSaved()
        {
            if (Settings.HideTaskbar) PutBack("Taskbar", Taskbar.ShowAgain);
            PutBack("Focus", FocusMode.Suspend);
            PutBack("Windows' pop-ups", WindowsBanners.Recover);
            PutBack("Stage Manager", StageManager.Recover);
            PutBack("Window corners", WindowCorners.Recover);
            PutBack("Desktop icons", CustomDesktop.RestoreWindows);
        }

        // No more than 3 automatic restarts in 10 minutes: a hang that comes back every time (a dead network drive,
        // say) mustn't turn into an endless loop.
        static bool MayRestart()
        {
            try
            {
                string f = Path.Combine(Settings.DataDir, "restarts.txt");
                var now = DateTime.UtcNow;
                var recent = (File.Exists(f) ? File.ReadAllLines(f) : new string[0])
                    .Select(l => { long t; return long.TryParse(l, out t) ? new DateTime(t, DateTimeKind.Utc) : DateTime.MinValue; })
                    .Where(t => (now - t).TotalMinutes < 10).ToList();
                if (recent.Count >= 3) return false;
                recent.Add(now);
                File.WriteAllLines(f, recent.Select(t => t.Ticks.ToString()));
            }
            catch { }
            return true;
        }

        // Long jobs the UI thread does on purpose: using (App.Busy()) { ... } tells the watchdog it isn't a hang.
        static int busy;
        public static IDisposable Busy() { Interlocked.Increment(ref busy); return new Done(() => Interlocked.Decrement(ref busy)); }
        sealed class Done : IDisposable
        {
            Action undo;
            public Done(Action undo) { this.undo = undo; }
            public void Dispose() { var u = Interlocked.Exchange(ref undo, null); if (u != null) u(); }
        }

        // One feature failing to start mustn't take the rest down (or leave a half-started, invisible GlassDock).
        // Where start-up time goes: each step's finishing time, from the process start, written to startup.txt (a few lines; for diagnosing slow starts).
        static readonly System.Text.StringBuilder bootLog = new System.Text.StringBuilder();
        internal static void Mark(string what)
        {
            try
            {
                lock (bootLog)
                {
                    bootLog.AppendLine(((long)(DateTime.Now - System.Diagnostics.Process.GetCurrentProcess().StartTime).TotalMilliseconds).ToString().PadLeft(7) + " ms  " + what);
                    if (bootDone && bootLog.Length < 6000) System.IO.File.WriteAllText(System.IO.Path.Combine(Settings.DataDir, "startup.txt"), bootLog.ToString());
                }
            }
            catch { }
        }
        static bool bootDone;
        static void Safe(string what, Action start)
        {
            try { start(); } catch (Exception ex) { Log(what + " didn't start: " + ex); }
            Mark(what);
        }

        static void Start()
        {
            Mark("Start() begins");
            LockScreen.RecoverAfterCrash();
            // watched from the start: a startup stuck on another program (a hung taskbar) gets a fresh copy too
            StartWatchdog(Dispatcher.CurrentDispatcher);
            Safe("Color profile", ColorProfiles.Apply);
            if (LoginItem.Chosen) System.Threading.Tasks.Task.Run(new Action(LoginItem.Repair));
            // Hidden top-level window: receives hotkeys and the TaskbarCreated broadcast (Explorer restarts).
            msgWindow = new HwndSource(new HwndSourceParameters("OpenDockHost") { WindowStyle = unchecked((int)0x80000000), Width = 0, Height = 0 });
            uint taskbarCreated = Native.RegisterWindowMessage("TaskbarCreated");
            uint shellHook = Native.RegisterWindowMessage("SHELLHOOK");
            uint snapshot = Native.RegisterWindowMessage("OpenDockSnapshot");
            uint lightsDump = Native.RegisterWindowMessage("OpenDockLightsDump");
            uint hudDemo = Native.RegisterWindowMessage("OpenDockHudDemo");
            uint profile = Native.RegisterWindowMessage("OpenDockProfile");
            var uiThread = System.Threading.Thread.CurrentThread;
            uint lockMsg = Native.RegisterWindowMessage("OpenDockLock");
            uint macAccent = Native.RegisterWindowMessage("OpenDockMacAccent");
            uint macRestore = Native.RegisterWindowMessage("OpenDockMacRestore");
            msgWindow.AddHook((IntPtr h, int m, IntPtr w, IntPtr l, ref bool handled) =>
            {
                if (m == Native.WM_HOTKEY && (int)w == 1 && !LockScreen.Active) ToggleSpotlight();
                if (m == Native.WM_HOTKEY && Hotkeys.Handle((int)w)) handled = true;
                if (m == shellHook && (int)w.ToInt64() == 0x8006 /* HSHELL_FLASH */ && WindowFlashed != null) WindowFlashed(l);
                if (m == Native.WM_CLOSE) { handled = true; Quit(); }
                if (m == lockMsg) { handled = true; Dispatcher.CurrentDispatcher.BeginInvoke(new Action(LockScreen.Lock)); }
                if (m == macAccent) { handled = true; Dispatcher.CurrentDispatcher.BeginInvoke(new Action(() => { try { MacSetup.Apply(MacSetup.Steps().Where(x => x.Key == "accent"), null); } catch (Exception ex) { Log(ex); } })); }
                if (m == macRestore) { handled = true; Dispatcher.CurrentDispatcher.BeginInvoke(new Action(() => { try { MacSetup.Restore(); } catch (Exception ex) { Log(ex); } })); }
                if (m == 0x004A /* WM_COPYDATA */) { var folder = FinderDefault.Received(l); if (folder != null) { handled = true; Dispatcher.CurrentDispatcher.BeginInvoke(new Action(() => FinderDefault.Open(folder))); return (IntPtr)1; } }
                if (m == lightsDump) { handled = true; Dispatcher.CurrentDispatcher.BeginInvoke(new Action(TrafficLights.Dump), DispatcherPriority.Background); }   // (for diagnosing: each light's title-bar picture saved)
                if (m == profile) { handled = true; Profiler.Run(uiThread); }   // (for diagnosing: what the UI thread spends its time on, into prof.txt)
                if (m == hudDemo) { handled = true; Dispatcher.CurrentDispatcher.BeginInvoke(new Action(Hud.Demo), DispatcherPriority.Background); }   // (for diagnosing: shows the pill and saves a picture of it)
                if (m == snapshot) { handled = true; Dispatcher.CurrentDispatcher.BeginInvoke(new Action(SnapshotDocks), DispatcherPriority.Background); }
                if (m == taskbarCreated) Dispatcher.CurrentDispatcher.BeginInvoke(new Action(() =>
                {
                    if (Settings.HideTaskbar) Taskbar.Hide();
                    if (MenuBar != null && MenuBar.Bar != null) MenuBar.Bar.Reregister();   // (none while the menu bar is off)
                    foreach (var dock in Docks) if (dock.Bar != null) dock.Bar.Reregister();
                }), DispatcherPriority.Background);
                return IntPtr.Zero;
            });
            Native.RegisterShellHookWindow(msgWindow.Handle);
            SyncSpotlightKey();
            Settings.Changed += SyncSpotlightKey;
            Hotkeys.Host = msgWindow.Handle;
            Hotkeys.Sync(); HotCorners.Sync();
            Settings.Changed += Hotkeys.Sync; Settings.Changed += HotCorners.Sync;

            if (Settings.HideTaskbar || Settings.TaskbarStateToRestore >= 0) { if (Settings.HideTaskbar) Taskbar.Hide(); else Taskbar.Restore(); }
            Mark("hooks, taskbar");
            MenuBar = new MenuBarWindow();
            if (Settings.ShowMenuBar) MenuBar.Show();
            Mark("menu bar");
            ReconcileDocks(); Mark("docks");
            Settings.Changed += ReconcileDocks;
            Launchpad = new LaunchpadWindow();
            Spotlight = new SpotlightWindow();

            Hook(0x0003, 0x0003, (hk, ev, h, obj, child, t, time) =>  // EVENT_SYSTEM_FOREGROUND
            {
                uint pid; Native.GetWindowThreadProcessId(h, out pid);
                if (pid != (uint)System.Diagnostics.Process.GetCurrentProcess().Id && Native.GetAncestor(h, 2) == h) LastForeground = h;
                if (ForegroundChanged != null) ForegroundChanged(h);
                OthersChanged(h);
                QueueRefresh();
            }, 0);  // include our own windows so the menu bar can show "Finder"
            Native.WinEventProc onWindow = (hk, ev, h, obj, child, t, time) => { if (obj == 0 && child == 0) { QueueRefresh(); OthersChanged(h); } };
            Hook(0x8001, 0x8003, onWindow);  // destroy / show / hide
            Hook(0x8017, 0x8018, onWindow);  // cloaked / uncloaked (Store apps)
            Hook(0x800C, 0x800C, onWindow);  // title change
            // Location/size changes (e.g. a browser going full screen) arrive many times a second while anything
            // moves, so they only restart the refresh countdown: one refresh after the moving stops.
            Native.WinEventProc onMove = (hk, ev, h, obj, child, t, time) => { if (obj == 0 && child == 0 && refresh != null) { refresh.Stop(); refresh.Start(); OthersChanged(h); } };
            Hook(0x800B, 0x800B, onMove);

            refresh = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(180) };
            refresh.Tick += delegate { refresh.Stop(); RefreshWindows(); };
            // Window events above keep the list current; the full re-scan is only a safety net.
            int ticks = 0;
            var slow = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            slow.Tick += delegate { if (++ticks % 5 == 0) RefreshWindows(); foreach (var dock in Docks) dock.OnFullScreen(true); Taskbar.Enforce(); };
            slow.Start();
            RefreshWindows();
            Safe("Living icons", Living.Start);
            Safe("Island", Island.Start);
            Safe("Focus", FocusMode.Start);
            Safe("Notifications", Notify.Start);
            Safe("One notification", WindowsBanners.Start);
            Safe("Volume and brightness display", Hud.Start);
            Safe("Desktop icons", CustomDesktop.Start);
            Safe("App switcher", AppSwitcher.Start);
            Safe("App effects", AppEffects.Start);
            Safe("Drag to tile", DragTile.Start);
            Safe("Stage Manager", StageManager.Start);
            Safe("Traffic lights", TrafficLights.Start);
            Safe("Window corners", WindowCorners.Start);
            Safe("Capture guard", CaptureGuard.Start);
            Safe("Finder as default", FinderDefault.Start);
            if (pendingOpen != null) { var folder = pendingOpen; pendingOpen = null; Dispatcher.CurrentDispatcher.BeginInvoke(new Action(() => FinderDefault.Open(folder)), DispatcherPriority.ApplicationIdle); }
            Safe("Recent windows", RecentArrange.Start);
            Safe("Update notifications", Updater.Watch);
            Safe("Mac Setup offer", MacSetup.Offer);
            var warm = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            warm.Tick += delegate { warm.Stop(); WindowFx.Warm(); };
            warm.Start();
            Safe("Widgets", Widgets.Start);
            LastForeground = Native.GetForegroundWindow();
            Mark("Start() done");
            bootDone = true; Mark("(writing startup.txt from here on)");
        }

        // Keep a window per connected monitor. Closing a removed dock also releases its appbar and timers.
        public static void ReconcileDocks()
        {
            if (reconcilingDocks) return;
            reconcilingDocks = true;
            try
            {
                var screens = Sys.Screens();
                if (screens.Count == 0) return; // transient display change; retain the last usable layout
                var selected = screens.FirstOrDefault(s => s.Device == Settings.DisplayDevice) ?? screens.FirstOrDefault(s => s.Primary) ?? screens[0];
                var devices = Settings.DockOnAllDisplays ? screens.Select(s => s.Device).ToList() : new List<string> { selected.Device };
                foreach (var dock in Docks.Where(d => !devices.Contains(d.Device)).ToList())
                {
                    Docks.Remove(dock);
                    if (Dock == dock) Dock = null;
                    dock.Close();
                }
                foreach (var device in devices.Where(d => !Docks.Any(w => w.Device == d)))
                {
                    var dock = new DockWindow(device);
                    Docks.Add(dock);
                    if (Dock == null) Dock = dock;
                    dock.Show();
                    dock.Sync(Wins);
                }
                if (!Docks.Contains(Dock)) Dock = Docks.FirstOrDefault(d => d.Device == selected.Device) ?? Docks.FirstOrDefault();
            }
            finally { reconcilingDocks = false; }
        }

        public static void SyncPins(DockWindow source)
        {
            foreach (var dock in Docks.ToList()) if (dock != source) dock.RefreshPins();
        }

        static void SelectDockAtCursor()
        {
            Native.POINT p;
            if (!Native.GetCursorPos(out p)) return;
            var at = new Point(p.X / Dpi, p.Y / Dpi);
            Dock = Docks.FirstOrDefault(d => d.MonitorBounds.Contains(at)) ?? Dock;
        }

        static void Hook(uint min, uint max, Native.WinEventProc cb, uint flags = 2 /* OUTOFCONTEXT | SKIPOWNPROCESS */)
        {
            var safe = Guard(cb);
            hooks.Add(safe);
            Native.SetWinEventHook(min, max, IntPtr.Zero, safe, 0, 0, flags);
        }

        // Windows calls WinEvent callbacks straight from the message loop, outside the Dispatcher's error handling:
        // an exception in one would take GlassDock down, so each is caught and logged.
        public static Native.WinEventProc Guard(Native.WinEventProc cb)
        {
            return (hk, ev, h, obj, child, t, time) => { try { cb(hk, ev, h, obj, child, t, time); } catch (Exception ex) { Log(ex); } };
        }

        // Something on screen changed (a window moved, opened, closed, came forward): glass behind it wakes up.
        public static event Action ScreenChanged;
        static readonly uint ownPid = (uint)System.Diagnostics.Process.GetCurrentProcess().Id;

        // Only other programs' windows count: GlassDock's own (the traffic lights keeping up with their windows,
        // the Dock magnifying) would otherwise keep waking the glass forever.
        static void OthersChanged(IntPtr h)
        {
            if (ScreenChanged == null) return;
            uint pid; Native.GetWindowThreadProcessId(h, out pid);
            if (pid != ownPid) ScreenChanged();
        }

        public static void QueueRefresh() { if (refresh != null && !refresh.IsEnabled) refresh.Start(); }

        static void RefreshWindows()
        {
            Wins = Windows.Enumerate();
            if (WindowsChanged != null) WindowsChanged(Wins);
            foreach (var dock in Docks) dock.OnFullScreen(true);
        }

        public static void ToggleSpotlight() { if (!Settings.Spotlight) return; SelectDockAtCursor(); if (Spotlight.IsVisible) Spotlight.Close2(); else Spotlight.Open(); }

        // Alt+Space belongs to Spotlight only while Spotlight is on; turned off, the key goes back to Windows.
        static bool spotlightKey;
        static void SyncSpotlightKey()
        {
            if (msgWindow == null || Settings.Spotlight == spotlightKey) return;
            spotlightKey = Settings.Spotlight;
            if (spotlightKey) Native.RegisterHotKey(msgWindow.Handle, 1, 0x1 /* MOD_ALT */ | 0x4000 /* NOREPEAT */, 0x20 /* Space */);
            else { Native.UnregisterHotKey(msgWindow.Handle, 1); if (Spotlight != null && Spotlight.IsVisible) Spotlight.Close2(); }
        }
        public static void ToggleLaunchpad() { SelectDockAtCursor(); if (Launchpad.IsOpen) Launchpad.Close2(null); else Launchpad.Open(); }

        public static void NewFinder(string path = null)
        {
            SelectDockAtCursor();
            var f = new FinderWindow(path ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
            f.Show();
            f.Activate();
        }

        public static void ShowInFinder(string path)
        {
            if (string.IsNullOrEmpty(path)) return;
            var f = new FinderWindow(Directory.Exists(path) ? path : Path.GetDirectoryName(path), path);
            f.Show();
            f.Activate();
        }

        static SettingsWindow settingsWindow;
        public static void OpenSettings() { OpenSettings(null); }

        public static void OpenSettings(string pane)
        {
            if (settingsWindow == null || !settingsWindow.IsLoaded) settingsWindow = new SettingsWindow(pane);
            else if (pane != null) settingsWindow.Show(pane, true);
            if (settingsWindow.WindowState == WindowState.Minimized) settingsWindow.WindowState = WindowState.Normal;
            settingsWindow.Show();
            settingsWindow.Activate();
        }

        public static void Quit()
        {
            Cleanup();
            Application.Current.Shutdown();
        }

        // Saves each Dock exactly as it's drawn right now (glass, icons, dots) to dock-snapshot[-N].png in the data
        // folder, at twice the screen's pixel size, with a transparent background around the pane.
        static void SnapshotDocks()
        {
            int n = 0;
            foreach (var dock in Docks.ToList())
            {
                try
                {
                    var content = dock.Content as FrameworkElement;
                    if (content == null || content.ActualWidth < 1 || content.ActualHeight < 1) continue;
                    const double sharp = 2;   // twice the screen's pixels, sharp enough to show large (videos, docs)
                    int w = (int)Math.Round(content.ActualWidth * Dpi * sharp), h = (int)Math.Round(content.ActualHeight * Dpi * sharp);
                    var rtb = new RenderTargetBitmap(w, h, 96 * Dpi * sharp, 96 * Dpi * sharp, PixelFormats.Pbgra32);
                    rtb.Render(content);
                    var enc = new PngBitmapEncoder();
                    enc.Frames.Add(BitmapFrame.Create(rtb));
                    string file = Path.Combine(Settings.DataDir, n == 0 ? "dock-snapshot.png" : "dock-snapshot-" + n + ".png");
                    using (var fs = File.Create(file)) enc.Save(fs);
                    n++;
                }
                catch (Exception ex) { Log(ex); }
            }
        }

        // A fresh GlassDock in place of this one (its windows' drawing surfaces were lost).
        public static void Restart()
        {
            if (cleaned) return;
            // (not more than 3 times in 10 minutes: a screen that keeps coming back black must not become a crash loop)
            if (!MayRestart()) { Log(new Exception("restarted too often in the last 10 minutes: not restarting again")); return; }
            Cleanup();
            System.Diagnostics.Process.Start(Assembly.GetExecutingAssembly().Location, "--restart");
            // Environment.Exit from a timer sometimes dies in the runtime's shutdown (0xC0020001) with a crash report;
            // everything has been put back by Cleanup, so the process just ends.
            try { System.Diagnostics.Process.GetCurrentProcess().Kill(); } catch { Environment.Exit(0); }
        }

        static void Cleanup()
        {
            if (cleaned) return;
            cleaned = true;
            // the taskbar first: whatever happens to the rest, there's a way to reach your windows
            PutBack("Taskbar", () => { if (Settings.HideTaskbar) Taskbar.Release(); else Taskbar.Restore(); });
            PutBack("Color profile", ColorProfiles.Stop);
            PutBack("Focus", FocusMode.Suspend);
            PutBack("Stage Manager", StageManager.Shutdown);   // every window back where it was
            PutBack("Traffic lights", TrafficLights.Shutdown);
            PutBack("Window corners", WindowCorners.Restore);   // every window Windows draws again as it was
            PutBack("Windows' pop-ups", WindowsBanners.Restore);  // every app's Windows pop-up as it was
            PutBack("Desktop icons", CustomDesktop.RestoreWindows);  // Windows' own desktop icons back
            foreach (var dock in Docks.ToList()) { var bar = dock.Bar; if (bar != null) PutBack("Dock space", bar.Remove); }
            if (MenuBar != null && MenuBar.Bar != null) PutBack("Menu bar space", MenuBar.Bar.Remove);
        }

        // One thing that can't be put back mustn't keep the others from it. (After a crash, cleaning up can run on
        // another thread than the windows', where closing one throws.)
        internal static void PutBack(string what, Action undo)
        {
            try { undo(); } catch (Exception ex) { Log(what + " couldn't be put back: " + ex); }
        }

        public static void Log(object ex)
        {
            try { File.AppendAllText(Settings.LogFile, DateTime.Now + " " + ex + Environment.NewLine); } catch { }
        }
    }
}
