using System;
namespace ComputerUse.Tests
{
    internal static partial class Runner
    {
        static void WorkflowTests()
        {
            ClarificationTests();
            ConversationTests();
            WebLaunchTests();
            Test("Deliberation is scoped to official Flash and never executes reasoning",delegate {
                var config=new AppSettings();
                using(var model=new ModelClient(config))
                {
                    var body=new System.Collections.Generic.Dictionary<string,object>{{"temperature",0.0}};
                    model.ConfigureThinking(body,true);
                    Equal("low",body["reasoning_effort"]);
                    IsTrue(Json.Encode(body).Contains("enabled"));
                    IsFalse(body.ContainsKey("temperature"));
                    body.Clear();
                    model.ConfigureThinking(body,false);
                    IsTrue(Json.Encode(body).Contains("disabled"));
                    config.BaseUrl="https://api.deepseek.com.example";
                    body.Clear();
                    model.ConfigureThinking(body,true);
                    Equal(0,body.Count);
                }
            });
            Test("Stalled paths can revise goals without losing verified context",delegate {
                var p=new TaskProgress("比较候选");
                IsTrue(p.Reason);
                var attempt=Plan.Parse(@"{""action"":""wait"",""ms"":100,""goals"":""查看|比较"",""remember"":""候选甲"",""expect"":""页面加载""}");
                Equal("页面加载",attempt.Expected);
                p.Observe(attempt);
                IsFalse(p.Reason);
                p.Observe(attempt);
                IsTrue(p.Reason);
                p.Observe(Plan.Parse(@"{""action"":""click"",""x"":25,""y"":78,""goals"":""核对|换来源|比较"",""stage"":2}"));
                Equal("2/3 · 换来源",p.Caption);
                IsTrue(p.Hint().Contains("候选甲"));
                IsFalse(p.Reason);
                p.Failed("未生效");
                IsTrue(p.Reason);
            });
            Test("Alternating actions on recurring frames replan, changed frames and resume clear the block",delegate {
                var p=new TaskProgress("验证");
                var a=Plan.Parse(@"{""action"":""click"",""x"":5,""y"":1}");
                var b=Plan.Parse(@"{""action"":""click"",""x"":9,""y"":2}");
                var x=new ScreenFrame("x","",System.Drawing.Rectangle.Empty,DateTime.UtcNow);
                var y=new ScreenFrame("y","",System.Drawing.Rectangle.Empty,DateTime.UtcNow);
                for(int i=0;i<2;i++) { IsFalse(p.Looping(a,x)); p.Executed(a,x); p.Executed(b,y); }
                IsTrue(p.Looping(a,x)); IsFalse(p.Looping(a,y));
                p.ResetPath(); IsFalse(p.Looping(a,x));
            });
            Test("Model tool selection rejects arbitrary launches and cannot escape a pinned view",delegate {
                // open accepts installed/known application names at runtime;
                // protocol validation still forbids commands, paths and extra fields.
                Throws(delegate { Plan.Parse(@"{""action"":""open"",""app"":""cmd /c calc""}"); });
                Throws(delegate { Plan.Parse(@"{""action"":""open"",""app"":""C:////Windows////System32////cmd.exe""}"); });
                Throws(delegate { Plan.Parse(@"{""action"":""open"",""app"":""浏览器"",""url"":""x""}"); });
                Equal("Visual Studio Code", Plan.Parse(@"{""action"":""open"",""app"":""Visual Studio Code""}").Text);
                Equal("微信", Plan.Parse(@"{""action"":""open"",""app"":""微信""}").Text);
                var progressive = new TaskProgress("任意措辞的任务");
                IsFalse(progressive.Monitor);
                progressive.Observe(Plan.Parse(@"{""action"":""watch""}"));
                IsFalse(progressive.Monitor);
                progressive.Observe(Plan.Parse(@"{""action"":""watch"",""monitor"":true}"));
                IsTrue(progressive.Monitor);
                var steady = new TaskProgress("帮我持续观察价格变化");
                IsFalse(steady.Monitor);
                var view=new ScriptedView();
                LocalSteps(new[]{@"{""action"":""open"",""app"":""浏览器""}",@"{""action"":""done""}"},delegate(Agent a){
                    IsTrue(a.StartAsync("核对标题").Wait(4500));
                    IsTrue(a.Completed && a.View==view && a.RecoveryCount==1);
                },view);
            });
            Test("App names, tray aliases and Chinese drop intent",delegate {
                Equal("visual studio code",String.Join(",",AppLaunch.RequestedApps("打开 Visual Studio Code，然后查找设置")));
                Equal("微信,画图",String.Join(",",AppLaunch.RequestedApps("打开微信，再打开画图")));
                var pair=AppLaunch.RequestedApps("请打开微信和计算器");
                Equal("微信,计算器",String.Join(",",pair));
                IsTrue(AppLaunch.OnlyLaunches("请打开微信和计算器",pair));
                IsFalse(AppLaunch.OnlyLaunches("请打开微信和计算器，然后读出结果",pair));
                Equal(0,AppLaunch.RequestedApps("不要打开微信").Length);
                IsTrue(TrayActivation.Matches("微信","Weixin"));
                IsFalse(TrayActivation.Matches("微信","企业微信"));
                IsFalse(TrayActivation.Matches("微信","微信支付"));
                IsTrue(IndependentInput.ExplicitDrop("分别拖放到文件夹和 Drop123","Drop123"));
                IsFalse(IndependentInput.ExplicitDrop("别拖放到 Drop123","Drop123"));
            });
            Test("Goals preserve facts, reject absent evidence and clear on new task",delegate {
                var progress=new TaskProgress("读取编号，然后填表");
                progress.Observe(Plan.Parse(@"{""action"":""click"",""x"":3,""y"":2,""goals"":""核对|填表"",""stage"":1,""remember"":""编号 7312""}"));
                IsTrue(progress.Caption.Contains("1/2")); IsTrue(progress.Hint().Contains("7312"));
                var final=Plan.Parse(@"{""action"":""done"",""note"":""已核对"",""stage"":2,""evidence"":""Verified""}");
                string problem;
                IsFalse(progress.Verify(final,"Pending",null,out problem));
                IsTrue(progress.Verify(final,"Verified",null,out problem));
                IsFalse(new TaskProgress("new").Hint().Contains("7312"));
                Throws(delegate { Plan.Parse(@"{""action"":""done"",""stage"":99}"); });
                Throws(delegate { Plan.Parse(@"{""action"":""click"",""x"":1,""y"":1,""evidence"":""fake""}"); });
            });
            Test("Finite task rechecks a stalled watch automatically",delegate {
                LocalSteps(new [] { @"{""action"":""watch""}", @"{""action"":""done""}" },delegate(Agent agent) {
                    var running=agent.StartAsync("核对页面");
                    IsTrue(running.Wait(4200)); IsTrue(agent.Completed); Equal(1,agent.RecoveryCount);
                },new ScriptedView());
            });
            Test("Unverified final claims cause a fresh check and bounded failure",delegate {
                string wrong=@"{""action"":""done"",""evidence"":""unseen""}";
                LocalSteps(new [] {wrong,wrong,wrong},delegate(Agent agent) {
                    var running=agent.StartAsync("核对页面");
                    IsTrue(running.Wait(4000)); IsFalse(agent.Completed); Equal(3L,agent.Latency.Requests);
                },new ScriptedView());
            });
        }
    }
}
