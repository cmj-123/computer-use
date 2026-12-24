using System;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace ComputerUse
{
    internal static partial class LiveProbe
    {
        [DllImport("user32.dll", EntryPoint="PostMessageW")]
        static extern bool CloseTestWindow(IntPtr hwnd, uint message, IntPtr w, IntPtr l);

        // Fault injection between two autonomous requests, restricted to our
        // own disposable public browser. Never attach to a login session.
        static async Task ReplacePublicWindow(TaskBrowser web)
        {
            var old=new WindowSurface(web.Window.Root);
            Uri page;
            if(web.ReadOnly || old.Pid!=web.Window.Pid || !old.Matches() ||
               !TaskBrowser.Address(TaskBrowser.Current(old),out page) ||
               TaskBrowser.PageKey(page.AbsoluteUri)!=web.Page)
                throw new Exception("Cannot verify public test page");
            string args=TaskBrowser.Arguments("edge",web.Private,TestProfile)+"--new-window \""+page.AbsoluteUri+"\"";
            using(Process.Start(new ProcessStartInfo(AppLaunch.Executable("edge"),args){UseShellExecute=false})) {}
            for(int i=0;i<48;i++)
            {
                await Task.Delay(250);
                var next=WindowSurface.Visible(Win32.VirtualScreen,true).Where(x=>x.Pid==old.Pid &&
                    x.Root!=old.Root && x.Kind==old.Kind && TaskBrowser.PageKey(TaskBrowser.Current(x))==web.Page).ToArray();
                if(next.Length!=1 || !next[0].Matches()) continue;
                if(!old.Matches() || TaskBrowser.PageKey(TaskBrowser.Current(old))!=web.Page ||
                   !CloseTestWindow(old.Root,0x10,IntPtr.Zero,IntPtr.Zero))
                    throw new Exception("Original test window changed");
                for(int j=0;j<30 && !web.Lost;j++) await Task.Delay(100);
                if(!web.Lost) throw new Exception("Original window still open");
                Log("Original test window closed, same page in replacement");
                return;
            }
            throw new Exception("No exact replacement in isolated browser");
        }
    }
}
