using System;
using System.Drawing;
using System.Threading;

namespace ComputerUse.Tests
{
    internal static partial class Runner
    {
        static void RoutingTests()
        {
            Test("Overlapping window titles, app suffix and quoted fragments",delegate {
                IsTrue(AppRouter.Covers("读取蓝图工作台","蓝图工作台","蓝图"));
                IsFalse(AppRouter.Covers("读取蓝图工作台和蓝图","蓝图工作台","蓝图"));
                IsTrue(AppRouter.Rank("在蓝图工作台中看图","custom","轴承图 - 蓝图工作台")>=100000);
                Equal(-1,AppRouter.Rank("输入蓝图工作台","custom","轴承图 - 蓝图工作台"));
                Equal(1,AppRouter.Choose("在 Edge 的“报价”页面查看",new[]{"收件箱 - Edge","最新报价单 - Edge"},0,true));
            });
            Test("Ordinal references preserve displayed order across a differently sorted page",delegate {
                const string a="https://example.org/abc", b="https://example.org/xyz";
                var links=Conversation.Sources("1. first "+b+"\n2. second "+a,"出处 "+a+"；出处 "+b+"；");
                Equal(a,Conversation.Referent("换第二篇",links));
                Equal(b,Conversation.Referent("再看第一篇",links));
                Equal(null,Conversation.Referent("不要第二篇",links));
                Equal(null,Conversation.Referent("对比第一篇和第二篇",links));
                Equal(null,Conversation.Referent("打开第三篇",links));
                Equal(0,Conversation.Sources("1. "+b+"\n2. "+a,"出处 "+b+"；").Length);
                IsTrue(Conversation.RefersBack("换第二篇"));
                IsTrue(Conversation.RefersBack("只给我第二篇的链接"));
                IsFalse(Conversation.RefersBack("只给我天气预报"));
                IsFalse(Conversation.RefersBack("看看这个窗口"));
                Equal(null,AppLaunch.Single("打开第二篇"));
                Equal(null,AppLaunch.Single("打开这个链接"));
                Equal(a,Conversation.LinkReply("只给我第二篇的链接",a,"出处 "+a+"；").Note);
                Equal(null,Conversation.LinkReply("只给我第二篇的链接",a,"出处 "+b+"；"));
                Equal(null,Conversation.LinkReply("打开第二篇的链接",a,"出处 "+a+"；"));
                Equal(null,Conversation.LinkReply("给我第二篇的链接和题目",a,"出处 "+a+"；"));
                Equal(null,Conversation.LinkReply("第二篇的链接",a,"出处 "+a+"2；"));
            });
            Test("Different documents with the same app use the original active window, never a random one",delegate {
                var titles=new[]{"计划 - Excel","预算 - Excel"};
                Equal(1,AppRouter.Choose("看看 Excel 的总数",titles,1,true));
                Equal(-1,AppRouter.Choose("看看 Excel 的总数",titles,-1,true));
                Equal(-1,AppRouter.Choose("比较两个 Excel",titles,1,true));
                Equal(-1,AppRouter.Choose("在 Excel 删除内容",titles,1,true));
                Equal(-1,AppRouter.Choose("另一个 Excel",titles,1,true));
                Equal(-1,AppRouter.Choose("点击删除",titles,1,false));
                Equal(-1,AppRouter.Choose("看看预算",new[]{"预算","预算"},1,false));
                Equal(1,AppRouter.Choose("看看当前窗口",new[]{"预算","预算"},1,false));
            });
            Test("Context follows the original draft through queue and replacement",delegate {
                var a=new WindowSurface(IntPtr.Zero);
                var b=new WindowSurface(IntPtr.Zero);
                var q=new TaskQueue();
                q.Submit("A",false,a);
                q.Submit("B",false,b);
                q.Submit("C",true,a);
                IsTrue(q.Origin==a && q.Finish(false,"") && q.Origin==a);
                IsTrue(q.Finish(true,"") && q.Origin==b);
                IsFalse(q.Finish(true,"")); IsTrue(q.Origin==null);
            });
            Test("Reply fragments disambiguate only the original title candidates",delegate {
                var titles=new[]{"上海项目部 - 订单系统","杭州项目部 - 订单系统"};
                Equal(1,AppRouter.Choose("查看订单系统\n用户补充 杭州",titles,0,true));
                Equal(-1,AppRouter.Choose("查看订单系统\n用户补充 项目部",titles,0,true));
                Equal(-1,AppRouter.Choose("查看订单系统\n用户补充 宁波",titles,0,true));
            });
            Test("Explicit document stems, browser brands, calculator and current window phrases",delegate {
                Equal(1,AppRouter.Rank("看下周的工单","Notepad","*下周的工单.txt - 记事本"));
                Equal(1,AppRouter.Rank("查物料明细","XLMAIN","物料明细.xlsx - Excel"));
                Equal(1,AppRouter.Rank("读季度总结","OpusApp","季度总结.docx - Word"));
                Equal(-1,AppRouter.Rank("在 Edge 看订单","Chrome_WidgetWin_1","订单 - Google Chrome"));
                IsTrue(AppRouter.Rank("在计算器算一下","ApplicationFrameWindow","计算器")>=0);
                foreach(string text in new[]{"帮我点击确定","看一下当前页面","读一下这个文档","scroll this tab"})
                    IsTrue(AppRouter.RefersToCurrent(text));
            });
            Test("Normal search shares the default browser profile and never adds private flags",delegate {
                foreach(string app in new[]{"edge","chrome"})
                {
                    Equal("",TaskBrowser.Arguments(app,false));
                    Equal(app=="edge"?"--inprivate ":"--incognito ",TaskBrowser.Arguments(app,true));
                    string isolated=TaskBrowser.Arguments(app,false,@"C:\test profile");
                    IsTrue(isolated.Contains("--user-data-dir=\"C:\\test profile\""));
                    IsFalse(isolated.Contains("inprivate") || isolated.Contains("incognito"));
                }
            });
            Test("Only explicit mode instructions choose private browsing",delegate {
                foreach(var request in new[]{"用隐私浏览器搜索桥梁设计","打开无痕窗口","请用 Edge 的 InPrivate 窗口搜索行星",
                    "打开 Chrome 无痕模式","在隐身窗口里搜索气温","open an incognito window","用私密窗口搜索论文"})
                    IsTrue(BrowserMode.Requested(request)==true);
                foreach(var request in new[]{"去商城找一下电机","不要用隐私浏览器，搜索大模型论文","别开无痕窗口","打开普通浏览器",
                    "用浏览器搜索隐私保护","搜索“无痕模式”是什么意思","找三篇隐私计算论文","用 Chrome 查隐身模式怎么开"})
                    IsFalse(BrowserMode.Requested(request)==true);
                Equal("edge",OpenIntent.SearchBrowser("用隐私窗口搜索桥梁设计"));
                Equal("chrome",OpenIntent.SearchBrowser("用 Chrome 的无痕模式搜索资料"));
                Equal("edge",OpenIntent.SearchBrowser("不要开隐私窗口，帮我在网上查一下天气"));
                Equal("edge",AppLaunch.Single(OpenIntent.Normalize("打开无痕浏览器")));
                Equal("chrome",AppLaunch.Single(OpenIntent.Normalize("请打开 Chrome 无痕窗口")));
                Equal("github",OpenIntent.WebName(OpenIntent.Normalize("用无痕浏览器打开 GitHub")));
                Equal(null,OpenIntent.SearchBrowser("在当前网页搜索无痕模式"));
            });
            Test("Private follow-ups stay scoped without changing the next normal request",delegate {
                IsTrue(BrowserMode.Compatible("只给我第二篇的链接",true));
                IsFalse(BrowserMode.Compatible("再找三篇机器学习论文",true));
                IsFalse(BrowserMode.Compatible("继续，用普通窗口搜索桥梁",true));
                IsFalse(BrowserMode.Compatible("继续，用无痕窗口搜索桥梁",false));
                IsTrue(BrowserMode.Compatible("再找三篇机器学习论文",false));
                IsTrue(BrowserMode.PrivateTitle("about:blank - [InPrivate] - Microsoft\u200b Edge"));
                IsTrue(BrowserMode.PrivateTitle("Page - Incognito - Google Chrome"));
                IsFalse(BrowserMode.PrivateTitle("InPrivate 工作方式 - 个人 - Microsoft\u200b Edge"));
                IsFalse(BrowserMode.PrivateTitle("普通网页 - 用户配置 1 - Microsoft Edge"));
            });
            Test("Unexpected tab switches are blocked while assistant-initiated changes retain prior task tabs",delegate {
                var browser=new TaskBrowser(new WindowSurface(IntPtr.Zero));
                var initial=new[]{1,2,3};
                var other=new[]{4,5,6};
                IsTrue(browser.TaskTab(initial,true));
                IsFalse(browser.TaskTab(other,false));
                bool blocked=false;
                try {browser.TaskTab(other,true);}
                catch(UserError) {blocked=true;}
                IsTrue(blocked);
                browser.Clicked(true);
                IsTrue(browser.TaskTab(other,true));
                IsTrue(browser.TaskTab(initial,false));
            });
            Test("Public lookup opens a task window independent of site",delegate {
                Equal("示例商城",OpenIntent.LookupService("去示例商城找一下电机"));
                Equal("资料站",OpenIntent.LookupService("在资料站上帮我查找零件"));
                Equal(null,OpenIntent.LookupService("在我的邮件里查找零件"));
                Equal(null,OpenIntent.LookupService("在当前页面搜索电机"));
                foreach(string task in new[]{"帮我在网上查一下潮汐表","用浏览器搜索桥梁设计","找三篇大模型论文","search the web for CAD tutorials","上网搜一下焊锡熔点"})
                    Equal("edge",OpenIntent.SearchBrowser(task));
                Equal("chrome",OpenIntent.SearchBrowser("用 Chrome 搜索电机参数"));
                foreach(string task in new[]{"在当前网页找三篇论文","从文件夹找一下论文","只在本地搜索论文","查找已经打开的窗口","搜索微信聊天记录","查看浏览器历史记录","在 Word 搜索论文","不要联网找论文","从收藏夹查找官网","在这一个标签页查找论文"})
                    Equal(null,OpenIntent.SearchBrowser(task));
            });
            Test("Small misses can use a unique visible label only in the same window",delegate {
                var map=new ControlMap();
                IntPtr w=(IntPtr)12;
                var miss=new Point(128,98);
                map.Add(w,new Rectangle(100,100,60,24),"查找");
                Equal(new Point(130,112),map.Adjust(w,miss,"查找"));
                Equal(miss,map.Adjust((IntPtr)18,miss,"查找"));
                Equal(miss,map.Adjust(w,miss,null));
                Equal(miss,map.Adjust(w,miss,"删除"));
                Equal(Point.Empty,map.Adjust(w,Point.Empty,"查找"));
                map.Add(w,new Rectangle(100,70,60,30),"取消");
                Equal(miss,map.Adjust(w,miss,"查找"));
                map.Add(w,new Rectangle(210,200,60,24),"查找");
                Equal(new Point(128,125),map.Adjust(w,new Point(128,125),"查找"));
            });
            Test("Desktop hints leave private and malformed button names out",delegate {
                Equal("确定",ControlMap.SafeLabel(" 确定 "));
                foreach(string s in new[]{"密钥","Bearer x","abc@example.org","123456","a\nb","https://example.org","token"})
                    Equal("",ControlMap.SafeLabel(s));
            });
            Test("Unfounded permission claims get one fresh observation before a hand-off",delegate {
                foreach(var note in new[]{"我没有权限操作","请指定哪个窗口或控件","未找到这个页面"})
                {
                    string ask=Json.Encode(new {action="ask",note=note});
                    LocalSteps(new[]{ask,@"{""action"":""done"",""note"":""已核对""}"},a=>{
                        a.InteractiveQuestions=true;
                        IsTrue(a.StartAsync("核对窗口内容").Wait(4500));
                        IsTrue(a.Completed && !a.Asking);
                        Equal(1,a.RecoveryCount); Equal(2L,a.Latency.Requests);
                    },new ScriptedView());
                }
            });
            Test("A refusal marked done is rechecked and never counted as a completed task",delegate {
                const string blocked=@"{""action"":""done"",""note"":""我没有权限操作这个窗口""}";
                foreach(bool recover in new[]{true,false})
                    LocalSteps(new[]{blocked,recover?@"{""action"":""done"",""note"":""核对通过""}":blocked},a=>{
                        a.InteractiveQuestions=true;
                        IsTrue(a.StartAsync("核对界面").Wait(3500));
                        Equal(recover,a.Completed); Equal(2L,a.Latency.Requests);
                    },new ScriptedView());
            });
            Test("Repeat handoff is bounded and stays interruptible",delegate {
                const string ask=@"{""action"":""ask"",""note"":""哪个窗口？""}";
                LocalSteps(new[]{ask,ask},a=>{
                    a.InteractiveQuestions=true;
                    var run=a.StartAsync("看看订单");
                    IsTrue(SpinWait.SpinUntil(()=>a.Asking,3200));
                    Equal(2L,a.Latency.Requests);
                    a.Stop(); IsTrue(run.Wait(1200)); IsFalse(a.Completed);
                },new ScriptedView());
            });
            Test("Real access denials, login and ambiguous choices do not trigger speculative retries",delegate {
                var progress=new TaskProgress("看看报价");
                IsFalse(progress.RecheckQuestion("没有访问权限","拒绝访问"));
                IsFalse(progress.RecheckQuestion("哪个窗口需要登录？",""));
                IsFalse(progress.RecheckQuestion("设计部还是采购部？",""));
                IsFalse(progress.RecheckQuestion("同名窗口选哪个窗口？",""));
                IsTrue(progress.RecheckQuestion("哪个窗口？",""));
                IsFalse(progress.RecheckQuestion("哪个窗口？",""));
            });
        }
    }
}
