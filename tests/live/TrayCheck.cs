using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using Forms=System.Windows.Forms;

namespace ComputerUse
{
    internal static partial class LiveProbe
    {
        static int TrayCheck()
        {
            var app=new Application {ShutdownMode=ShutdownMode.OnExplicitShutdown};
            var test=new Window {Width=180,Height=100,ShowActivated=false,ShowInTaskbar=false,Title="Tray activation check"};
            int result=1;
            app.Startup+=async delegate {
                using(var icon=new Forms.NotifyIcon {Icon=System.Drawing.SystemIcons.Information,Text="Probe"+Guid.NewGuid().ToString("N").Substring(0,10)})
                {
                    try
                    {
                        icon.Click+=delegate { test.Show(); };
                        icon.Visible=true;
                        await Task.Delay(1300);
                        using(var stop=new CancellationTokenSource(3000))
                        {
                            bool invoked=await Task.Run(()=>TrayActivation.TryInvoke(icon.Text.ToLowerInvariant(),stop.Token,Log));
                            await Task.Delay(500);
                            Log("Tray invoked="+invoked+" window="+test.IsVisible);
                            if(invoked && test.IsVisible) result=0;
                        }
                    }
                    catch(Exception e) { Log("Tray failed "+e.GetType().Name); }
                    finally { icon.Visible=false; test.Close(); app.Shutdown(result); }
                }
            };
            app.Run();
            return result;
        }
    }
}