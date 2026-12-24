using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Security;
using System.Text;
using Microsoft.Win32;

namespace OpenDock
{
    // "Open GlassDock at login". Windows holds back "Run" entries and starts them in batches minutes after sign-in when
    // there are many startup apps, so a per-user logon task starts GlassDock right away (no admin needed when it's defined
    // for the current user only). The Run entry stays as a fallback and says what you chose; the second copy just exits
    // (single instance). Either can be missing or refused, so each is checked and what's wrong is said in Settings and
    // error.log. Everything here can wait on schtasks for a while: not for the UI thread.
    static class LoginItem
    {
        const string Task = "GlassDock", OldName = "OpenDock";   // its name before GlassDock
        internal static string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        internal static string ApprovedKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";   // Task Manager's on/off for it
        internal struct Answer { public int Code; public string Text; }
        internal static Func<string, Answer> Schtasks = Ask;   // (replaced in the checks)
        static readonly object gate = new object();   // the repair at startup and the switch in Settings, one at a time

        // On: something will really start GlassDock at the next sign-in. Problem: what isn't as it should be, or null.
        public class State { public bool On; public string Problem; }

        public static bool Chosen
        {
            get { using (var k = Registry.CurrentUser.OpenSubKey(RunKey)) return k != null && (k.GetValue(Task) != null || k.GetValue(OldName) != null); }
        }

        // Task Manager writes a small binary value; an odd first byte means turned off there.
        static bool TurnedOffInTaskManager
        {
            get
            {
                using (var k = Registry.CurrentUser.OpenSubKey(ApprovedKey))
                {
                    var v = k == null ? null : k.GetValue(Task) as byte[];
                    return v != null && v.Length > 0 && (v[0] & 1) == 1;
                }
            }
        }

        public static State Now()
        {
            try
            {
                bool chosen = Chosen, blocked = TurnedOffInTaskManager;
                var task = Schtasks("/query /tn " + Task + " /xml");
                bool ready = task.Code == 0 && task.Text.Replace("\0", "").IndexOf("<Enabled>false</Enabled>", StringComparison.OrdinalIgnoreCase) < 0;
                var s = new State { On = ready || chosen && !blocked };
                if (chosen && !s.On) s.Problem = "GlassDock won't open at login: it's turned off in Task Manager's startup apps. Turn this on to allow it again.";
                else if (chosen && !ready) s.Problem = "Windows' sign-in task for GlassDock is missing or turned off, so GlassDock opens together with your other startup apps. That can take a few minutes.";
                return s;
            }
            catch (Exception ex) { App.Log(ex); return new State { Problem = "Couldn't check: " + ex.Message }; }
        }

        // The switch in Settings. The answer is what Windows really did, not what was asked for.
        public static State Set(bool on)
        {
            lock (gate)
            {
                string problem = null;
                try
                {
                    using (var k = Registry.CurrentUser.CreateSubKey(RunKey))
                    {
                        k.DeleteValue(OldName, false);
                        if (on) k.SetValue(Task, "\"" + Exe + "\""); else k.DeleteValue(Task, false);
                    }
                    // you asked for it here, so an earlier "off" in Task Manager no longer counts
                    if (on && TurnedOffInTaskManager) using (var k = Registry.CurrentUser.CreateSubKey(ApprovedKey)) k.DeleteValue(Task, false);
                    problem = on ? Create() : Delete();
                }
                catch (Exception ex) { App.Log(ex); problem = ex.Message; }
                var s = Now();
                if (problem != null && (on || s.On)) s.Problem = (on ? "Windows refused the sign-in task: " : "Windows wouldn't remove the sign-in task: ") + problem + (on && s.On ? " GlassDock still opens at login, but maybe a few minutes late." : "");
                return s;
            }
        }

