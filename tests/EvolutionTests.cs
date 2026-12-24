using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Drawing = System.Drawing;

namespace ComputerUse.Tests
{
    internal static partial class Runner
    {
        static void EvolutionTests()
        {
            Test("TaskProgress is keyword-neutral and reports structured limits", delegate
            {
                var keywordTask = new TaskProgress("帮我持续观察价格变化并盯着直到通知我");
                IsFalse(keywordTask.Monitor);
                IsTrue(keywordTask.Hint().Contains("自行判断"));
                IsFalse(keywordTask.Hint().Contains("复杂任务"));
                var simple = new TaskProgress("打开计算器");
                IsTrue(simple.Hint().Contains("自行判断"));
                var goalPlan = Plan.Parse(@"{""action"":""wait"",""ms"":80,""goals"":""核对当前状态|完成任务"",""stage"":1}");
                var dynamic = new TaskProgress("任意一句完全不含关键词的请求");
                dynamic.Observe(goalPlan);
                Equal(2, dynamic.Goals.Length);
                IsTrue(dynamic.Caption.Contains("1/2"));
                IsFalse(dynamic.Monitor);
                dynamic.Observe(Plan.Parse(@"{""action"":""watch""}"));
                IsFalse(dynamic.Monitor);
                dynamic.Observe(Plan.Parse(@"{""action"":""watch"",""monitor"":true}"));
                IsTrue(dynamic.Monitor);
                dynamic.Revise("新的目标");
                IsFalse(dynamic.Monitor);
                Equal(0, dynamic.Goals.Length);
                Throws(delegate { Plan.Parse(@"{""action"":""watch"",""monitor"":""yes""}"); });

                var limit = new TaskProgress("核对并报告");
                limit.Evidence = "已核对编号 7312";
                for (int i = 0; i < 4; i++) limit.Failed("尝试失败 " + i);
                string message = "";
                try { limit.Failed("最后一次"); } catch (UserError error) { message = error.Message; }
                IsTrue(message.Contains("多次尝试仍未成功"));
                IsTrue(message.Contains("已核对证据") && message.Contains("7312"));
                IsTrue(message.Contains("先核对最新画面") && message.Contains("卡点"));
            });

            Test("TaskState Revise preserves evidence, marks unclear effects and reports blocked delivery", delegate
            {
                var state = new TaskState("保存并核对文档", "只使用界面", "看到已保存状态");
                var plan = Plan.Parse(@"{""action"":""click"",""x"":10,""y"":20,""goals"":""确认窗口|保存文档|核对结果"",""stage"":2,""precondition"":""窗口可见"",""expect"":""已保存""}");
                state.ApplyPlan(plan);
                Equal(SubtaskStatus.Done, state.View().Subtasks[0].Status);
                state.BeginAction(plan, null, DateTime.UtcNow);
                state.CompleteAction(StepResult.Succeeded("已点击保存", "标题：已保存", true));
                Equal("标题：已保存", state.View().Subtasks[1].Evidence);
                var beforeActions = state.View().Actions.Count;
                state.Revise("保存并核对文档\n用户补充 只保存为 PDF", "只保存为 PDF");
                var revised = state.View();
                IsTrue(revised.Goal.Contains("只保存为 PDF"));
                Equal("只保存为 PDF", revised.LatestInstruction);
                Equal(3, revised.Subtasks.Count);
                Equal(SubtaskStatus.Done, revised.Subtasks[0].Status);
                Equal("标题：已保存", revised.Subtasks[1].Evidence);
                IsTrue(revised.Status == MissionStatus.Replanning);
                IsTrue(revised.LastResult.Contains("修改/补充"));
                Equal(beforeActions, revised.Actions.Count);
                IsTrue(state.Brief().Contains("最新用户指令"));
                IsTrue(state.Brief().Contains("只保存为 PDF"));

                var unclearPlan = Plan.Parse(@"{""action"":""click"",""x"":5,""y"":6}");
                state.BeginAction(unclearPlan, null, DateTime.UtcNow);
                state.CompleteAction(StepResult.Unverified("未观察到可见变化"));
                IsTrue(state.View().EffectUnclear);
                IsTrue(state.Brief().Contains("可能已生效但尚未确认"));
                IsTrue(state.Brief().Contains("不要重复有副作用的操作"));
                state.Stop();
                Equal(MissionStatus.Stopped, state.View().Status);

                var blocked = new TaskState("下载报告并核对链接", "只读公开信息", "列出两条链接");
                var goalPlan = Plan.Parse(@"{""action"":""click"",""x"":1,""y"":2,""goals"":""打开页面|核对链接"",""stage"":1}");
                blocked.ApplyPlan(goalPlan);
                blocked.BeginAction(goalPlan, null, DateTime.UtcNow);
                blocked.CompleteAction(StepResult.Succeeded("已打开页面", "标题：页面已加载", true));
                blocked.ApplyPlan(Plan.Parse(@"{""action"":""wait"",""ms"":80,""goals"":""打开页面|核对链接"",""stage"":2}"));
                IsFalse(blocked.NoteFailure(goalPlan, null, "目标不可用"));
                IsFalse(blocked.NoteFailure(goalPlan, null, "目标不可用"));
                IsTrue(blocked.NoteFailure(goalPlan, null, "目标不可用"));
                Equal(MissionStatus.Blocked, blocked.View().Status);
                var report = blocked.BlockReport("重试达到上限");
                IsTrue(report.Contains("重试达到上限") && report.Contains("卡点"));
                IsTrue(report.Contains("已完成") && report.Contains("打开页面") && report.Contains("标题：页面已加载"));
                IsTrue(report.Contains("未完成") && report.Contains("核对链接"));
                IsTrue(report.Contains("已验证动作 1 个"));
                IsTrue(report.Contains("先核对画面") || report.Contains("先确认"));
                IsTrue(blocked.CompletionIssue().Contains("受阻") || blocked.CompletionIssue().Contains("失败"));
                var delivery = blocked.DeliverySummary();
                IsTrue(delivery.Contains("已验证") && delivery.Contains("页面已加载"));
                IsTrue(delivery.Contains("未验证"));
                IsTrue(delivery.Contains("未完成"));
            });

            Test("Memory commands write, list, correct, forget, clear and reject secrets", delegate
            {
                string dir = Path.Combine(Path.GetTempPath(), "cu-memory-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(dir);
                try
                {
                    string file = Path.Combine(dir, "memory.json");
                    var memory = new UserMemory(file);
                    string reply = "";
                    IsTrue(MemoryCommands.TryHandle("记住：回答简洁，先核对再操作，引用来源链接", memory, out reply));
                    IsTrue(reply.Contains("已记住偏好 [m1]"));
                    Equal(1, memory.Count);
                    IsTrue(MemoryCommands.TryHandle("以后汇总资料时列出链接和推荐理由", memory, out reply));
                    IsTrue(reply.Contains("已记住偏好 [m2]"));
                    Equal(2, memory.Count);
                    IsTrue(MemoryCommands.TryHandle("查看记忆", memory, out reply));
                    IsTrue(reply.Contains("[m1]") && reply.Contains("回答简洁") && reply.Contains("推荐理由"));
                    IsTrue(MemoryCommands.TryHandle("修改记忆 m2 汇总资料时给出两个链接和简要理由", memory, out reply));
                    IsTrue(reply.Contains("已更新记忆 [m2]"));
                    IsTrue(memory.List()[1].Text.Contains("两个链接"));
                    IsTrue(MemoryCommands.TryHandle("以后改为回答只用英文并保持简短", memory, out reply));
                    IsTrue(reply.Contains("已更新记忆"));
                    Equal(2, memory.Count);
                    bool hasEnglish = false, hasOld = false;
                    foreach (var entry in memory.List())
                    {
                        if (entry.Text.Contains("英文")) hasEnglish = true;
                        if (entry.Text.Contains("说明理由") || entry.Text == "回答简洁，先核对再操作，引用来源链接") hasOld = true;
                    }
                    IsTrue(hasEnglish);
                    IsFalse(hasOld);

                    IsTrue(MemoryCommands.TryHandle("记住：查找 GitHub 项目时优先中文说明并附链接", memory, out reply));
                    IsTrue(MemoryCommands.TryHandle("忘记关于 GitHub 的记忆", memory, out reply));
                    IsTrue(reply.Contains("已忘记 1 条"));
                    IsFalse(memory.ForPrompt("在 GitHub 找项目").Contains("优先中文说明"));

                    int before = memory.Count;
                    IsTrue(MemoryCommands.TryHandle("记住：我的 API key 是 sk-abcdefgh12345678", memory, out reply));
                    IsTrue(reply.Contains("不会写入长期记忆"));
                    Equal(before, memory.Count);
                    IsTrue(MemoryCommands.TryHandle("记住我的偏好：明天上午先处理这家客户的合同", memory, out reply));
                    IsTrue(memory.Count > before);

                    var loaded = new UserMemory(file);
                    Equal(memory.Count, loaded.Count);
                    IsTrue(MemoryCommands.TryHandle("清空记忆", memory, out reply));
                    IsTrue(reply.Contains("已清空"));
                    Equal(0, memory.Count);
                    Equal(0, new UserMemory(file).Count);
                    IsFalse(MemoryCommands.TryHandle("查看这个页面的价格", memory, out reply));
                    IsFalse(MemoryCommands.TryHandle("帮我记住这个窗口的位置并继续", memory, out reply));
                    File.WriteAllText(file, "{broken");
                    Equal(0, new UserMemory(file).Count);
                }
                finally { try { Directory.Delete(dir, true); } catch (Exception) { } }
            });

            Test("MemoryWindow and MainWindow expose view, edit, delete and clear", delegate
            {
                string dir = Path.Combine(Path.GetTempPath(), "cu-memory-ui-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(dir);
                try
                {
                    var memory = new UserMemory(Path.Combine(dir, "memory.json"));
                    var window = new MemoryWindow(memory);
                    try
                    {
                        window.Reload();
                        Equal(0, window.CountShown);
                        window.EditorText = "报告里先给结论再给依据";
                        IsTrue(window.AddFromEditor());
                        Equal(1, memory.Count);
                        window.EditorText = "报告里先给结论、依据和下一步";
                        window.SelectIndex(0);
                        window.EditorText = "报告里先给结论、依据和下一步";
                        IsTrue(window.UpdateSelected());
                        IsTrue(memory.List()[0].Text.Contains("下一步"));
                        window.SelectIndex(0);
                        IsTrue(window.DeleteSelected());
                        Equal(0, memory.Count);
                        window.EditorText = "记住不要在无关窗口点击";
                        IsTrue(window.AddFromEditor());
                        Equal(1, window.ClearAll());
                        Equal(0, memory.Count);
                    }
                    finally { window.Close(); }

                    var main = new MainWindow(true, false, null, memory);
                    try
                    {
                        main.island.Input.Text = "记住：整理资料时按时间倒序并注明来源";
                        main.SendDraft(false);
                        Equal(1, memory.Count);
                        IsTrue(memory.List()[0].Text.Contains("按时间倒序"));
                        Equal("", main.island.Input.Text);
                    }
                    finally { main.Close(); }
                }
                finally { try { Directory.Delete(dir, true); } catch (Exception) { } }
            });

            Test("Memory context is relevant, persistent across sessions, corrected and removed", delegate
            {
                string dir = Path.Combine(Path.GetTempPath(), "cu-memory-agent-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(dir);
                string file = Path.Combine(dir, "memory.json");
                try
                {
                    var memory = new UserMemory(file);
                    memory.Add("回答简洁并在给出建议时说明理由", "preference");
                    memory.Add("查找 GitHub 项目时优先星标多且近期活跃的仓库", "habit", "GitHub");
                    var view = new ScriptedView { Image = PngDataUrl(41) };

                    PlannerInput first = null, second = null;
                    int calls = 0;
                    var planner = new ScriptedPlanner(delegate(PlannerInput input)
                    {
                        calls++;
                        if (calls == 1) { first = input; return Plan.Parse(@"{""action"":""wait"",""ms"":100}"); }
                        second = input;
                        return Plan.Parse(@"{""action"":""done"",""note"":""已核对表格列名"",""memory"":""以后汇总时先给结论再给链接""}");
                    });
                    var agent = ClosureAgent(view, planner, NewCaptureDir());
                    agent.Memory = memory;
                    IsTrue(agent.StartAsync("核对这份表格的列名").Wait(6000));
                    IsTrue(agent.StartAsync("核对这份表格的列名").Wait(6000));
                    IsTrue(agent.Completed);
                    IsTrue(first.StateContext.Contains("回答简洁并在给出建议时说明理由"));
                    IsFalse(first.StateContext.Contains("星标多"));
                    IsTrue(first.StateContext.Contains("优先于这些旧记忆"));
                    IsTrue(first.StateContext.Contains("最新用户指令") || first.StateContext.Contains("目标："));
                    Equal(3, memory.Count);

                    // New session (fresh UserMemory + fresh Agent) retrieves persisted scoped and global entries.
                    var persisted = new UserMemory(file);
                    PlannerInput github = null, unrelated = null;
                    int githubCalls = 0, unrelatedCalls = 0;
                    var githubPlanner = new ScriptedPlanner(delegate(PlannerInput input)
                    {
                        githubCalls++;
                        if (githubCalls == 1) { github = input; return Plan.Parse(@"{""action"":""wait"",""ms"":100}"); }
                        return Plan.Parse(@"{""action"":""done"",""note"":""已核对""}");
                    });
                    var agent2 = ClosureAgent(new ScriptedView { Image = PngDataUrl(42) }, githubPlanner, NewCaptureDir());
                    agent2.Memory = new UserMemory(file);
                    IsTrue(agent2.StartAsync("在 GitHub 找有趣的机器人项目").Wait(6000));
                    IsTrue(agent2.Completed);
                    IsTrue(github.StateContext.Contains("星标多"));
                    IsTrue(github.StateContext.Contains("星标多"));
                    IsTrue(github.StateContext.Contains("回答简洁"));
                    IsTrue(github.StateContext.Contains("以后汇总时先给结论"));

                    var unrelatedPlanner = new ScriptedPlanner(delegate(PlannerInput input)
                    {
                        unrelatedCalls++;
                        if (unrelatedCalls == 1) { unrelated = input; return Plan.Parse(@"{""action"":""wait"",""ms"":100}"); }
                        return Plan.Parse(@"{""action"":""done"",""note"":""已核对""}");
                    });
                    var agent3 = ClosureAgent(new ScriptedView { Image = PngDataUrl(43) }, unrelatedPlanner, NewCaptureDir());
                    agent3.Memory = persisted;
                    IsTrue(agent3.StartAsync("算一下这个月的水电费").Wait(6000));
                    IsFalse(unrelated.StateContext.Contains("星标多"));

                    // Correction replaces the conflicting old preference; deletion removes scoped entries.
                    string reply = "";
                    IsTrue(MemoryCommands.TryHandle("以后改为回答只用英文并保持一句", persisted, out reply));
                    IsTrue(reply.Contains("已更新记忆"));
                    string after = persisted.ForPrompt("核对表格列名");
                    IsTrue(after.Contains("英文"));
                    IsFalse(after.Contains("说明理由"));
                    IsTrue(MemoryCommands.TryHandle("忘记关于 GitHub 的习惯", persisted, out reply));
                    IsTrue(MemoryCommands.TryHandle("忘记关于 GitHub 的习惯", persisted, out reply));
                    IsFalse(persisted.ForPrompt("在 GitHub 找机器人项目").Contains("星标多"));
                    IsTrue(MemoryCommands.TryHandle("清空记忆", persisted, out reply));
                    Equal("", new UserMemory(file).ForPrompt("任何任务"));
                }
                finally { try { Directory.Delete(dir, true); } catch (Exception) { } }
            });

            Test("Agent stops at the wall-clock limit with a structured block report", delegate
            {
                var planner = new ScriptedPlanner(delegate(PlannerInput input)
                {
                    return Plan.Parse(@"{""action"":""wait"",""ms"":100,""goals"":""第一步|第二步"",""stage"":1,""note"":""等待""}");
                });
                var agent = ClosureAgent(new ScriptedView { Image = PngDataUrl(51) }, planner, NewCaptureDir());
                agent.TaskTimeLimit = TimeSpan.FromMilliseconds(240);
                string errorText = "";
                agent.StateChanged += delegate(Phase state, string text) { if (state == Phase.Error) errorText = text; };
                IsTrue(agent.StartAsync("需要很久的任务").Wait(5000));
                IsFalse(agent.Completed);
                Equal(MissionStatus.Blocked, agent.LastMission.View().Status);
                IsTrue(agent.LastMission.View().BlockedReason.Contains("超过时间上限"));
                IsTrue(errorText.Contains("超过时间上限") && errorText.Contains("卡点"));
                IsTrue(errorText.Contains("未完成") || errorText.Contains("第一步"));
                IsTrue(errorText.Contains("已验证动作"));
                IsTrue(planner.Calls >= 1);
            });

            Test("Amending a running task updates state while preserving verified progress", delegate
            {
                var view = new ClosureView { Title = "文档 - 未保存", Image = PngDataUrl(61) };
                var settings = ClosureSettings();
                settings.Mode = "independent";
                var agent = new Agent(settings, null) { View = view, InteractiveQuestions = false };
                var box = new Agent[] { agent };
                int planN = 0;
                var planner = new ScriptedPlanner(delegate(PlannerInput input)
                {
                    planN++;
                    var st = input.State;
                    if (st != null && st.LatestInstruction.Length == 0)
                    {
                        box[0].Amend("只保留未保存的条目");
                        return Plan.Parse(@"{""action"":""wait"",""ms"":100,""goals"":""核对当前文档|整理结果"",""stage"":1,""precondition"":""文档处于未保存状态"",""expect"":""未保存""}");
                    }
                    if (st != null && st.Actions.Count < 1)
                        return Plan.Parse(@"{""action"":""wait"",""ms"":100,""goals"":""核对当前文档|整理结果"",""stage"":1,""precondition"":""文档处于未保存状态"",""expect"":""未保存"",""constraints"":""只读核对"",""success"":""确认未保存状态""}");
                    return Plan.Parse(@"{""action"":""done"",""note"":""已按最新要求完成"",""evidence"":""未保存""}");
                });
                agent.Planner = planner;
                agent.CaptureDirectory = NewCaptureDir();
                bool done = agent.StartAsync("核对文档保存状态并整理").Wait(8000);
                IsTrue(done);
                IsTrue(agent.Completed);
                var mission = agent.LastMission.View();
                Equal(MissionStatus.Completed, mission.Status);
                Equal("只保留未保存的条目", mission.LatestInstruction);
                IsTrue(mission.Goal.Contains("只保存") || mission.Goal.Contains("只保留未保存的条目"));
                Equal(2, mission.Subtasks.Count);
                Equal(SubtaskStatus.Done, mission.Subtasks[0].Status);
                IsTrue(mission.Subtasks[0].Evidence.Contains("未保存"));
                IsTrue(mission.Actions.Exists(a => a.Contains("wait") && (a.Contains("成功") || a.Contains("已执行"))));
                var last = planner.Seen[planner.Seen.Count - 1];
                IsTrue(last.StateContext.Contains("最新用户指令"));
                IsTrue(last.StateContext.Contains("只保留未保存的条目"));
                IsTrue(last.StateContext.Contains("只读核对") || last.StateContext.Contains("成功条件"));
                bool hasSubtaskState = false;
                foreach (var subtask in last.State.Subtasks)
                    if (subtask.Status == SubtaskStatus.Active || subtask.Status == SubtaskStatus.Done) hasSubtaskState = true;
                IsTrue(last.StateContext.Contains("核对当前文档") || hasSubtaskState);
            });

            Test("Final report checks links against current controls and previously verified facts", delegate
            {
                var plan = Plan.Parse(Json.Encode(new Dictionary<string, object>
                {
                    {"action", "done"},
                    {"note", "1. https://github.com/a/b · 说明\n2. https://github.com/c/d · 说明"},
                    {"evidence", "标题 b"}
                }));
                string controls = "出处 https://github.com/a/b；标题 b；";
                Equal("", TaskBrowser.CheckReport(plan, controls, "列出链接和理由", "已核实 https://github.com/c/d"));
                IsTrue(TaskBrowser.CheckReport(plan, controls, "列出链接和理由", "").Contains("不符"));
                var noLinks = Plan.Parse(@"{""action"":""done"",""note"":""只有说明没有出处"",""evidence"":""标题 b""}");
                IsTrue(TaskBrowser.CheckReport(noLinks, controls, "列出链接和理由", "").Contains("完整出处网址"));
            });

            Test("StepVerifier distinguishes short literal evidence from descriptive expectations", delegate
            {
                var area = new Drawing.Rectangle(0, 0, 100, 100);
                var before = new ScreenFrame("data:image/png;base64,A", "窗口", area, DateTime.UtcNow);
                var after = new ScreenFrame("data:image/png;base64,B", "窗口 - openpilot", area, DateTime.UtcNow);
                var shortPlan = Plan.Parse(@"{""action"":""wait"",""ms"":100,""expect"":""已保存""}");
                Equal(StepOutcome.Unverified, StepVerifier.Verify(shortPlan, before, after, "窗口 - openpilot").Outcome);
                var descriptive = Plan.Parse(@"{""action"":""scroll"",""x"":500,""y"":500,""delta"":2,""expect"":""向下滚动后出现更多机器人相关仓库条目和描述""}");
                Equal(StepOutcome.Succeeded, StepVerifier.Verify(descriptive, before, after, "窗口 - openpilot").Outcome);
                Equal(StepOutcome.Unverified, StepVerifier.Verify(descriptive, before, before, "窗口").Outcome);
                var literal = Plan.Parse(@"{""action"":""wait"",""ms"":100,""expect"":""openpilot""}");
                Equal(StepOutcome.Succeeded, StepVerifier.Verify(literal, before, after, "窗口 - openpilot").Outcome);
            });

            Test("Unseen task wording runs the same loop without keyword routing", delegate
            {
                var tasks = new[]
                {
                    new[] { "把桌面上的报销单整理成清单并按金额排序", "核对报销单|整理清单|复核金额", "先只读核对" },
                    new[] { "检查浏览器里语言设置是否被改动", "确认当前语言|核对改动", "不改动任何设置" }
                };
                foreach (var spec in tasks)
                {
                    string goal = spec[0], goals = spec[1], constraints = spec[2];
                    int calls = 0;
                    PlannerInput lastInput = null;
                    var planner = new ScriptedPlanner(delegate(PlannerInput input)
                    {
                        lastInput = input;
                        calls++;
                        if (calls == 1)
                            return Plan.Parse(Json.Encode(new Dictionary<string, object> { {"action", "wait"}, {"ms", 100}, {"goals", goals}, {"stage", 1}, {"constraints", constraints}, {"success", "已按目标核对"}, {"note", "先观察当前状态"} }));
                        if (calls == 2)
                            return Plan.Parse(Json.Encode(new Dictionary<string, object> { {"action", "wait"}, {"ms", 100}, {"goals", goals}, {"stage", 2}, {"note", "继续核对"} }));
                        return Plan.Parse(Json.Encode(new Dictionary<string, object> { {"action", "done"}, {"note", "已核对完成"}, {"evidence", "fixture"} }));
                    });
                    var agent = ClosureAgent(new ScriptedView { Image = PngDataUrl(71) }, planner, NewCaptureDir());
                    bool finished = agent.StartAsync(goal).Wait(8000);
                    IsTrue(finished);
                    IsTrue(agent.Completed);
                    var mission = agent.LastMission.View();
                    Equal(MissionStatus.Completed, mission.Status);
                    Equal(goal, mission.Goal);
                    Equal(goals.Split('|').Length, mission.Subtasks.Count);
                    Equal(SubtaskStatus.Done, mission.Subtasks[0].Status);
                    Equal(SubtaskStatus.Done, mission.Subtasks[1].Status);
                    Equal(constraints, mission.Constraints);
                    Equal("已按目标核对", mission.SuccessCriteria);
                    Equal(3, calls);
                    IsTrue(lastInput.Goal == goal);
                    IsTrue(lastInput.StateContext.Contains("交付核对") || lastInput.State.LastResult.Contains("已按目标核对") || lastInput.State.Subtasks.Count >= 2);
                    IsTrue(lastInput.StateContext.Contains("target") || lastInput.StateContext.Contains("click"));
                }
            });
        }
    }
}
