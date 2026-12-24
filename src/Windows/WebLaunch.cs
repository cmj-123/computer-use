using System;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NativeUia;

namespace ComputerUse
{
    internal static class WebLaunch
    {
        internal static bool Matches(Uri target,string value)
        {
            if(String.IsNullOrWhiteSpace(value)) return false;
            Uri actual;
            if(!Uri.TryCreate(value.Contains("://")?value:"https://"+value,UriKind.Absolute,out actual)
                || actual.Scheme!="https" || actual.UserInfo!="" || !actual.IsDefaultPort) return false;
            if(target.Query.Length==0) return actual.AbsolutePath==target.AbsolutePath && actual.Query=="" &&
                (actual.Host==target.Host || (target.Host.StartsWith("www.") && actual.Host==target.Host.Substring(4)));
            if(actual.Host!=target.Host && !(target.Host=="www.bing.com" && actual.Host=="cn.bing.com")) return false;
            if(actual.AbsolutePath!=target.AbsolutePath) return false;
            var pairs=actual.Query.TrimStart('?').Split('&');
            return target.Query.Substring(1).Split('&').All(required=>{
                var key=required.Split('=')[0]+"=";
                return pairs.Count(p=>p.StartsWith(key,StringComparison.Ordinal))==1 &&
                    pairs.Any(p=>Uri.UnescapeDataString(p.Replace("+"," "))==Uri.UnescapeDataString(required.Replace("+"," ")));
            });
        }

        static bool Verify(WindowSurface window,Uri target)
        {
            try
            {
                var client=ControlTarget.CreateClient();
                var doc=WindowHints.Content(client,window);
                if(doc==null) return false;
                var url=doc.GetCurrentPattern(10002) as IUIAutomationValuePattern;
                if(url!=null && Matches(target,url.CurrentValue)) return true;
                var box=WindowHints.Box(doc);
                var root=client.ElementFromHandle(window.Root);
                var edits=root.FindAll(TreeScope.TreeScope_Descendants,client.CreatePropertyCondition(30003,50004));
                for(int i=0;i<Math.Min(12,edits.Length);i++)
                {
                    var e=edits.GetElement(i);
                    if(e.CurrentIsOffscreen!=0 || e.CurrentIsPassword!=0 || e.CurrentProcessId!=window.Pid ||
                        WindowHints.Box(e).Bottom>box.Top+2) continue;
                    var address=e.GetCurrentPattern(10002) as IUIAutomationValuePattern;
                    if(address!=null && Matches(target,address.CurrentValue)) return true;
                }
            }
            catch(System.Runtime.InteropServices.COMException) {}
            catch(InvalidCastException) {}
            return false;
        }

        static WindowSurface[] Browsers()
        {
            return WindowSurface.Visible(Win32.VirtualScreen,true).Where(w=>
                (w.Kind=="MozillaWindowClass" || BrowserMode.MainWindow(w,"edge") || BrowserMode.MainWindow(w,"chrome")) &&
                BrowserMode.WindowMode(w)==false).ToArray();
        }

        internal static async Task<WindowSurface> Open(Uri url,bool front,CancellationToken token)
        {
            var before=Browsers();
            if(url.Query.Length==0)
            {
                foreach(var existing in before)
                {
                    token.ThrowIfCancellationRequested();
                    if(await Task.Run(()=>Verify(existing,url),token) && existing.Matches())
                    {
                        token.ThrowIfCancellationRequested();
                        return existing;
                    }
                }
            }
            token.ThrowIfCancellationRequested();
            try
            {
                using(Process.Start(new ProcessStartInfo(url.AbsoluteUri) {UseShellExecute=true,
                    WindowStyle=front?ProcessWindowStyle.Normal:ProcessWindowStyle.Minimized})) {}
            }
            catch(System.ComponentModel.Win32Exception) { throw new UserError("无法打开网页，请检查系统默认浏览器。"); }
            var timer=Stopwatch.StartNew();
            do
            {
                await Task.Delay(160,token);
                foreach(var w in Browsers())
                {
                    if(w.Root!=Win32.GetForegroundWindow() && before.Any(b=>b.Root==w.Root && b.Title==w.Title)) continue;
                    if(await Task.Run(()=>Verify(w,url),token) && w.Matches()) return w;
                }
            } while(timer.ElapsedMilliseconds<5500);
            return null;
        }
    }
}
