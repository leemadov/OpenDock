using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;

namespace OpenDock
{
    // For diagnosing: samples what the UI thread is doing, 100 times a second for 15 seconds, and writes the busiest
    // places (just method names, nothing personal) to prof.txt. Started by the "OpenDockProfile" window message.
    static class Profiler
    {
        static bool running;

        public static void Run(Thread ui)
        {
            if (running || ui == null) return;
            running = true;
            var t = new Thread(() =>
            {
                try
                {
                    var self = new Dictionary<string, int>(); var incl = new Dictionary<string, int>(); int idle = 0, total = 0;
                    var end = DateTime.UtcNow.AddSeconds(15);
                    while (DateTime.UtcNow < end)
                    {
                        StackFrame[] frames = null;
                        try { ui.Suspend(); frames = new StackTrace(ui, false).GetFrames(); }
                        catch { }
                        finally { try { ui.Resume(); } catch { } }
                        if (frames != null)
                        {
                            total++;
                            var names = frames.Select(f => { var m = f.GetMethod(); return m == null ? "?" : (m.DeclaringType == null ? "" : m.DeclaringType.Name + ".") + m.Name; }).ToList();
                            // waiting for a message is idle; anything else is work
                            if (names.Count > 0 && (names[0].Contains("GetMessage") || names[0].Contains("WaitForMultiple") || names[0].Contains("MsgWait") || names.Take(3).Any(n => n.Contains("PushFrame") && names[0].Contains("Wait")))) idle++;
                            string top = names.FirstOrDefault(n => !n.StartsWith("Dispatcher") && !n.StartsWith("Native") && !n.StartsWith("UnsafeNative") && !n.StartsWith("MS.") ) ?? (names.Count > 0 ? names[0] : "?");
                            Count(self, top);
                            foreach (var n in names.Distinct()) Count(incl, n);
                        }
                        Thread.Sleep(10);
                    }
                    var sb = new StringBuilder();
                    sb.AppendLine("samples " + total + ", waiting for messages " + idle + " (" + (total == 0 ? 0 : idle * 100 / total) + "%)");
                    sb.AppendLine("--- where the thread was (top frame)");
                    foreach (var kv in self.OrderByDescending(k => k.Value).Take(25)) sb.AppendLine(kv.Value.ToString().PadLeft(5) + "  " + kv.Key);
                    sb.AppendLine("--- anywhere in the stack");
                    foreach (var kv in incl.OrderByDescending(k => k.Value).Where(k => k.Key.IndexOf("Dispatcher", StringComparison.Ordinal) < 0).Take(40)) sb.AppendLine(kv.Value.ToString().PadLeft(5) + "  " + kv.Key);
                    File.WriteAllText(Path.Combine(Settings.DataDir, "prof.txt"), sb.ToString());
                }
                catch (Exception ex) { App.Log(ex); }
                finally { running = false; }
            });
            t.IsBackground = true; t.Start();
        }

        static void Count(Dictionary<string, int> d, string k) { int n; d.TryGetValue(k, out n); d[k] = n + 1; }
    }
}
