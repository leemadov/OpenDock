using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Interop;
using Microsoft.Win32;

namespace OpenDock
{
    // What happens when something goes wrong: Windows says no, a step fails, GlassDock stops without cleaning up.
    // Everything here runs against a scratch registry key and folder, never the real notification or startup settings.
    static class RecoveryChecks
    {
        const string Scratch=@"Software\GlassDock-checks";
        static void Check(bool condition,string text) { if(!condition) throw new Exception("recovery: "+text); }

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
                DockSpace();
                Console.WriteLine("recovery: bars are placed and registered however late Explorer answers");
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

        // A made-up Explorer: not there yet, there but answering too late (the request still goes through), or fine.
        // Like the real one, it refuses a window that's already registered.
        class Explorer
        {
            public bool Up=true,Slow; public int Calls; public readonly HashSet<IntPtr> Bars=new HashSet<IntPtr>();
            public IntPtr Answer(uint message,ref Native.APPBARDATA data)
            {
                Calls++; if(!Up) return IntPtr.Zero;
                bool yes=true;
                if(message==Native.ABM_NEW) yes=Bars.Add(data.hWnd); else if(message==Native.ABM_REMOVE) Bars.Remove(data.hWnd);
                else if(message==Native.ABM_QUERYPOS&&!Slow) data.rc.Top+=30;   // (another bar is in the way: only Explorer knows)
                return yes&&!Slow?(IntPtr)1:IntPtr.Zero;
            }
        }
        static void DockSpace()
        {
            var shell=AppBar.Shell; var ready=AppBar.ShellReady; var window=new Window();
            try
            {
                new WindowInteropHelper(window).EnsureHandle();
                var screen=new Native.RECT { Left=0,Top=0,Right=1920,Bottom=1080 };
                Func<Explorer,uint,List<Native.RECT>,AppBar> make=(e,edge,placed)=>
                {
                    AppBar.Shell=e.Answer; AppBar.ShellReady=()=>e.Up&&!e.Slow;
                    return new AppBar(window,edge,()=>screen) { Placed=placed.Add };
                };
                Func<Native.RECT,string> text=r=>r.Left+","+r.Top+","+r.Right+","+r.Bottom;

                var explorer=new Explorer(); var at=new List<Native.RECT>(); var bar=make(explorer,Native.ABE_BOTTOM,at);
                bar.Reserve(72); Check(at.Count==1&&text(at[0])=="0,1008,1920,1080"&&explorer.Bars.Count==1,"normal start: "+string.Join(" ",at.Select(text)));
                explorer.Bars.Clear(); bar.Reregister(); Check(at.Count==2&&explorer.Bars.Count==1,"Explorer restarted: the Dock wasn't registered again");
                bar.Reregister(); Check(at.Count==3&&explorer.Bars.Count==1,"display scaling changed (Explorer still knew the Dock): it wasn't placed again");
                bar.Remove(); Check(explorer.Bars.Count==0,"quitting kept the Dock's space reserved");
                int calls=explorer.Calls; bar.Reregister(); bar.Retry(); Check(at.Count==3&&explorer.Calls==calls,"a Dock without reserved space (auto-hide) asked for some");

                explorer=new Explorer { Up=false }; at.Clear(); bar=make(explorer,Native.ABE_BOTTOM,at);
                bar.Reserve(72); Check(at.Count==1&&text(at[0])=="0,1008,1920,1080","Explorer not up yet: the Dock wasn't placed");
                calls=explorer.Calls; bar.Retry(); Check(explorer.Calls==calls,"a missing Explorer was asked again");
                explorer.Up=true; bar.Reregister(); Check(at.Count==2&&explorer.Bars.Count==1,"Explorer arrived: the Dock wasn't registered");
                bar.Remove();

                explorer=new Explorer { Slow=true }; at.Clear(); bar=make(explorer,Native.ABE_LEFT,at);
                bar.Reserve(72); Check(at.Count==1&&text(at[0])=="0,0,72,1080","Explorer too slow: the Dock wasn't placed");
                Check(explorer.Bars.Count==1,"fixture: the late answer should have registered it");
                bar.Retry(); Check(at.Count==1,"the Dock was moved about while Explorer was busy");
                explorer.Slow=false; bar.Retry(); Check(at.Count==2&&text(at[1])=="0,30,72,1080"&&explorer.Bars.Count==1,"a late answer kept the Dock from ever registering");
                calls=explorer.Calls; bar.Retry(); Check(explorer.Calls==calls,"a registered Dock kept asking");
                bar.Remove();

                explorer=new Explorer { Slow=true }; at.Clear(); bar=make(explorer,Native.ABE_TOP,at);
                bar.Reserve(30); Check(text(at[0])=="0,0,1920,30","Explorer too slow: the menu bar wasn't placed");
                bar.Remove(); Check(explorer.Bars.Count==0,"a late answer left space reserved after quitting");
            }
            finally { AppBar.Shell=shell; AppBar.ShellReady=ready; window.Close(); }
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
