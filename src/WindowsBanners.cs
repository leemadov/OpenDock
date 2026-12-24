using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Microsoft.Win32;

namespace OpenDock
{
    // One notification, not two. GlassDock shows every app's notification as its own banner, so Windows' pop-up for
    // the same notification is switched off for each app ("Show notification banner" in Windows Settings): the
    // notification still arrives (it's in Windows' notification history and GlassDock reads it from there), only the
    // second pop-up goes. Each app's earlier setting is written down (hidden-banners.txt) and put back when the
    // option is turned off, when GlassDock quits, and -- if it ever stopped without doing that -- at the next start.
    // Nothing is switched off until GlassDock has really read Windows' notifications, and it all comes back as soon as it
    // can't any more (access denied in Windows Settings, say): otherwise there would be no pop-up from either side.
    static class WindowsBanners
    {
        internal static string Root = @"Software\Microsoft\Windows\CurrentVersion\Notifications\Settings";
        static readonly Dictionary<string, string> changed = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);   // app -> its ShowBanner before ("" = not set)
        static string Record { get { return Path.Combine(Settings.DataDir, "hidden-banners.txt"); } }
        static bool Wanted { get { return Settings.Banners && Settings.HideWindowsPopups && CanRead; } }

        // How GlassDock's reads of Windows' notifications are going (Notify reports each one).
        public static bool CanRead { get; private set; }
        static int misses;
        static bool told;   // logged once per spell, not at every read

        public static void ReadWorked()
        {
            misses = 0; told = false;
            if (CanRead) return;
            CanRead = true;
            Sync();
        }
        public static void ReadDenied() { Lost("GlassDock has no access to them (Windows Settings > Privacy > Notifications)"); }
        // One slow or failed read is nothing; three in a row and Windows shows its own pop-ups again.
        public static void ReadFailed(string why) { if (++misses >= 3) Lost(why); }

        static void Lost(string why)
        {
            if (!told) { told = true; App.Log("Windows' notifications can't be read, so its own pop-ups stay on: " + why); }
            if (!CanRead) return;
            CanRead = false;
            Sync();
        }

        public static void Start()
        {
            Load();
            Sync();
            Settings.Changed += Sync;
        }

        public static void Sync()
        {
            if (!Settings.Banners) CanRead = false;   // (Notify doesn't read while banners are off: it has to prove itself again)
            try { if (Wanted) HideAll(); else Restore(); }
            catch (Exception ex) { App.Log(ex); }
        }

        // Every app Windows already knows about; a new one is caught from its first notification (HideOne).
        static void HideAll()
        {
            using (var k = Registry.CurrentUser.OpenSubKey(Root))
                if (k != null) foreach (var app in k.GetSubKeyNames()) HideOne(app);
        }

        public static void HideOne(string app)
        {
            if (!Wanted || string.IsNullOrEmpty(app) || app.StartsWith("Windows.System", StringComparison.OrdinalIgnoreCase) || app.StartsWith("Microsoft.Windows.", StringComparison.OrdinalIgnoreCase)) return;   // Windows' own alerts stay
            try
            {
                using (var k = Registry.CurrentUser.CreateSubKey(Root + "\\" + app))
                {
                    if (k == null) return;
                    object now = k.GetValue("ShowBanner");
                    if (now is int && (int)now == 0) return;   // already off (by you, or by us earlier)
                    if (!changed.ContainsKey(app)) { changed[app] = now is int ? ((int)now).ToString() : ""; Save(); }
                    k.SetValue("ShowBanner", 0, RegistryValueKind.DWord);
                }
            }
            catch (Exception ex) { App.Log(ex); }
        }

        // Every app back to what it was.
        public static void Restore()
        {
            foreach (var pair in changed.ToList())
            {
                try
                {
                    using (var k = Registry.CurrentUser.OpenSubKey(Root + "\\" + pair.Key, true))
                    {
                        if (k == null) continue;
                        object now = k.GetValue("ShowBanner");
                        if (!(now is int) || (int)now != 0) continue;   // changed by you since: left as you set it
                        if (pair.Value == "") k.DeleteValue("ShowBanner", false); else k.SetValue("ShowBanner", int.Parse(pair.Value), RegistryValueKind.DWord);
                    }
                }
                catch (Exception ex) { App.Log(ex); }
            }
            changed.Clear();
            try { if (File.Exists(Record)) File.Delete(Record); } catch { }
        }

        // After a GlassDock that stopped without putting them back.
        public static void Recover() { Load(); Restore(); }

        static void Save()
        {
            try { File.WriteAllLines(Record, changed.Select(p => p.Key + "\t" + p.Value).ToArray(), new UTF8Encoding(false)); } catch { }
        }

        static void Load()
        {
            try
            {
                if (!File.Exists(Record)) return;
                foreach (var line in File.ReadAllLines(Record))
                {
                    var p = line.Split('\t');
                    if (p.Length == 2) changed[p[0]] = p[1];
                }
            }
            catch { }
        }
    }
}
