using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace OpenDock
{
    // GlassDock's own desktop: your Desktop folder's files and folders as macOS-style icons on a grid from the top
    // right, a Mac-style menu when you right-click the empty desktop (new folder, sort, clean up, hide all the icons,
    // change the wallpaper) and a menu for each icon (open, change its picture, move to the Trash). Windows' own icons
    // are switched off while this is on -- and so is its right-click menu, since the desktop under it is GlassDock's --
    // and switched back on when it's turned off, when GlassDock quits, and at the next start if it ever didn't.
    static class CustomDesktop
    {
        static DesktopWindow window;
        static DispatcherTimer watch;
        static bool hid;
        [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc cb, IntPtr l);
        [DllImport("user32.dll")] static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string cls, string title);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h, uint msg, IntPtr w, IntPtr l);
        delegate bool EnumProc(IntPtr h, IntPtr l);

        static string Record { get { return Path.Combine(Settings.DataDir, "desktop-icons-off.txt"); } }

        public static void Start()
        {
            Recover();
            Settings.Changed += Apply;
            watch = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };   // (Explorer restarting brings its icons back)
            watch.Tick += delegate { if (Settings.CustomDesktop) HideWindows(); };
            watch.Start();
            Apply();
        }

        static void Apply()
        {
            try
            {
                if (Settings.CustomDesktop)
                {
                    if (window == null) window = new DesktopWindow();
                    window.Refresh(); window.PlaceAndShow();
                    HideWindows();
                }
                else
                {
                    if (window != null) window.Hide();
                    RestoreWindows();
                }
            }
            catch (Exception ex) { App.Log(ex); }
        }

        public static void Place() { if (window != null && Settings.CustomDesktop) window.PlaceAndShow(); }
        // Diagnostics: how many icons, where, and whether Windows' own are off.
        public static string Describe() { return window == null ? "desktop: off" : window.Describe() + " windowsIconsShown=" + WindowsIconsShown(); }

        // ---- Windows' own icons ----
        static IntPtr DefView()
        {
            IntPtr view = IntPtr.Zero;
            EnumWindows((h, l) => { var v = FindWindowEx(h, IntPtr.Zero, "SHELLDLL_DefView", null); if (v != IntPtr.Zero) { view = v; return false; } return true; }, IntPtr.Zero);
            return view;
        }
        static bool WindowsIconsShown()
        {
            var view = DefView();
            var list = view == IntPtr.Zero ? IntPtr.Zero : FindWindowEx(view, IntPtr.Zero, "SysListView32", null);
            return list != IntPtr.Zero && IsWindowVisible(list);
        }
        static void HideWindows()
        {
            if (!WindowsIconsShown()) return;
            var view = DefView();
            if (view == IntPtr.Zero) return;
            SendMessage(view, 0x0111 /* WM_COMMAND */, (IntPtr)0x7402 /* toggle desktop icons */, IntPtr.Zero);
            hid = true;
            try { File.WriteAllText(Record, "Windows' own desktop icons were switched off by GlassDock's desktop."); } catch { }
        }
        public static void RestoreWindows()
        {
            try
            {
                if ((hid || File.Exists(Record)) && !WindowsIconsShown())
                {
                    var view = DefView();
                    if (view != IntPtr.Zero) SendMessage(view, 0x0111, (IntPtr)0x7402, IntPtr.Zero);
                }
                hid = false;
                if (File.Exists(Record)) File.Delete(Record);
            }
            catch (Exception ex) { App.Log(ex); }
        }
        static void Recover() { if (!Settings.CustomDesktop) RestoreWindows(); }
    }

    class DeskItem
    {
        public string Path, Name; public bool IsDir; public DateTime Added; public string Kind;
        public FrameworkElement View; public Image Image; public Border IconBd, NameBd; public TextBlock Label;
        public int Col, Row; public bool Placed;
        public void Select(bool on)
        {
            IconBd.Background = on ? new SolidColorBrush(Color.FromArgb(0x38, 255, 255, 255)) : Brushes.Transparent;
            NameBd.Background = on ? new SolidColorBrush(Color.FromRgb(0x0A, 0x84, 0xFF)) : Brushes.Transparent;
            Label.Effect = on ? null : new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 4, ShadowDepth = 1, Opacity = 0.95, Color = Colors.Black };
        }
    }

    class DesktopWindow : Window
    {
        const double CellW = 100, CellH = 104;
        readonly Canvas canvas = new Canvas { Background = Brushes.Transparent };
        readonly Grid root = new Grid { Background = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0)) };   // nearly clear but solid enough to take the mouse
        readonly List<DeskItem> items = new List<DeskItem>();
        readonly HashSet<DeskItem> selected = new HashSet<DeskItem>();
        readonly Dictionary<string, string> customIcons = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string, Point> cells = new Dictionary<string, Point>(StringComparer.OrdinalIgnoreCase);
        readonly List<FileSystemWatcher> watchers = new List<FileSystemWatcher>();
        readonly DispatcherTimer reload = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
        IntPtr hwnd;
        int rows = 6;
        double topEdge, rightEdge;

        static string LayoutFile { get { return System.IO.Path.Combine(Settings.DataDir, "desktop-layout.txt"); } }
        static string IconsFile { get { return System.IO.Path.Combine(Settings.DataDir, "desktop-icons.txt"); } }
        static string IconDir { get { return System.IO.Path.Combine(Settings.DataDir, "DesktopIcons"); } }
        static string[] Dirs()
        {
            var d = new List<string> { Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory) };
            string common = Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory);
            if (!string.IsNullOrEmpty(common) && Directory.Exists(common)) d.Add(common);
            return d.Where(Directory.Exists).ToArray();
        }

        public DesktopWindow()
        {
            Title = "GlassDock Desktop";
            WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent; ShowInTaskbar = false; ShowActivated = false;
            ResizeMode = ResizeMode.NoResize; FontFamily = Theme.Font; AllowDrop = true;
            root.Children.Add(canvas);
            Content = root;
            LoadState();
            root.MouseLeftButtonDown += (s, e) => { if (e.OriginalSource == root || e.OriginalSource == canvas) ClearSelection(); };
            root.MouseRightButtonUp += (s, e) => { if (e.Handled) return; e.Handled = true; ClearSelection(); DesktopMenu(); };
            DragOver += (s, e) => { e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy | DragDropEffects.Move : DragDropEffects.None; e.Handled = true; };
            Drop += (s, e) => { var f = e.Data.GetData(DataFormats.FileDrop) as string[]; if (f != null) Receive(f); e.Handled = true; };
            reload.Tick += delegate { reload.Stop(); Refresh(); };
            SourceInitialized += delegate
            {
                hwnd = new WindowInteropHelper(this).Handle;
                Native.MakeToolWindow(hwnd, true);
                HwndSource.FromHwnd(hwnd).AddHook(Hook);
            };
            foreach (var dir in Dirs()) Watch(dir);
        }

        public string Describe()
        {
            return string.Format("desktop: {0} icons, {1} rows, window {2:0},{3:0} {4:0}x{5:0} visible={6} iconsHidden={7} placed={8}", items.Count, rows, Left, Top, Width, Height, IsVisible, Settings.DesktopIconsHidden, items.Count(i => i.Placed));
        }

        void Watch(string dir)
        {
            try
            {
                var w = new FileSystemWatcher(dir) { NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.Attributes };
                FileSystemEventHandler h = delegate { Dispatcher.BeginInvoke(new Action(() => { reload.Stop(); reload.Start(); })); };
                w.Created += h; w.Deleted += h; w.Changed += h; w.Renamed += (s, e) => h(s, null);
                w.EnableRaisingEvents = true; watchers.Add(w);
            }
            catch { }
        }

        // ---------- staying just above the desktop ----------

        [StructLayout(LayoutKind.Sequential)] struct WINDOWPOS { public IntPtr hwnd, after; public int x, y, cx, cy; public uint flags; }
        static IntPtr deskWnd;
        static IntPtr DesktopHost()
        {
            if (deskWnd != IntPtr.Zero && Native.IsWindow(deskWnd)) return deskWnd;
            deskWnd = IntPtr.Zero;
            Native.EnumWindows((h, l) => { if (Native.FindWindowEx(h, IntPtr.Zero, "SHELLDLL_DefView", null) != IntPtr.Zero) { deskWnd = h; return false; } return true; }, IntPtr.Zero);
            return deskWnd;
        }

        IntPtr Hook(IntPtr h, int msg, IntPtr w, IntPtr l, ref bool handled)
        {
            if (msg == 0x0046 /* WM_WINDOWPOSCHANGING */)
            {
                var pos = (WINDOWPOS)Marshal.PtrToStructure(l, typeof(WINDOWPOS));
                if ((pos.flags & 0x4 /* NOZORDER */) == 0 || (pos.flags & 0x40 /* SHOWWINDOW */) != 0)
                {
                    var d = DesktopHost();
                    var above = d == IntPtr.Zero ? (IntPtr)1 /* HWND_BOTTOM */ : Native.GetWindow(d, 3 /* GW_HWNDPREV */);
                    if (above == hwnd) pos.flags |= 0x4;
                    else { pos.after = above == IntPtr.Zero ? (IntPtr)1 : above; pos.flags &= ~0x4u; }
                    Marshal.StructureToPtr(pos, l, false);
                }
            }
            return IntPtr.Zero;
        }

        void Sink()
        {
            if (hwnd == IntPtr.Zero) return;
            var d = DesktopHost();
            var above = d == IntPtr.Zero ? (IntPtr)1 : Native.GetWindow(d, 3);
            if (above != hwnd) Native.SetWindowPos(hwnd, above == IntPtr.Zero ? (IntPtr)1 : above, 0, 0, 0, 0, Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
        }

        public void PlaceAndShow()
        {
            var b = DisplayLayout.Bounds; var work = DisplayLayout.WorkArea;
            Left = b.Left; Top = b.Top; Width = b.Width; Height = b.Height;
            topEdge = Math.Max(work.Top, b.Top + (Settings.ShowMenuBar ? MenuBarWindow.H : 0)) + 10 - b.Top;
            rightEdge = work.Right - b.Left - 14;
            rows = Math.Max(1, (int)((work.Bottom - b.Top - topEdge - 100) / CellH));
            if (canvas.IsLoaded) Motion.Toggle(canvas, !Settings.DesktopIconsHidden); else canvas.Visibility = Settings.DesktopIconsHidden ? Visibility.Collapsed : Visibility.Visible;
            if (!IsVisible) Show();
            Sink();
            LayoutAll(false);
        }

        // ---------- the items ----------

        static readonly HashSet<string> Pictures = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ".jpg", ".jpeg", ".png", ".gif", ".bmp", ".webp", ".heic", ".tif", ".tiff", ".ico", ".mp4", ".mov", ".mkv", ".pdf" };
        static readonly HashSet<string> OwnIcon = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ".exe", ".lnk", ".url", ".msc", ".cpl", ".scr" };

        public void Refresh()
        {
            var found = new Dictionary<string, DeskItem>(StringComparer.OrdinalIgnoreCase);
            foreach (var dir in Dirs())
            {
                try
                {
                    foreach (var fi in new DirectoryInfo(dir).EnumerateFileSystemInfos())
                    {
                        if ((fi.Attributes & (FileAttributes.Hidden | FileAttributes.System)) != 0 || fi.Name.StartsWith(".") || fi.Name.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase)) continue;
                        if (found.ContainsKey(fi.FullName)) continue;
                        bool isDir = (fi.Attributes & FileAttributes.Directory) != 0;
                        var old = items.FirstOrDefault(x => string.Equals(x.Path, fi.FullName, StringComparison.OrdinalIgnoreCase));
                        if (old != null) { found[fi.FullName] = old; continue; }
                        found[fi.FullName] = Make(fi, isDir);
                    }
                }
                catch (Exception ex) { App.Log(ex); }
            }
            foreach (var gone in items.Where(i => !found.ContainsKey(i.Path)).ToList()) { canvas.Children.Remove(gone.View); selected.Remove(gone); cells.Remove(gone.Path); }
            items.Clear(); items.AddRange(found.Values);
            LayoutAll(false);
        }

        DeskItem Make(FileSystemInfo fi, bool isDir)
        {
            var it = new DeskItem { Path = fi.FullName, Name = isDir || fi.Extension.Length == 0 ? fi.Name : System.IO.Path.GetFileNameWithoutExtension(fi.Name), IsDir = isDir, Added = fi.CreationTime, Kind = isDir ? "Folder" : fi.Extension };
            if (fi.Extension.Equals(".lnk", StringComparison.OrdinalIgnoreCase) || fi.Extension.Equals(".url", StringComparison.OrdinalIgnoreCase)) it.Name = System.IO.Path.GetFileNameWithoutExtension(fi.Name);
            it.Image = new Image { Width = 56, Height = 56, Stretch = Stretch.Uniform };
            RenderOptions.SetBitmapScalingMode(it.Image, BitmapScalingMode.HighQuality);
            it.IconBd = new Border { Width = 66, Height = 66, CornerRadius = new CornerRadius(10), HorizontalAlignment = HorizontalAlignment.Center, Child = it.Image, Background = Brushes.Transparent };
            it.Label = new TextBlock { Text = it.Name, FontSize = 12, Foreground = Brushes.White, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, MaxWidth = 88, MaxHeight = 34, TextTrimming = TextTrimming.CharacterEllipsis };
            it.NameBd = new Border { CornerRadius = new CornerRadius(5), Padding = new Thickness(5, 1, 5, 2), Margin = new Thickness(0, 3, 0, 0), HorizontalAlignment = HorizontalAlignment.Center, Child = it.Label, Background = Brushes.Transparent };
            var cell = new StackPanel { Width = CellW - 6, Background = Brushes.Transparent, Tag = it };
            cell.Children.Add(it.IconBd); cell.Children.Add(it.NameBd);
            it.View = cell; it.Select(false);
            cell.ToolTip = it.Name;
            cell.PreviewMouseLeftButtonDown += (s, e) => Press(it, e);
            cell.PreviewMouseMove += (s, e) => Drag(it, e);
            cell.PreviewMouseLeftButtonUp += (s, e) => Release(it, e);
            cell.MouseRightButtonUp += (s, e) => { e.Handled = true; if (!selected.Contains(it)) { ClearSelection(); Select(it, true); } ItemMenu(it); };
            canvas.Children.Add(cell);
            LoadIcon(it);
            return it;
        }

        void LoadIcon(DeskItem it)
        {
            string custom;
            if (customIcons.TryGetValue(it.Path, out custom) && File.Exists(custom))
            {
                try { var bi = new BitmapImage(); bi.BeginInit(); bi.CacheOption = BitmapCacheOption.OnLoad; bi.UriSource = new Uri(custom); bi.EndInit(); bi.Freeze(); it.Image.Source = bi; return; } catch { }
            }
            string ext = System.IO.Path.GetExtension(it.Path);
            if (it.IsDir) it.Image.Source = FolderLook.Icon(it.Path);
            else if (Pictures.Contains(ext)) Icons.Get(it.Path, false, i => { if (i != null) it.Image.Source = i; }, 128, false);
            else if (OwnIcon.Contains(ext)) Icons.Get(it.Path, false, i => { if (i != null) it.Image.Source = i; }, 96);
            else Icons.Get(it.Path, false, i => { if (i != null) it.Image.Source = i; }, 96, true, "ext" + ext);
        }

        // ---------- the grid: columns from the right edge, top to bottom ----------

        Point CellPos(int col, int row) { return new Point(rightEdge - (col + 1) * CellW, topEdge + row * CellH); }

        bool Free(int col, int row, DeskItem except)
        {
            return !items.Any(i => i != except && i.Placed && i.Col == col && i.Row == row);
        }

        void LayoutAll(bool animate)
        {
            foreach (var it in items)
            {
                Point c;
                if (!it.Placed && cells.TryGetValue(it.Path, out c)) { it.Col = (int)c.X; it.Row = (int)c.Y; it.Placed = it.Row < rows && Free(it.Col, it.Row, it); }
            }
            foreach (var it in items.Where(i => !i.Placed).OrderByDescending(i => i.IsDir ? 1 : 0).ThenBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase))
            {
                int col = 0, row = 0;
                while (!Free(col, row, it)) { row++; if (row >= rows) { row = 0; col++; } }
                it.Col = col; it.Row = row; it.Placed = true;
            }
            foreach (var it in items) Move(it, animate);
        }

        void Move(DeskItem it, bool animate)
        {
            var p = CellPos(it.Col, it.Row);
            double x = p.X + 3, y = p.Y;
            if (animate && !double.IsNaN(Canvas.GetLeft(it.View)))
            {
                var ms = TimeSpan.FromMilliseconds(220);
                it.View.BeginAnimation(Canvas.LeftProperty, new DoubleAnimation(x, ms) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
                it.View.BeginAnimation(Canvas.TopProperty, new DoubleAnimation(y, ms) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
            }
            else { it.View.BeginAnimation(Canvas.LeftProperty, null); it.View.BeginAnimation(Canvas.TopProperty, null); Canvas.SetLeft(it.View, x); Canvas.SetTop(it.View, y); }
            cells[it.Path] = new Point(it.Col, it.Row);
        }

        void Arrange(Comparison<DeskItem> order)
        {
            var list = items.ToList(); list.Sort(order);
            int col = 0, row = 0;
            foreach (var it in list) { it.Col = col; it.Row = row; it.Placed = true; if (++row >= rows) { row = 0; col++; } }
            foreach (var it in items) Move(it, true);
            SaveState();
        }

        // ---------- selecting and dragging ----------

        void ClearSelection() { foreach (var i in selected.ToList()) i.Select(false); selected.Clear(); }
        void Select(DeskItem it, bool on) { it.Select(on); if (on) selected.Add(it); else selected.Remove(it); }

        DeskItem dragging; Point dragFrom, dragStartPos; bool moved;

        void Press(DeskItem it, MouseButtonEventArgs e)
        {
            if (e.ClickCount == 2) { Open(it); e.Handled = true; return; }
            if ((Keyboard.Modifiers & ModifierKeys.Control) != 0) Select(it, !selected.Contains(it));
            else if (!selected.Contains(it)) { ClearSelection(); Select(it, true); }
            dragging = it; moved = false; dragFrom = e.GetPosition(canvas); dragStartPos = new Point(Canvas.GetLeft(it.View), Canvas.GetTop(it.View));
            it.View.CaptureMouse(); e.Handled = true;
        }

        void Drag(DeskItem it, MouseEventArgs e)
        {
            if (dragging != it || e.LeftButton != MouseButtonState.Pressed) return;
            var p = e.GetPosition(canvas);
            if (!moved && Math.Abs(p.X - dragFrom.X) < 5 && Math.Abs(p.Y - dragFrom.Y) < 5) return;
            moved = true;
            it.View.BeginAnimation(Canvas.LeftProperty, null); it.View.BeginAnimation(Canvas.TopProperty, null);
            Canvas.SetLeft(it.View, dragStartPos.X + p.X - dragFrom.X); Canvas.SetTop(it.View, dragStartPos.Y + p.Y - dragFrom.Y);
            Panel.SetZIndex(it.View, 10);
        }

        void Release(DeskItem it, MouseButtonEventArgs e)
        {
            if (dragging != it) return;
            dragging = null; it.View.ReleaseMouseCapture(); Panel.SetZIndex(it.View, 0);
            if (!moved) { e.Handled = true; return; }
            // the nearest free cell to where it was let go
            double cx = Canvas.GetLeft(it.View) + CellW / 2 - 3, cy = Canvas.GetTop(it.View) + CellH / 2;
            int col = Math.Max(0, (int)Math.Round((rightEdge - cx - CellW / 2) / CellW)), row = Math.Max(0, Math.Min(rows - 1, (int)Math.Round((cy - topEdge - CellH / 2) / CellH)));
            if (!Free(col, row, it)) { int c2 = col, r2 = row; double best = double.MaxValue; for (int c = 0; c < col + 6; c++) for (int r = 0; r < rows; r++) if (Free(c, r, it)) { double d = (c - col) * (c - col) * 4 + (r - row) * (r - row); if (d < best) { best = d; c2 = c; r2 = r; } } col = c2; row = r2; }
            it.Col = col; it.Row = row;
            Move(it, true); SaveState(); e.Handled = true;
        }

        // ---------- actions and menus ----------

        void Open(DeskItem it)
        {
            try { if (it.IsDir) FinderDefault.Open(it.Path); else Launcher.Open(it.Path); } catch (Exception ex) { App.Log(ex); }
        }

        void ItemMenu(DeskItem it)
        {
            var cm = new ContextMenu();
            Action<string, Action> add = (text, a) => { var mi = new MenuItem { Header = text }; mi.Click += delegate { a(); }; cm.Items.Add(mi); };
            var targets = selected.Count > 0 ? selected.ToList() : new List<DeskItem> { it };
            add("Open", () => { foreach (var t in targets) Open(t); });
            add("Show in Finder", () => FinderDefault.Open(System.IO.Path.GetDirectoryName(it.Path)));
            cm.Items.Add(new Separator());
            add("Change Icon…", () => ChangeIcon(it));
            if (customIcons.ContainsKey(it.Path)) add("Reset Icon", () => ResetIcon(it));
            add("Copy Path", () => { try { Clipboard.SetText(it.Path); } catch { } });
            cm.Items.Add(new Separator());
            add("Move to Trash", () => Launcher.Recycle(targets.Select(t => t.Path)));
            cm.IsOpen = true;
        }

        void DesktopMenu()
        {
            var cm = new ContextMenu();
            Action<string, Action> add = (text, a) => { var mi = new MenuItem { Header = text }; mi.Click += delegate { a(); }; cm.Items.Add(mi); };
            add("New Folder", NewFolder);
            cm.Items.Add(new Separator());
            var sort = new MenuItem { Header = "Sort By" };
            Action<string, Comparison<DeskItem>> by = (text, order) => { var mi = new MenuItem { Header = text }; mi.Click += delegate { Arrange(order); }; sort.Items.Add(mi); };
            by("Name", (a, b) => string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase));
            by("Kind", (a, b) => { int c = string.Compare(a.Kind, b.Kind, StringComparison.OrdinalIgnoreCase); return c != 0 ? c : string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase); });
            by("Date Added", (a, b) => b.Added.CompareTo(a.Added));
            cm.Items.Add(sort);
            add("Clean Up", () => Arrange((a, b) => { int c = a.Col.CompareTo(b.Col); return c != 0 ? c : a.Row.CompareTo(b.Row); }));
            cm.Items.Add(new Separator());
            add(Settings.DesktopIconsHidden ? "Show Desktop Icons" : "Hide Desktop Icons", () => { Settings.DesktopIconsHidden = !Settings.DesktopIconsHidden; Settings.Save(); canvas.Visibility = Settings.DesktopIconsHidden ? Visibility.Collapsed : Visibility.Visible; });
            add("Open Desktop in Finder", () => FinderDefault.Open(Dirs()[0]));
            cm.Items.Add(new Separator());
            add("Change Wallpaper…", () => App.OpenSettings("Wallpaper"));
            cm.IsOpen = true;
        }

        void NewFolder()
        {
            try
            {
                string dir = Dirs()[0], name = "untitled folder", p = System.IO.Path.Combine(dir, name);
                for (int n = 2; Directory.Exists(p) || File.Exists(p); n++) p = System.IO.Path.Combine(dir, name + " " + n);
                Directory.CreateDirectory(p);
            }
            catch (Exception ex) { App.Log(ex); }
        }

        void ChangeIcon(DeskItem it)
        {
            try
            {
                var dlg = new Microsoft.Win32.OpenFileDialog { Filter = "Pictures and icons|*.png;*.jpg;*.jpeg;*.bmp;*.ico;*.gif", Title = "Choose a picture for " + it.Name };
                if (dlg.ShowDialog() != true) return;
                Directory.CreateDirectory(IconDir);
                string dest = System.IO.Path.Combine(IconDir, Guid.NewGuid().ToString("N") + ".png");
                CustomIcons.Normalize(dlg.FileName, dest);
                string old; if (customIcons.TryGetValue(it.Path, out old)) try { File.Delete(old); } catch { }
                customIcons[it.Path] = dest; SaveState(); LoadIcon(it);
            }
            catch (Exception ex) { App.Log(ex); }
        }

        void ResetIcon(DeskItem it)
        {
            string old;
            if (customIcons.TryGetValue(it.Path, out old)) { try { File.Delete(old); } catch { } customIcons.Remove(it.Path); }
            SaveState(); LoadIcon(it);
        }

        // files dropped on the desktop go into the Desktop folder (moved on the same drive, copied from another)
        void Receive(string[] files)
        {
            string dir = Dirs()[0];
            foreach (var src in files)
            {
                try
                {
                    if (string.Equals(System.IO.Path.GetDirectoryName(src.TrimEnd('\\')), dir.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) continue;
                    string dest = FinderWindow.TransferDestination(src, dir);
                    bool sameDrive = string.Equals(System.IO.Path.GetPathRoot(src), System.IO.Path.GetPathRoot(dir), StringComparison.OrdinalIgnoreCase);
                    if (Directory.Exists(src)) { if (sameDrive) Directory.Move(src, dest); else CopyDir(src, dest); }
                    else if (sameDrive) File.Move(src, dest); else File.Copy(src, dest);
                }
                catch (Exception ex) { App.Log(ex); }
            }
        }

        static void CopyDir(string from, string to)
        {
            Directory.CreateDirectory(to);
            foreach (var f in Directory.GetFiles(from)) File.Copy(f, System.IO.Path.Combine(to, System.IO.Path.GetFileName(f)));
            foreach (var d in Directory.GetDirectories(from)) CopyDir(d, System.IO.Path.Combine(to, System.IO.Path.GetFileName(d)));
        }

        // ---------- remembering ----------

        void LoadState()
        {
            try
            {
                if (File.Exists(LayoutFile)) foreach (var line in File.ReadAllLines(LayoutFile)) { var p = line.Split('\t'); int c, r; if (p.Length == 3 && int.TryParse(p[1], out c) && int.TryParse(p[2], out r)) cells[p[0]] = new Point(c, r); }
                if (File.Exists(IconsFile)) foreach (var line in File.ReadAllLines(IconsFile)) { var p = line.Split('\t'); if (p.Length == 2) customIcons[p[0]] = p[1]; }
            }
            catch { }
        }

        void SaveState()
        {
            try
            {
                File.WriteAllLines(LayoutFile, items.Where(i => i.Placed).Select(i => i.Path + "\t" + i.Col + "\t" + i.Row).ToArray(), new UTF8Encoding(false));
                File.WriteAllLines(IconsFile, customIcons.Select(p => p.Key + "\t" + p.Value).ToArray(), new UTF8Encoding(false));
            }
            catch { }
        }
    }
}
