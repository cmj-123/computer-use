using System;
using System.Threading.Tasks;
using System.Threading;
using System.Windows;
using System.IO;
using System.Text.RegularExpressions;

namespace ComputerUse
{
    internal static partial class LiveProbe
    {
        static bool replaceTestWindow;
        static string testAmendment;
        static readonly string TestProfile=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"Public-"+Guid.NewGuid().ToString("N"));
        static int PublicProbe(string goal,bool assisted=false,uint chosen=0,params string[] followUps)
        {
            int exit=1;
            var app=new Application {ShutdownMode=ShutdownMode.OnExplicitShutdown};
            app.Startup+=async delegate {
                var overlay=new AnnotationWindow();
                Agent agent=null;
                TaskBrowser web=null;
                try
                {
                    var cfg=Settings();
                    cfg.VisionMaxWidth=1400;
                    cfg.Mode="independent";
                    if(chosen!=0)
                    {
                        var windows=WindowSurface.Visible(Win32.VirtualScreen,true).FindAll(w=>w.Pid==chosen && AppLaunch.IsApp(w,"edge"));
                        if(windows.Count!=1 || !TaskBrowser.Current(windows[0]).StartsWith("https://")) throw new Exception("Check selection");
                        web=new TaskBrowser(windows[0]);
                    }
                    else
                    {
                        web=new TaskBrowser("edge",TestProfile);
                        await web.Start(CancellationToken.None);
                    }
                    agent=new Agent(cfg,assisted?null:overlay){View=new WindowSource(cfg,web.Window),Web=web,InteractiveQuestions=assisted && chosen==0,ConversationEnabled=true};
                    Win32.EscapePressed+=agent.Stop;
                    Win32.StartEscapeMonitor();
                    agent.BeforeIndependentInput=(p,d,label)=>{
                        if(d.Surface.Root!=web.Window.Root || d.Surface.Pid!=web.Window.Pid || (chosen!=0 && p.Action!="scroll") ||
                            !Regex.IsMatch(p.Action,"^(click|scroll|key|type|move|wait|zoom|mark|label|draw|erase|clear|delayed_capture)$") ||
                            Regex.IsMatch((p.Target??"")+p.Note,"下载|购买|下单|扫码登录|提交订单|注册|付款|发送消息|支付|download|sign in",RegexOptions.IgnoreCase))
                            throw new TargetChanged("仅允许在独立窗口查看公开页面");
                    };
                    agent.IndependentAction+=(p,label)=>Log("ACTION "+p.Action+" "+p.Describe()+(p.Note.Length>0?" · "+p.Note:"")+" → "+label);
                    agent.StateChanged+=(s,t)=>{
                        if(s==Phase.Thinking || s==Phase.Acting || s==Phase.Error || s==Phase.Asking || s==Phase.Done || t.StartsWith("重新定位") || t.StartsWith("重新核对") || t.StartsWith("已找回"))
                            Log(s+" "+t);
                        if(s==Phase.Thinking) Log(Win32.WindowTitle(web.Window.Root));
                        if(s==Phase.Done && !assisted) agent.PublicText=agent.VisibleControls;
                    };
                    var run=agent.StartAsync(goal);
                    long cancelledAt=0, priorCalls=0;
                    while(!run.IsCompleted && agent.Latency.Requests<=30)
                    {
                        if(testAmendment!=null && agent.Latency.Requests>=2 && agent.RequestInFlight)
                        {
                            await Task.Delay(120);
                            if(!agent.RequestInFlight) continue;
                            cancelledAt=Timer.ElapsedMilliseconds;
                            priorCalls=agent.Latency.Requests;
                            if(!agent.Amend(testAmendment)) throw new Exception("Amendment not accepted");
                            testAmendment=null;
                            Log("Amended in-flight task");
                        }
                        if(cancelledAt>0 && agent.Latency.Requests>priorCalls)
                        {
                            Log("First fresh request observed within "+(Timer.ElapsedMilliseconds-cancelledAt)+" ms");
                            cancelledAt=0;
                        }
                        if(assisted && agent.Asking && agent.IsPaused)
                        {
                            string signal=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"resume-"+web.Window.Pid+"-"+Guid.NewGuid().ToString("N"));
                            Log("PAUSED "+signal);
                            while(!run.IsCompleted && !File.Exists(signal)) await Task.Delay(200);
                            if(!run.IsCompleted) agent.Answer("继续");
                        }
                        else await Task.Delay(100);
                    }
                    if(!run.IsCompleted) {agent.Stop();await run;}
                    Log("decisions="+agent.Latency.Requests+" evidence="+agent.VerifiedSignals+" recovery="+agent.RecoveryCount);
                    var ledger = agent.LastMission == null ? null : agent.LastMission.View();
                    if (ledger != null)
                    {
                        Log("LEDGER steps=" + ledger.TotalSteps + " status=" + ledger.Status + " " + agent.LastMission.DeliverySummary());
                        foreach (var row in ledger.Actions) Log("STEP " + row);
                    }
                    Uri current;
                    if(!assisted && Uri.TryCreate(TaskBrowser.Current(web.Window),UriKind.Absolute,out current) && current.Scheme=="https")
                        Log("Page "+current.GetLeftPart(UriPartial.Path));
                    if(agent.Completed && !assisted)
                    {
                        Log("Visible "+agent.PublicText);
                        var path=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"result-"+web.Window.Pid+".png");
                        using(var image=new WindowSurface(web.Window.Root).Capture()) image.Save(path,System.Drawing.Imaging.ImageFormat.Png);
                        Log("Evidence "+path);
                    }
                    if(!agent.Completed || agent.VerifiedSignals==0 || testAmendment!=null || cancelledAt>0) return;
                    if(replaceTestWindow) await ReplacePublicWindow(web);
                    foreach(string next in followUps)
                    {
                        var before=agent.Latency.Requests;
                        var start=Timer.ElapsedMilliseconds;
                        if(!agent.TryContinue(next)) throw new Exception("No prior scope for follow-up");
                        var follow=agent.StartAsync(next);
                        while(!follow.IsCompleted && agent.Latency.Requests-before<=10) await Task.Delay(40);
                        if(!follow.IsCompleted) agent.Stop();
                        await follow;
                        long calls=agent.Latency.Requests-before;
                        Log("follow-up elapsed="+(Timer.ElapsedMilliseconds-start)+" requests="+calls+" evidence="+agent.VerifiedSignals);
                        if(!agent.Completed || (LocalScroll.IsCommand(next)?calls!=0:agent.VerifiedSignals==0)) return;
                        if(replaceTestWindow && web.Lost) return;
                    }
                    exit=0;
                }
                catch(Exception e) { Log("Error "+SafeError(e.Message)); }
                finally
                {
                    if(agent!=null) {Win32.EscapePressed-=agent.Stop;agent.Dispose();}
                    if(web != null && web.Window != null && web.Window.Pid != 0)
                    {
                        try { using (var proc = System.Diagnostics.Process.GetProcessById((int)web.Window.Pid)) if (!proc.HasExited) proc.Kill(); }
                        catch (Exception) { }
                    }
                    Win32.StopEscapeMonitor();
                    overlay.Close();
                    app.Shutdown();
                }
            };
            app.Run();
            return exit;
        }
    }
    internal sealed partial class Agent
    {
        internal string PublicText="";
        internal bool RequestInFlight { get{return realtime.IsConnected;} }
        internal string VisibleControls {get{return cachedHints;}}
    }
}