        // At every start: brings back a missing task, keeps its path current and moves an OpenDock-era start to GlassDock.
        // (Task Manager's "off" is yours and stays.)
        public static void Repair()
        {
            lock (gate)
            {
                try
                {
                    if (!Chosen) return;   // (turned off in the meantime)
                    using (var k = Registry.CurrentUser.CreateSubKey(RunKey)) { k.SetValue(Task, "\"" + Exe + "\""); k.DeleteValue(OldName, false); }
                    Create();
                }
                catch (Exception ex) { App.Log(ex); }
            }
        }

        static string Exe { get { return Assembly.GetExecutingAssembly().Location; } }

        // Null when the task is there, else why not. The OpenDock-era task goes only once this one has taken over.
        static string Create()
        {
            string user = SecurityElement.Escape(System.Security.Principal.WindowsIdentity.GetCurrent().Name);
            string xml = "<?xml version=\"1.0\" encoding=\"UTF-16\"?><Task version=\"1.2\" xmlns=\"http://schemas.microsoft.com/windows/2004/02/mit/task\">"
                + "<RegistrationInfo><Description>Starts GlassDock as soon as you sign in.</Description></RegistrationInfo>"
                + "<Triggers><LogonTrigger><Enabled>true</Enabled><UserId>" + user + "</UserId></LogonTrigger></Triggers>"
                + "<Principals><Principal id=\"Author\"><UserId>" + user + "</UserId><LogonType>InteractiveToken</LogonType><RunLevel>LeastPrivilege</RunLevel></Principal></Principals>"
                + "<Settings><MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy><DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>"
                + "<StopIfGoingOnBatteries>false</StopIfGoingOnBatteries><ExecutionTimeLimit>PT0S</ExecutionTimeLimit><Priority>4</Priority></Settings>"
                + "<Actions Context=\"Author\"><Exec><Command>" + SecurityElement.Escape(Exe) + "</Command></Exec></Actions></Task>";
            string file = Path.Combine(Path.GetTempPath(), "GlassDock-logon-task.xml");
            Answer made;
            try
            {
                File.WriteAllText(file, xml, Encoding.Unicode);
                made = Schtasks("/create /tn " + Task + " /f /xml \"" + file + "\"");
            }
            finally { try { File.Delete(file); } catch { } }
            if (made.Code != 0) return Refused("create", made);
            Schtasks("/delete /tn " + OldName + " /f");   // (usually isn't there)
            return null;
        }

        static string Delete()
        {
            Schtasks("/delete /tn " + OldName + " /f");
            if (Schtasks("/query /tn " + Task).Code != 0) return null;   // nothing to delete
            var gone = Schtasks("/delete /tn " + Task + " /f");
            return gone.Code == 0 ? null : Refused("delete", gone);
        }

        static string Refused(string what, Answer a)
        {
            string why = a.Text.Trim().Replace("\r", "").Replace("\n", " ");
            if (why == "") why = "schtasks answered " + a.Code + ".";
            App.Log("Open at login: couldn't " + what + " the sign-in task (schtasks " + a.Code + "): " + why);
            return why;
        }

        static Answer Ask(string args)
        {
            try
            {
                var oem = Encoding.GetEncoding(CultureInfo.CurrentCulture.TextInfo.OEMCodePage);
                using (var p = Process.Start(new ProcessStartInfo("schtasks.exe", args)
                {
                    UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
                    StandardOutputEncoding = oem, StandardErrorEncoding = oem
                }))
                {
                    var output = p.StandardOutput.ReadToEndAsync(); var error = p.StandardError.ReadToEndAsync();
                    if (!p.WaitForExit(10000)) { try { p.Kill(); } catch { } return new Answer { Code = -1, Text = "no answer from schtasks" }; }
                    string text = output.Wait(1000) ? output.Result : "", why = error.Wait(1000) ? error.Result : "";
                    return new Answer { Code = p.ExitCode, Text = p.ExitCode == 0 || why.Trim() == "" ? text : why };
                }
            }
            catch (Exception ex) { return new Answer { Code = -1, Text = ex.Message }; }
        }
    }
}
