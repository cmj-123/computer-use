using System;
using System.Drawing;
using System.Threading;

namespace ComputerUse.Tests
{
    internal static partial class Runner
    {
        static void ClarificationTests()
        {
            Test("Verification excludes OCR coordinates and requires named button intent",delegate {
                string text=Ocr.EvidenceText("本帧文字中心\n[725,340] 采购部 8467\n");
                IsTrue(text.Contains("8467")); IsFalse(text.Contains("725"));
                string rows=Ocr.EvidenceText("[172,326] 王明\n[172,732] 王明\n[529,319] 设计部\n[529,724] 采购部\n[901,313] 3152\n[900,718] 8467",260);
                IsTrue(rows.Contains("王明 采购部 8467")); IsFalse(rows.Contains("采购部 3152"));
                bool blocked=false;
                try { ControlTarget.VerifyName(null,"发送",50); }
                catch(TargetChanged) { blocked=true; }
                IsTrue(blocked);
                ControlTarget.VerifyName("发送","发送",50);
                ControlTarget.VerifyName(null,"",50);
            });
            Test("Window routing uses user answers without turning a question into an instruction",delegate {
                var queue=new TaskQueue();
                queue.Submit("查看浏览器",false);
                queue.Finish(false,"是要打开微信吗？",true);
                queue.Submit("订单页",false);
                IsFalse(queue.Active.Contains("微信"));
                IsTrue(AppRouter.Rank(queue.Active,"Chrome_WidgetWin_1","订单页 - Microsoft Edge")<100000);
            });
            const string ask = @"{""action"":""ask"",""note"":""选左侧还是右侧？"",""goals"":""读取|定位"",""remember"":""ref735""}";
            const string done = @"{""action"":""done"",""stage"":2,""note"":""已核对""}";
            Test("Invalid actions are discarded and given just one fresh decision",delegate {
                const string wrong=@"{""action"":""right_click"",""target"":""oops"",""x"":20,""y"":20}";
                foreach(bool recover in new[]{true,false})
                    LocalSteps(new[]{wrong,recover?done:wrong},agent=>{
                        int sent=0;
                        agent.IndependentAction+=(p,label)=>sent++;
                        IsTrue(agent.StartAsync("核对页面").Wait(3200));
                        Equal(recover,agent.Completed); Equal(0,sent);
                        Equal(2L,agent.Latency.Requests);
                    },new ScriptedView());
            });
            Test("Ask waits, retains stage and memory, resumes only on post-answer pixels",delegate {
                var view = new ScriptedView { Image = "beforeXYZ" };
                string last = "";
                LocalSteps(new [] { ask, done },delegate(Agent agent) {
                    agent.InteractiveQuestions=true;
                    var run=agent.StartAsync("核对项目");
                    if(!SpinWait.SpinUntil(()=>agent.Asking,3000)) throw new Exception("Question did not arrive");
                    IsFalse(agent.Answer("  "));
                    IsFalse(agent.Answer(new string('a',4000)));
                    Thread.Sleep(220);
                    Equal(1L,agent.Latency.Requests);
                    view.Image="afterXYZ";
                    if(!agent.Answer("rightPane")) throw new Exception("Reply was rejected");
                    if(!run.Wait(3000)) throw new Exception("Answer timed out, requests="+agent.Latency.Requests);
                    if(!agent.Completed) throw new Exception("Agent did not finish");
                    Equal(2,agent.GoalCount);
                    foreach(var part in new[]{"rightPane","ref735","afterXYZ"})
                        if(!last.Contains(part)) throw new Exception("Missing "+part);
                    IsFalse(last.Contains("beforeXYZ")); IsFalse(agent.Answer("late"));
                },view,request=>last=request);
            });
            Test("Repeated misses ask without input and Stop discards the outstanding question",delegate {
                const string click=@"{""action"":""click"",""x"":30,""y"":40,""target"":""完成""}";
                LocalSteps(new [] {click,click},delegate(Agent agent) {
                    agent.InteractiveQuestions=true;
                    int sent=0;
                    agent.IndependentAction+=(p,label)=>sent++;
                    var run=agent.StartAsync("点击完成");
                    IsTrue(SpinWait.SpinUntil(()=>agent.Asking,3500));
                    IsTrue(agent.Question.Contains("哪个"));
                    agent.Stop();
                    IsTrue(run.Wait(1500)); IsFalse(agent.Completed); IsFalse(agent.Asking);
                    Equal("",agent.Question); IsFalse(agent.Answer("late")); Equal(0,sent);
                },new ScriptedView());
            });
            Test("Island replies by text and explicit speech; stale speech and bystanders ignored",delegate {
                var main=new MainWindow(true);
                try
                {
                    Click(main.island.Mic);
                    main.Recognized("查找项目");
                    long old=main.queue.Generation;
                    main.Agent_StateChanged(Phase.Asking,"哪个？");
                    main.Recognized("回答，昨天",old);
                    main.Recognized("旁边的人在说话");
                    main.Recognized("排队，整理文件");
                    Equal(Phase.Asking,main.phase);
                    main.Recognized("回答，今天",main.queue.Generation);
                    Equal(Phase.Thinking,main.phase);
                    IsTrue(main.queue.Active.EndsWith("今天"));
                    main.Agent_StateChanged(Phase.Asking,"哪个窗口？");
                    main.island.Input.Text="左边";
                    Click(main.island.Mic);
                    IsTrue(main.queue.Active.EndsWith("左边")); Equal(1,main.queue.Count);
                    main.FinishPreview(true);
                    Equal("整理文件",main.queue.Active);
                }
                finally {main.Close();}
            });
            Test("Drag destination changes invalidate a stable source and unrelated movement is ignored",delegate {
                using(var img=new Bitmap(480,288))
                using(var g=Graphics.FromImage(img))
                {
                    g.Clear(Color.White);
                    var a=new ScreenFrame("a","",Rectangle.Empty,DateTime.UtcNow){Scene=new SceneMap(img)};
                    g.FillRectangle(Brushes.Black,380,226,10,10);
                    var b=new ScreenFrame("b","",Rectangle.Empty,DateTime.UtcNow){Scene=new SceneMap(img)};
                    var drag=Plan.Parse(@"{""action"":""drag"",""x"":100,""y"":100,""x2"":800,""y2"":800}");
                    IsTrue(Agent.ChangedNear(a,b,drag,100,100));
                    IsFalse(Agent.ChangedNear(a,b,Plan.Parse(@"{""action"":""click"",""x"":100,""y"":100}"),100,100));
                }
                Throws(delegate { Plan.Parse(@"{""action"":""click"",""target"":"" "",""x"":1,""y"":1}"); });
                Throws(delegate { Plan.Parse(@"{""action"":""type"",""target"":""button"",""text"":""abc""}"); });
            });
        }
    }
}
