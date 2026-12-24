using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Microsoft.Win32;

namespace OpenDock
{
    // What happens when something goes wrong: Windows says no, a step fails, GlassDock stops without cleaning up.
    // Everything here runs against a scratch registry key and folder, never the real notification or startup settings.
    static class RecoveryChecks
    {
        const string Scratch=@"Software\GlassDock-checks";
        static void Check(bool condition,string text) { if(!condition) throw new Exception("recovery: "+text); }
        static T Field<T>(Type type,string name) { return (T)type.GetField(name,BindingFlags.Static|BindingFlags.NonPublic).GetValue(null); }

        public static void Run()
        {
            string storage=Settings.StorageDirectory,folder=Path.Combine(Path.GetTempPath(),"OpenDock-recovery-"+Guid.NewGuid().ToString("N")); Directory.CreateDirectory(folder);
            string key=Scratch+"\\"+Guid.NewGuid().ToString("N");
            try
            {
                Settings.StorageDirectory=folder;
                Notifications(key+"\\notifications");
                Console.WriteLine("recovery: Windows' pop-ups only hidden while GlassDock can read them");
                Cleanup();
                Console.WriteLine("recovery: a failed cleanup step doesn't stop the next one");
            }
            finally
            {
                Settings.StorageDirectory=storage; Directory.Delete(folder,true);
                Registry.CurrentUser.DeleteSubKeyTree(Scratch,false);
            }
        }

        static void Cleanup()
        {
            bool next=false;
            App.PutBack("fixture",()=> { throw new InvalidOperationException("Expected cleanup failure"); }); App.PutBack("next",()=>next=true);
            Check(next&&File.ReadAllText(Settings.LogFile).Contains("fixture couldn't be put back"),"a failed cleanup step stopped the next one or wasn't logged");
        }

        static object Banner(string key,string app) { using(var k=Registry.CurrentUser.OpenSubKey(key+"\\"+app)) return k==null?null:k.GetValue("ShowBanner"); }
        static void Notifications(string key)
        {
            string root=WindowsBanners.Root; bool banners=Settings.Banners,hide=Settings.HideWindowsPopups;
            try
            {
                WindowsBanners.Root=key; Settings.Banners=Settings.HideWindowsPopups=true;
                Registry.CurrentUser.CreateSubKey(key+"\\Chat").Close();
                using(var k=Registry.CurrentUser.CreateSubKey(key+"\\Mail")) k.SetValue("ShowBanner",1,RegistryValueKind.DWord);
                using(var k=Registry.CurrentUser.CreateSubKey(key+"\\Quiet")) k.SetValue("ShowBanner",0,RegistryValueKind.DWord);
                Func<bool> hidden=()=>Equals(Banner(key,"Chat"),0)&&Equals(Banner(key,"Mail"),0);
                Func<bool> asBefore=()=>Banner(key,"Chat")==null&&Equals(Banner(key,"Mail"),1)&&Equals(Banner(key,"Quiet"),0);

                WindowsBanners.Sync(); Check(asBefore(),"pop-ups were hidden before anything had been read");
                WindowsBanners.ReadDenied(); WindowsBanners.HideOne("Chat"); Check(asBefore(),"pop-ups were hidden without notification access");
                WindowsBanners.ReadWorked(); Check(hidden(),"pop-ups weren't hidden once notifications could be read");
                WindowsBanners.ReadFailed("fixture"); WindowsBanners.ReadFailed("fixture"); Check(hidden(),"one slow read brought the pop-ups back");
                WindowsBanners.ReadWorked(); WindowsBanners.ReadFailed("fixture"); WindowsBanners.ReadFailed("fixture"); Check(hidden(),"earlier failures were still counted after a good read");
                WindowsBanners.ReadFailed("fixture"); Check(asBefore(),"pop-ups stayed hidden after reads kept failing");
                WindowsBanners.ReadWorked(); WindowsBanners.ReadDenied(); Check(asBefore(),"pop-ups stayed hidden after access was taken away");
                WindowsBanners.ReadWorked(); Settings.Banners=false; WindowsBanners.Sync(); Check(asBefore(),"pop-ups stayed hidden with banners off");
                Settings.Banners=true; WindowsBanners.Sync(); Check(asBefore(),"pop-ups were hidden before the first new read");
                WindowsBanners.ReadWorked(); WindowsBanners.Restore(); Check(asBefore(),"quitting left pop-ups hidden");
            }
            finally
            {
                Settings.Banners=false; WindowsBanners.Sync();
                WindowsBanners.Root=root; Settings.Banners=banners; Settings.HideWindowsPopups=hide;
            }
        }
    }
}
