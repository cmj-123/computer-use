using System;
using System.Linq;
using System.Threading;
using System.Windows;

namespace ComputerUse
{
    internal static partial class LiveProbe
    {
        static int WeChatCheck()
        {
            int exit=1;
            var app=new Application {ShutdownMode=ShutdownMode.OnExplicitShutdown};
            app.Startup+=async delegate {
                var main=new MainWindow(false,false,new AppSettings {Mode="independent",SpeechEnabled=false,ApiKey="",BaseUrl="http://127.0.0.1:1"});
                try
                {
                    main.Show();
                    if(InstalledApps.Find("微信",CancellationToken.None)==null) throw new Exception("Missing WeChat shortcut");
                    var before=WindowSurface.Visible(Win32.VirtualScreen,true,true).FirstOrDefault(w=>AppLaunch.IsApp(w,"微信"));
                    Log("Start menu resolved, minimized="+(before!=null && WindowSurface.IsIconic(before.Root)));
                    foreach(string command in new[]{"打开微信","请帮我打开 WeChat。"})
                    {
                        var timer=System.Diagnostics.Stopwatch.StartNew();
                        main.island.Input.Text=command;
                        main.SendDraft(false);
                        await Until(()=>!main.queue.Running,12500,"local launch");
                        var after=WindowSurface.Visible(Win32.VirtualScreen,true).FirstOrDefault(w=>AppLaunch.IsApp(w,"微信"));
                        if(main.phase!=Phase.Done || after==null || !after.Matches() || (before!=null && before.Root!=after.Root))
                            throw new Exception("Window verification failed "+main.phase);
                        before=after;
                        Log("PASS local WeChat visible, same handle, elapsed="+timer.ElapsedMilliseconds);
                    }
                    main.island.Input.Text="打开不存在的测试应用xyz9000";
                    main.SendDraft(false);
                    await Until(()=>!main.queue.Running,4000,"missing app");
                    if(main.phase!=Phase.Error) throw new Exception("Missing app fallback");
                    Log("PASS unknown app surfaced error");
                    exit=0;
                }
                catch(Exception ex) { Log("FAIL "+ex.GetType().Name+" "+SafeError(ex.Message)); }
                finally { main.Close();app.Shutdown(exit); }
            };
            app.Run();
            return exit;
        }
    }
}