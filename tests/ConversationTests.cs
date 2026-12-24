using System;
using System.Threading;

namespace ComputerUse.Tests
{
    internal static partial class Runner
    {
        static void ConversationTests()
        {
            Test("Count corrections also cover incidental links without counting the source page",delegate {
                const string list="当前页面出处 https://example.org/list；出处 https://example.org/a；出处 https://example.org/b；";
                const string request="找四篇，附链接\n用户补充 只需要一篇";
                Func<string,string> check=note=>TaskBrowser.CheckReport(Plan.Parse(Json.Encode(new {action="done",note=note,evidence="entry"})),list,request);
                Equal("",check("https://example.org/list\nA https://example.org/a"));
                IsTrue(check("A https://example.org/a（还有 https://example.org/b）").Length>0);
                Equal(0,TaskBrowser.ResultLimit("第二篇是什么"));
                Equal(2,TaskBrowser.ResultLimit("只看标题，最多两条"));
            });
            Test("Follow-ups carry only recent text in the same scope and service",delegate {
                long ms=0;
                var memory=new Conversation(()=>ms);
                var cfg=new AppSettings{Mode="independent"};
                var windows=new[]{new WindowSurface(IntPtr.Zero)};
                var source=new WindowSource(cfg,windows);
                TaskBrowser web;
                foreach(string request in new[]{"刚才列出的第二项","打开第二篇","请帮我比较这几篇","只保留最近的","继续找一些","open the third"})
                    IsTrue(Conversation.RefersBack(request));
                foreach(string request in new[]{"打开微信","打开第二台显示器","另找一份","不要点第二篇","今天的日程"})
                    IsFalse(Conversation.RefersBack(request));
                for(int i=0;i<5;i++)
                {
                    memory.Remember(cfg,source,windows,null,"task"+i,"answer"+i);
                    IsTrue(memory.Begin(cfg,source,"打开第三篇",out web));
                    memory.CheckFirstFrame(windows,null);
                }
                IsTrue(memory.Hint().Contains("answer4")); IsFalse(memory.Hint().Contains("answer0"));
                bool rejected=false;
                try { memory.CheckFirstFrame(new WindowSurface[0],null); }
                catch(UserError) { rejected=true; }
                IsTrue(rejected);
                ms=180000;
                IsFalse(memory.Begin(cfg,source,"打开第二篇",out web)); Equal("",memory.Hint());
                memory.Remember(cfg,source,windows,null,"test","answer");
                IsFalse(memory.Begin(cfg,new WindowSource(cfg,windows),"刚才",out web));
                memory.Remember(cfg,source,windows,null,"test","answer");
                cfg.Model="another";
                IsFalse(memory.Begin(cfg,source,"刚才",out web));
                memory.Remember(cfg,source,windows,null,"验证码","answer");
                IsFalse(memory.Available);
            });
            Test("Single local scroll never reuses a stale or inferred direction",delegate {
                Equal(-3,LocalScroll.Delta("向上滚动。",0,0));
                Equal(1,LocalScroll.Delta("往下滑一点",0,0));
                Equal(-1,LocalScroll.Delta("再来一点",-3,14999));
                Equal(0,LocalScroll.Delta("再来一点",-3,15000));
                Equal(0,LocalScroll.Delta("再来一点",0,1));
                foreach(string text in new[]{"不要向下滚动","向下滚动后点击","下一个","向上滚动？","scroll down then stop"})
                    IsFalse(LocalScroll.IsCommand(text));
            });
            Test("Browser restoration requires an exact HTTPS page and rejects a different query",delegate {
                var key=TaskBrowser.PageKey("https://example.org?q=abc");
                IsTrue(key!=null && key.Length>10);
                var tab=new TaskBrowser(new WindowSurface(IntPtr.Zero));
                tab.ObservedPage("https://example.org?q=abc");
                IsTrue(tab.OnPage("https://EXAMPLE.org/?q=abc"));
                IsFalse(tab.OnPage("https://example.org/?q=def"));
                Equal(key,TaskBrowser.PageKey("https://EXAMPLE.org/?q=abc"));
                IsFalse(key==TaskBrowser.PageKey("https://example.org/?q=other"));
                IsTrue(TaskBrowser.PageKey("http://example.org")==null && TaskBrowser.PageKey("about:blank")==null);
            });
            Test("In-place amendments cancel a wait, keep observations and refresh the scene",delegate {
                const string wait=@"{""action"":""wait"",""ms"":4500,""remember"":""note73"",""goals"":""查找|检验""}";
                const string done=@"{""action"":""done"",""note"":""ok""}";
                var view=new ScriptedView{Image="obsolete21"};
                string last="";
                LocalSteps(new[]{wait,done},agent=>{
                    bool ready=false;
                    agent.StateChanged+=(p,s)=>{if(p==Phase.Watching && s.Contains("等待应用")) ready=true;};
                    var run=agent.StartAsync("continueTest");
                    IsTrue(SpinWait.SpinUntil(()=>ready,2500));
                    IsFalse(agent.Amend(new string('x',4000)));
                    view.Image="next370";
                    IsTrue(agent.Amend("limit97"));
                    IsTrue(run.Wait(2400));
                    IsTrue(agent.Completed);
                    Equal(0,agent.GoalCount);
                    IsTrue(last.Contains("continueTest") && last.Contains("limit97") && last.Contains("note73"));
                    IsTrue(last.Contains("next370") && !last.Contains("obsolete21"));
                    IsFalse(agent.Amend("late"));
                },view,r=>last=r);
            });
            Test("Amending a paused task keeps its queue, pause and generation boundary",delegate {
                var main=new MainWindow(true);
                try
                {
                    Click(main.island.Mic);
                    main.Recognized("帮我找论文");
                    main.Recognized("排队，打开画图");
                    main.Recognized("暂停");
                    var old=main.queue.Generation;
                    main.island.Input.Text="补充，只看综述";
                    main.SendDraft(false);
                    Equal(Phase.Paused,main.phase);
                    IsTrue(main.queue.Active.EndsWith("只看综述"));
                    Equal(1,main.queue.Count);
                    main.Recognized("继续",old);
                    Equal(Phase.Paused,main.phase);
                    main.Recognized("继续",main.queue.Generation);
                    Equal(Phase.Thinking,main.phase);
                }
                finally { main.Close(); }
            });
        }
    }
}
