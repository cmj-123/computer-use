using System;
using System.Linq;
using System.Windows;
using System.Threading.Tasks;
using System.Text.RegularExpressions;

namespace ComputerUse
{
    internal static partial class LiveProbe
    {
        static async Task<int> LookupCheck()
        {
            using(var model=new ModelClient(Settings()))
            using(var stop=new System.Threading.CancellationTokenSource(12000))
            {
                foreach(string phrase in new[]{"去闲鱼找一下电机","去 GitHub 搜索开源绘图工具","在维基百科上查找行星"})
                {
                    var service=OpenIntent.LookupService(phrase);
                    if(String.IsNullOrEmpty(service)) return 2;
                    var policy=await OpenIntent.Decide(model,phrase,service,false,stop.Token);
                    Log("Text-only classification "+service+" public="+policy.PublicApp+" model="+policy.FromModel);
                    if(!policy.PublicApp || !policy.FromModel) return 3;
                }
                return 0;
            }
        }

        // Submit via the same floating bar as ordinary use. The verifier can veto
        // an unexpected scope but cannot supply the agent a target or next step.
        static int IslandFlow(bool lookup)
        {
            int result=1;
            var app=new Application {ShutdownMode=ShutdownMode.OnExplicitShutdown};
            app.Startup+=async delegate {
                var cfg=Settings();
                cfg.Mode="independent";
                cfg.VisionMaxWidth=1400;
                var main=new MainWindow(false,false,cfg);
                var agent=main.TestAgent;
                agent.Browsers=new BrowserSession(TestProfile);
                TestPad pad=null;
                TaskBrowser web=null;
                try
                {
                    main.Show();
                    main.island.More.IsEnabled=false;
                    int asked=0, writes=0, seen=0;
                    bool invalid=false, controlHint=false,planned=false;
                    string report="",controls="";
                    string goal=lookup ? "请在网上查找两篇近期的大语言模型论文，来源限 arXiv。给出标题和各自的原文链接。" :
                        "在 Computer Use Test 窗口，把蓝色数字填入输入框，点击完成并检查是否验证成功。";
                    if(lookup)
                    {
                        if(OpenIntent.SearchBrowser(goal)==null) throw new Exception("Public route unavailable");
                    }
                    else
                    {
                        pad=new TestPad(cfg,"--native-pad");
                        await Until(()=>pad.Ready(false),4500,"native background form");
                        var candidates=AppRouter.Resolve(goal,null,new WindowSurface[0]);
                        if(candidates.Length!=1 || candidates[0].Root!=pad.Surface.Root) throw new Exception("Unexpected routing before test");
                    }
                    agent.BeforeIndependentInput=(p,d,label)=>{
                        if(!d.Surface.Isolated || (lookup ? web==null || d.Surface.Root!=web.Window.Root : d.Surface.Root!=pad.Surface.Root) ||
                            !Regex.IsMatch(p.Action,@"^(click|scroll|type|key)$") ||
                            Regex.IsMatch((p.Target??"")+p.Note,"下载|购买|注册|付款|支付|发送消息|download|sign in",RegexOptions.IgnoreCase))
                            throw new Exception("Unexpected test input");
                        if(p.WritesText) writes++;
                    };
                    agent.StateChanged+=(phase,text)=>{
                        if(phase==Phase.Seeing || phase==Phase.Thinking)
                        {
                            var source=agent.View as WindowSource;
                            if(web==null) web=agent.Web;
                            if(lookup && web!=null && web.Window==null && phase==Phase.Thinking && seen==0)
                            { planned=true; return; }
                            if(source==null || source.Targets.Length!=1 ||
                                (lookup ? !planned || web==null || web.ReadOnly || web.Private || web.Window==null ||
                                    BrowserMode.PrivateWindow(web.Window) || web.Window.Root!=source.Targets[0].Root :
                                    source.Targets[0].Root!=pad.Surface.Root))
                            { invalid=true; agent.Stop(); return; }
                            if(seen++==0) Log("First observation scoped to "+(lookup?"task browser":"native form"));
                        }
                        if(phase==Phase.Asking) asked++;
                        if(phase==Phase.Done) { report=text; controls=agent.VisibleControls; }
                        if(phase==Phase.Acting || phase==Phase.Watching)
                            controlHint|=agent.VisibleControls.Contains("按钮完成") && agent.VisibleControls.Contains("输入框");
                        if(phase==Phase.Error || phase==Phase.Asking || phase==Phase.Done || phase==Phase.Acting || text.StartsWith("重新定位"))
                            Log(phase+" "+SafeError(text));
                    };
                    main.island.Input.Text=goal;
                    main.SendDraft(false);
                    await Until(()=>!main.queue.Running || asked>0 || agent.Latency.Requests>12,90000,"floating bar");
                    Log("phase="+main.phase+" questions="+asked+" requests="+agent.Latency.Requests+" recoveries="+agent.RecoveryCount);
                    if(invalid || seen==0 || !agent.Completed || asked!=0 || main.phase!=Phase.Done)
                        throw new Exception("Task did not finish autonomously");
                    if(lookup)
                    {
                        var urls=Regex.Matches(report,@"https://arxiv\.org/abs/\d{4}\.\d{4,5}(?:v\d+)?").Cast<Match>().Select(m=>m.Value).Distinct().ToArray();
                        if(urls.Length!=2 || urls.Any(url=>!controls.Contains("出处 "+url+"；")) || agent.VerifiedSignals==0)
                            throw new Exception("Expected two distinct visible sources");
                        Log("PASS public search from floating bar with two matching source URLs");
                        if(!agent.HasContext) throw new Exception("Missing follow-up context");
                        var before=agent.Latency.Requests;
                        var started=Timer.ElapsedMilliseconds;
                        main.island.Input.Text="只给我第二篇的链接";
                        main.SendDraft(false);
                        await Until(()=>!main.queue.Running || asked>0,15000,"local source reply");
                        if(invalid || asked!=0 || !agent.Completed || main.phase!=Phase.Done ||
                            !report.Contains(urls[1]) || report.Contains(urls[0]) || agent.VerifiedSignals==0 || agent.Latency.Requests!=before)
                            throw new Exception("Link did not resolve locally");
                        Log("PASS second link rechecked in "+(Timer.ElapsedMilliseconds-started)+" ms, zero requests");
                        main.island.Input.Text="换第二篇，只核对这一篇，返回题目和链接。";
                        main.SendDraft(false);
                        await Until(()=>!main.queue.Running || asked>0,45000,"ordered follow-up");
                        if(invalid || asked!=0 || !agent.Completed || main.phase!=Phase.Done ||
                            !report.Contains(urls[1]) || report.Contains(urls[0]) || agent.VerifiedSignals==0)
                            throw new Exception("Second item identity changed");
                        Log("PASS second result matched the original second URL, total requests="+agent.Latency.Requests);
                    }
                    else
                    {
                        if(!pad.Complete || writes!=1 || !controlHint)
                            throw new Exception("Native readback failed. writes="+writes+" controls="+controlHint+" complete="+pad.Complete);
                        Log("PASS native readback, automatic window, controls, one write");
                    }
                    result=0;
                }
                catch(Exception error) { Log("FAIL "+SafeError(error.Message)); }
                finally
                {
                    if(main.queue.Running) main.TestStop();
                    if(web!=null && !web.ReadOnly && !web.Lost && web.Window!=null && WindowSurface.Owner(web.Window.Root)==web.Window.Pid)
                        CloseTestWindow(web.Window.Root,0x10,IntPtr.Zero,IntPtr.Zero);
                    if(pad!=null) pad.Dispose();
                    main.Close(); app.Shutdown();
                }
            };
            app.Run();
            return result;
        }
    }
}
