using System;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace ComputerUse
{
    internal static partial class LiveProbe
    {
        // Exercise production switches without starting a sampler, sending a
        // model request or inspecting the contents of an existing window.
        static async Task<int> DefaultBrowserCheck()
        {
            var session=new BrowserSession();
            var web=session.Create("edge","在网上搜索公开资料");
            string url="https://example.org/#computer-use-"+Guid.NewGuid().ToString("N");
            using(var stop=new CancellationTokenSource(18000))
            try
            {
                await web.Navigate(url,stop.Token,stop.Token.ThrowIfCancellationRequested);
                var w=web.Window;
                if(web.Private || BrowserMode.PrivateWindow(w) || TaskBrowser.PageKey(TaskBrowser.Current(w))!=TaskBrowser.PageKey(url))
                    throw new Exception("Production URL not confirmed");
                var next=session.Create("edge","再看刚才的资料");
                await next.Navigate(url,stop.Token,stop.Token.ThrowIfCancellationRequested);
                if(next.Window.Root!=w.Root || next.Window.Pid!=w.Pid) throw new Exception("Lost production window");
                Log("PASS default Edge normal window and exact page reused, no screenshots or model");
                return 0;
            }
            catch(Exception error) { Log("FAIL "+SafeError(error.Message)); return 1; }
            finally
            {
                var w=web.Window;
                if(w!=null && w.Matches() && w.Title.StartsWith("Example Domain - ") &&
                    TaskBrowser.PageKey(TaskBrowser.Current(w))==TaskBrowser.PageKey(url) && w.Matches())
                    CloseTestWindow(w.Root,0x10,IntPtr.Zero,IntPtr.Zero);
            }
        }

        static async Task<int> BrowserModeCheck(string brand="edge")
        {
            // Only close windows of the process we created with a unique profile.
            uint owner=0;
            using(var limit=new CancellationTokenSource(70000))
            try
            {
                var token=limit.Token;
                string exe=AppLaunch.Executable(brand);
                var session=new BrowserSession(TestProfile);
                string ordinary=TaskBrowser.Arguments(brand,false,TestProfile);
                using(var p=Process.Start(new ProcessStartInfo(exe,ordinary+"--new-window about:blank"){UseShellExecute=false}))
                    owner=(uint)p.Id;
                Func<WindowSurface[]> windows=()=>WindowSurface.Visible(Win32.VirtualScreen,true).Where(w=>w.Pid==owner &&
                    w.Kind.StartsWith("Chrome_WidgetWin") && w.Bounds.Width>400).ToArray();
                await Until(()=>windows().Length==1 && windows()[0].Title.StartsWith("about:blank"),12500,"initial "+brand);
                var original=windows()[0];
                Func<WindowSurface,bool> blankPage=w=>TaskBrowser.Blank(new WindowSurface(w.Root),TaskBrowser.Current(w));
                var blank=session.Create(brand,"打开浏览器");
                await blank.Start(token);
                if(blank.Window.Root==original.Root || blank.Window.Pid!=owner || BrowserMode.PrivateWindow(blank.Window))
                    throw new Exception("Fresh window with existing PID");
                Log("PASS normal launch on existing PID");
                var normal=session.Create(brand,"在网上搜索资料");
                await normal.Navigate("https://example.org/",token,token.ThrowIfCancellationRequested);
                if(normal.Window.Pid!=owner || BrowserMode.PrivateWindow(normal.Window)) throw new Exception("First website");
                var next=session.Create(brand,"用普通浏览器搜索资料");
                await next.Navigate("https://example.com/",token,token.ThrowIfCancellationRequested);
                if(next.Window.Root!=normal.Window.Root || !blankPage(original))
                    throw new Exception("Next URL did not reuse task window");
                Log("PASS task window reused with separate tab, existing blank untouched");
                var same=session.Create(brand,"搜索资料");
                await same.Navigate("https://example.com/",token,token.ThrowIfCancellationRequested);
                if(same.Window.Root!=next.Window.Root || same.Window.Title!=next.Window.Title)
                    throw new Exception("Same URL opened twice");
                Log("PASS same page retained");
                var source=new WindowSource(new AppSettings(),same.Window){TaskRoot=same.Window.Root};
                using(var capture=source.Capture())
                {
                    if(capture.ForegroundTitle.Contains("Example Domain") ||
                        capture.Bitmap.GetPixel(100,20).ToArgb()!=System.Drawing.Color.FromArgb(225,230,237).ToArgb())
                        throw new Exception("Browser frame exposed to model");
                    var frame=new ScreenFrame(capture.DataUrl,capture.ForegroundTitle,capture.Area,DateTime.UtcNow){Surfaces=capture.Surfaces};
                    bool complete;
                    var hints=WindowHints.Describe(frame,token.ThrowIfCancellationRequested,out complete,true,same);
                    if(!complete || hints.Contains("可切换标签") || !hints.Contains("Example Domain"))
                        throw new Exception("Unrelated tabs included or page content lost");
                }
                Log("PASS toolbar masked and unrelated tab hints withheld");
                var incognito=session.Create(brand,"打开隐私浏览器");
                if(!incognito.Private) throw new Exception("Explicit private mode lost");
                await incognito.Start(token);
                if(incognito.Window.Pid!=owner || !BrowserMode.PrivateWindow(incognito.Window))
                    throw new Exception("Private window not recognized");
                Log("PASS explicit private window "+incognito.Window.Title);
                var scope=new AppLaunch.Workspace { App=brand,Arguments=ordinary+"--new-window about:blank",Accept=w=>w.Pid==owner };
                var main=await AppLaunch.LocalWindow(brand,token,null,scope,false);
                if(main.Pid!=owner || BrowserMode.WindowMode(main)!=false || main.Root==incognito.Window.Root ||
                    BrowserMode.Accept(incognito.Window,null,false) || !BrowserMode.Accept(incognito.Window,true,false))
                    throw new Exception("Direct open selected private browser");
                Log("PASS direct open ignores private window");
                var again=session.Create(brand,"不要用隐私浏览器，用浏览器搜索资料");
                await again.Navigate("https://example.org/",token,token.ThrowIfCancellationRequested);
                if(again.Window.Pid!=owner || BrowserMode.PrivateWindow(again.Window) || again.Window.Root!=normal.Window.Root ||
                    !blankPage(incognito.Window)) throw new Exception("Normal after private");
                Log("PASS normal task after private, private window untouched");
                using(Process.Start(new ProcessStartInfo(exe,ordinary+"about:blank"){UseShellExecute=false})) {}
                await Until(()=>blankPage(again.Window),6500,"user switched tab");
                var fresh=session.Create(brand,"再找几篇论文");
                await fresh.Navigate("https://example.com/",token,token.ThrowIfCancellationRequested);
                if(fresh.Window.Pid!=owner || fresh.Window.Root==again.Window.Root || !blankPage(again.Window))
                    throw new Exception("Unrelated tab taken over");
                Log("PASS changed tab left alone");
                string fixture=System.IO.Path.Combine(TestProfile,"storage-check.html");
                System.IO.File.WriteAllText(fixture,"<!doctype html><title>Checking</title><script>document.title=localStorage.getItem('cu-check')?'CU-Returning':'CU-Fresh';localStorage.setItem('cu-check','yes');</script>");
                foreach(var step in new[]{"Fresh","Returning","Private"})
                {
                    var prior=windows();
                    string args=TaskBrowser.Arguments(brand,step=="Private",TestProfile)+"--new-window \""+new Uri(fixture).AbsoluteUri+"\"";
                    using(Process.Start(new ProcessStartInfo(exe,args){UseShellExecute=false})) {}
                    string label="CU-"+(step=="Private"?"Fresh":step);
                    await Until(()=>windows().Any(w=>!prior.Any(b=>b.Root==w.Root) && w.Title.StartsWith(label) &&
                        BrowserMode.WindowMode(w)==(step=="Private")),5500,"storage "+step);
                }
                Log("PASS ordinary windows share test site storage, private storage is separate");
                return 0;
            }
            catch(Exception e)
            {
                Log("FAIL "+SafeError(e.Message));
                foreach(var w in WindowSurface.Visible(Win32.VirtualScreen,true).Where(x=>x.Pid==owner))
                    Log("Test window "+w.Title+" "+w.Root+" address="+TaskBrowser.Current(w));
                return 1;
            }
            finally
            {
                for(int i=0;owner!=0 && i<6;i++)
                {
                    var open=WindowSurface.Visible(Win32.VirtualScreen,true).Where(x=>x.Pid==owner && BrowserMode.MainWindow(x,brand)).ToArray();
                    if(open.Length==0) break;
                    foreach(var w in open)
                        if(WindowSurface.Owner(w.Root)==owner) CloseTestWindow(w.Root,0x10,IntPtr.Zero,IntPtr.Zero);
                    Thread.Sleep(180);
                }
            }
        }
    }
}
