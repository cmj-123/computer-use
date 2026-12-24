using System;
using System.Threading;

namespace ComputerUse.Tests
{
    internal static partial class Runner
    {
        static void FlexibilityTests()
        {
            Test("Natural utterances route to steer, query or queue without prefixes", delegate
            {
                var routed = IntentRouter.Classify("只填黄色格子");
                Equal(NaturalIntent.Steer, routed.Kind);
                Equal(NaturalIntent.Steer, IntentRouter.Classify("不对，换 12V，其他不变").Kind);
                Equal(NaturalIntent.Steer, IntentRouter.Classify("等等，先别点保存").Kind);
                Equal(NaturalIntent.Steer, IntentRouter.Classify("把颜色改成红色").Kind);
                Equal(NaturalIntent.Query, IntentRouter.Classify("做到哪了？").Kind);
                Equal(NaturalIntent.Query, IntentRouter.Classify("刚才那款多少钱").Kind);
                Equal(NaturalIntent.Query, IntentRouter.Classify("为什么还没动").Kind);
                var queue = IntentRouter.Classify("做完这个再打开画图");
                Equal(NaturalIntent.Queue, queue.Kind);
                Equal("打开画图", queue.Body);
                foreach (string filler in new[] { "停止一下视频", "取消订阅", "继续开会", "暂停任务提醒", "我说继续", "好", "改成", "打开微信", "帮我整理文档", "刚才那个窗口" })
                    Equal(NaturalIntent.None, IntentRouter.Classify(filler).Kind);
            });

            Test("Option answers map indices, letters and exact text to option labels", delegate
            {
                var options = new[] { "设计部", "采购部" };
                Equal("采购部", OptionAnswer.Resolve("2", options));
                Equal("设计部", OptionAnswer.Resolve("1", options));
                Equal("采购部", OptionAnswer.Resolve("第二个", options));
                Equal("采购部", OptionAnswer.Resolve("选项 2", options));
                Equal("采购部", OptionAnswer.Resolve("B", options));
                Equal("采购部", OptionAnswer.Resolve("采购部。", options));
                Equal("研发部", OptionAnswer.Resolve("研发部", options));
                Equal("rightPane", OptionAnswer.Resolve("rightPane", null));
                Equal("一", OptionAnswer.Resolve("一", new string[0]));
                Equal("设计部", OptionAnswer.Resolve("1", new[] { "设计部", "采购部" }));
                var ascii = new[] { "leftPane", "rightPane" };
                Equal("rightPane", OptionAnswer.Resolve("2", ascii));
                Equal("b", OptionAnswer.Resolve("b", new[] { "a", "b" }));
            });

            Test("Ask action accepts a bounded options list only", delegate
            {
                var plan = Plan.Parse(@"{""action"":""ask"",""note"":""哪一位？"",""options"":[""设计部"",""采购部""]}");
                Equal(2, plan.Options.Length);
                Equal("采购部", plan.Options[1]);
                var plain = Plan.Parse(@"{""action"":""ask"",""note"":""哪一位？""}");
                IsTrue(plain.Options == null);
                Throws(delegate { Plan.Parse(@"{""action"":""ask"",""note"":""x"",""options"":[""a"",""b"",""c"",""d"",""e"",""f""]}"); });
                Throws(delegate { Plan.Parse(@"{""action"":""ask"",""note"":""x"",""options"":[""123456789012345678901""]}"); });
                Throws(delegate { Plan.Parse(@"{""action"":""ask"",""note"":""x"",""options"":[1]}"); });
                Throws(delegate { Plan.Parse(@"{""action"":""ask"",""note"":""x"",""options"":[]}"); });
                Throws(delegate { Plan.Parse(@"{""action"":""click"",""x"":1,""y"":2,""options"":[""a""]}"); });
            });

            Test("Clarification options render numbered and accept a short answer", delegate
            {
                const string ask = @"{""action"":""ask"",""note"":""Which side?"",""options"":[""leftPane"",""rightPane""]}";
                const string done = @"{""action"":""done"",""note"":""checked""}";
                string last = "";
                LocalSteps(new[] { ask, done }, delegate(Agent agent)
                {
                    agent.InteractiveQuestions = true;
                    var run = agent.StartAsync("核对页面");
                    if (!SpinWait.SpinUntil(() => agent.Asking, 3000)) throw new Exception("Question did not arrive");
                    IsTrue(agent.Question.Contains("Which side?"));
                    IsTrue(agent.QuestionOptions != null && agent.QuestionOptions.Length == 2);
                    Equal("rightPane", agent.QuestionOptions[1]);
                    if (!agent.Answer("2")) throw new Exception("Option answer rejected");
                    if (!run.Wait(3000)) throw new Exception("Answer timed out");
                    IsTrue(agent.Completed);
                }, new ScriptedView(), delegate(string request) { last = request; });
                IsTrue(last.Contains("rightPane"));
                IsFalse(last.Contains("leftPane"));
            });

            Test("Control names tolerate spacing, width and shortcut suffixes only", delegate
            {
                ControlTarget.VerifyName("保存", "保存(S)");
                ControlTarget.VerifyName("保存(S)", "保存");
                ControlTarget.VerifyName("保存", "保 存");
                ControlTarget.VerifyName("保存", "保存：");
                ControlTarget.VerifyName("Save", "Ｓａｖｅ");
                Throws(delegate { ControlTarget.VerifyName("保存", "保存并发送"); });
                Throws(delegate { ControlTarget.VerifyName("保存", "取消"); });
                Equal("保存", ControlTarget.NormalizeName(" 保存（S） "));
                Equal("保存并发送", ControlTarget.NormalizeName("保存并发送(S)"));
            });

            Test("Voice control synonyms stay exact and ignore sentences", delegate
            {
                Equal(VoiceCommand.Stop, VoiceCommands.Parse("停一下"));
                Equal(VoiceCommand.Stop, VoiceCommands.Parse("先停一下。"));
                Equal(VoiceCommand.Pause, VoiceCommands.Parse("暂停下"));
                Equal(VoiceCommand.Resume, VoiceCommands.Parse("接着做"));
                Equal(VoiceCommand.Resume, VoiceCommands.Parse("恢复了"));
                Equal(VoiceCommand.None, VoiceCommands.Parse("停止一下视频"));
                Equal(VoiceCommand.None, VoiceCommands.Parse("继续开会"));
                Equal(VoiceCommand.None, VoiceCommands.Parse("暂停任务提醒"));
            });

            Test("Think notes and batched steps are parsed with strict limits", delegate
            {
                var click = Plan.Parse(@"{""action"":""click"",""x"":10,""y"":20,""target"":""搜索"",""think"":""看到搜索框""}");
                Equal("看到搜索框", click.Think);
                var batch = Plan.Parse(@"{""action"":""plan"",""steps"":[{""action"":""click"",""x"":10,""y"":20,""target"":""输入框"",""think"":""聚焦""},{""action"":""type"",""text"":""hello""},{""action"":""key"",""key"":""enter""}],""note"":""输入并提交""}");
                Equal(3, batch.Steps.Count);
                Equal("click", batch.Steps[0].Action);
                Equal("聚焦", batch.Steps[0].Think);
                Equal("type", batch.Steps[1].Action);
                Equal("key", batch.Steps[2].Action);
                Equal("连续执行 3 步", batch.Describe());
                IsFalse(batch.IsInput);
                Throws(delegate { Plan.Parse(@"{""action"":""click"",""x"":10,""y"":20,""think"":""" + new string('思', 241) + @"""}"); });
                Throws(delegate { Plan.Parse(@"{""action"":""plan"",""steps"":[{""action"":""type"",""text"":""a""}]}"); });
                Throws(delegate { Plan.Parse(@"{""action"":""plan"",""steps"":[{""action"":""type"",""text"":""a""},{""action"":""type"",""text"":""b""},{""action"":""type"",""text"":""c""},{""action"":""type"",""text"":""d""},{""action"":""type"",""text"":""e""}]}"); });
                foreach (string forbidden in new[] { @"""action"":""ask""", @"""action"":""done""", @"""action"":""watch""", @"""action"":""zoom"",""x"":0,""y"":0,""w"":200,""h"":200", @"""action"":""navigate"",""url"":""https://example.org""", @"""action"":""plan"",""steps"":[]" })
                    Throws(delegate { Plan.Parse(@"{""action"":""plan"",""steps"":[{""action"":""type"",""text"":""a""},{" + forbidden + @"}]}"); });
                Throws(delegate { Plan.Parse(@"{""action"":""plan"",""steps"":[{""action"":""type"",""text"":""a""},{""action"":""click"",""x"":1,""y"":2}],""extra"":1}"); });
            });

            Test("Think note flows into the next model request", delegate
            {
                string last = "";
                LocalSteps(new[]
                {
                    @"{""action"":""wait"",""ms"":80,""think"":""firstCheckNote""}",
                    @"{""action"":""done"",""note"":""ok""}"
                }, delegate(Agent agent)
                {
                    if (!agent.StartAsync("核对页面").Wait(3200)) throw new Exception("wait timed out");
                    if (!agent.Completed) throw new Exception("not completed");
                }, new ScriptedView(), delegate(string request) { last = request; });
                IsTrue(last.Contains("firstCheckNote"));
            });

            Test("Mid-task natural speech steers, queues and answers queries without altering state", delegate
            {
                var main = new MainWindow(true);
                try
                {
                    Click(main.island.Mic);
                    main.Recognized("整理表格");
                    Equal("整理表格", main.queue.Active);
                    main.Recognized("只填黄色格子");
                    IsTrue(main.queue.Active.StartsWith("整理表格"));
                    IsTrue(main.queue.Active.EndsWith("只填黄色格子"));
                    Equal(0, main.queue.Count);
                    main.Recognized("做完这个再打开画图");
                    Equal(1, main.queue.Count);
                    Equal(Phase.Thinking, main.phase);
                    string active = main.queue.Active;
                    main.Recognized("做到哪了？");
                    Equal(active, main.queue.Active);
                    Equal(1, main.queue.Count);
                    main.Recognized("刚才那个窗口");
                    Equal(active, main.queue.Active);
                    main.Recognized("没事随便说说");
                    Equal(active, main.queue.Active);
                }
                finally { main.Close(); }
            });
        }
    }
}
