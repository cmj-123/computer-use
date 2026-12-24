using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;
using Drawing = System.Drawing;

namespace ComputerUse.Tests
{
    internal static partial class Runner
    {
        // A planner double that records every input and answers from a script
        // or a small state-driven policy. It goes through the same ITaskPlanner
        // interface as the real model adapter.
        sealed class ScriptedPlanner : ITaskPlanner
        {
            readonly Func<PlannerInput, Plan> decide;
            public readonly List<PlannerInput> Seen = new List<PlannerInput>();
            public int Calls;
            public ScriptedPlanner(Func<PlannerInput, Plan> decide) { this.decide = decide; }
            public Task<Plan> DecideAsync(PlannerInput input, CancellationToken token)
            {
                Calls++;
                var copy = new PlannerInput
                {
                    Goal = input.Goal, StateContext = input.StateContext, Ocr = input.Ocr, Title = input.Title,
                    Previous = input.Previous, Frames = input.Frames, Reason = input.Reason,
                    State = input.State, Tools = input.Tools
                };
                Seen.Add(copy);
                return Task.FromResult(decide(input));
            }
        }

        sealed class ClosureView : IIsolatedSource
        {
            public volatile string Title = "文档 - 未保存";
            public volatile string Image = "";
            public Drawing.Rectangle Area { get { return new Drawing.Rectangle(0, 0, 320, 200); } }
            public ScreenObservation Capture()
            {
                return new ScreenObservation { Area = Area, ForegroundTitle = Title, DataUrl = Image, Surfaces = new WindowSurface[0] };
            }
        }

        static string PngDataUrl(int seed)
        {
            using (var bitmap = new Drawing.Bitmap(8, 8))
            {
                for (int y = 0; y < 8; y++)
                    for (int x = 0; x < 8; x++)
                        bitmap.SetPixel(x, y, Drawing.Color.FromArgb(255, (seed * 53 + x * 17) % 256, (seed * 97 + y * 29) % 256, (seed * 31) % 256));
                using (var stream = new MemoryStream())
                {
                    bitmap.Save(stream, Drawing.Imaging.ImageFormat.Png);
                    return "data:image/png;base64," + Convert.ToBase64String(stream.ToArray());
                }
            }
        }

        static AppSettings ClosureSettings()
        {
            return new AppSettings { BaseUrl = "http://127.0.0.1:9", Model = "script", Mode = "auto", CaptureIntervalMs = 40, VisionMaxWidth = 320 };
        }

        static Agent ClosureAgent(IScreenSource view, ScriptedPlanner planner, string captureDir)
        {
            var agent = new Agent(ClosureSettings(), null) { View = view };
            agent.Planner = planner;
            agent.CaptureDirectory = captureDir;
            agent.ExecuteInput = delegate(Plan plan, Drawing.Rectangle area, Action check) { if (check != null) check(); };
            return agent;
        }

        static string NewCaptureDir()
        {
            string dir = Path.Combine(Path.GetTempPath(), "cu-closure-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            return dir;
        }

        static void ClosureTests()
        {
            Test("Plan accepts precondition, constraints, success and delayed_capture with strict bounds", delegate
            {
                var plan = Plan.Parse(@"{""action"":""delayed_capture"",""seconds"":3,""expect_change"":false,""precondition"":""右键菜单尚未打开"",""expect"":""画面出现菜单|已显示菜单"",""constraints"":""只能通过界面完成"",""success"":""截图文件已保存"",""note"":""截取会消失的菜单""}");
                Equal("delayed_capture", plan.Action);
                Equal(3, plan.Seconds);
                IsFalse(plan.ExpectChange);
                Equal("右键菜单尚未打开", plan.Precondition);
                Equal("画面出现菜单|已显示菜单", plan.Expected);
                Equal("只能通过界面完成", plan.Constraints);
                Equal("截图文件已保存", plan.Success);
                IsTrue(plan.IsCapture); IsFalse(plan.IsInput);
                Equal("延时截图 3 秒后捕获", plan.Describe());
                var fallback = Plan.Parse(@"{""action"":""delayed_capture"",""seconds"":1}");
                IsTrue(fallback.ExpectChange);
                IsTrue(plan.Fingerprint() != fallback.Fingerprint());
                Throws(delegate { Plan.Parse(@"{""action"":""delayed_capture""}"); });
                Throws(delegate { Plan.Parse(@"{""action"":""delayed_capture"",""seconds"":0}"); });
                Throws(delegate { Plan.Parse(@"{""action"":""delayed_capture"",""seconds"":16}"); });
                Throws(delegate { Plan.Parse(@"{""action"":""delayed_capture"",""seconds"":2,""expect_change"":""yes""}"); });
                Throws(delegate { Plan.Parse(@"{""action"":""delayed_capture"",""seconds"":2,""x"":10}"); });
                Throws(delegate { Plan.Parse(@"{""action"":""delayed_capture"",""seconds"":2,""precondition"":""" + new string('前', 161) + @"""}"); });
                Throws(delegate { Plan.Parse(@"{""action"":""delayed_capture"",""seconds"":2,""constraints"":""" + new string('约', 201) + @"""}"); });
                Throws(delegate { Plan.Parse(@"{""action"":""delayed_capture"",""seconds"":2,""success"":""" + new string('成', 121) + @"""}"); });
                Throws(delegate { Plan.Parse(@"{""action"":""plan"",""steps"":[{""action"":""delayed_capture"",""seconds"":2},{""action"":""wait"",""ms"":100}]}"); });
            });

            Test("TaskState tracks subtasks, dependencies, observations, actions, failures and retries", delegate
            {
                var state = new TaskState("打开菜单并截图", "只能通过界面", "截图文件已保存");
                var plan = Plan.Parse(@"{""action"":""click"",""x"":100,""y"":200,""goals"":""找到窗口|打开菜单|截图并核对"",""stage"":1,""constraints"":""不要使用命令行"",""success"":""截图已保存"",""precondition"":""目标窗口可见"",""expect"":""菜单出现""}");
                state.ApplyPlan(plan);
                var view = state.View();
                Equal(3, view.Subtasks.Count);
                Equal(SubtaskStatus.Active, view.Subtasks[0].Status);
                Equal("", view.Subtasks[0].DependsOn);
                Equal("s1", view.Subtasks[1].DependsOn);
                Equal("s2", view.Subtasks[2].DependsOn);
                Equal("不要使用命令行", view.Constraints);
                IsTrue(view.Subtasks[0].Precondition.Contains("目标窗口可见"));

                var before = new ScreenFrame("data:image/png;base64,AAA", "窗口", new Drawing.Rectangle(0, 0, 10, 10), DateTime.UtcNow);
                state.BeginAction(plan, before, DateTime.UtcNow);
                var result = StepVerifier.Verify(plan, before, new ScreenFrame("data:image/png;base64,BBB", "窗口", new Drawing.Rectangle(0, 0, 10, 10), DateTime.UtcNow), "菜单出现");
                IsTrue(result.IsSuccess);
                state.CompleteAction(result, 12);
                view = state.View();
                Equal(1, view.Actions.Count);
                IsTrue(view.Actions[0].Contains("click"));
                Equal("成功", state.Actions[0].Outcome);
                Equal("菜单出现", state.Actions[0].Expected);
                Equal("目标窗口可见", state.Actions[0].Precondition);
                Equal("菜单出现", view.Subtasks[0].Evidence);
                state.NoteObservation(before, "", DateTime.UtcNow);
                state.NoteObservation(new ScreenFrame("data:image/png;base64,BBB", "菜单", new Drawing.Rectangle(0, 0, 10, 10), DateTime.UtcNow), "", DateTime.UtcNow);
                Equal(2, state.View().Observations.Count);
                IsTrue(state.Brief().Contains("子任务（1/3）"));
                IsTrue(state.Brief().Contains("关键观察"));
                IsTrue(state.Brief().Contains("上一步结果"));

                var failing = Plan.Parse(@"{""action"":""click"",""x"":100,""y"":200,""goals"":""找到窗口|打开菜单|截图并核对"",""stage"":2}");
                state.ApplyPlan(failing);
                Equal(SubtaskStatus.Done, state.View().Subtasks[0].Status);
                Equal(SubtaskStatus.Active, state.View().Subtasks[1].Status);
                state.BeginAction(failing, before, DateTime.UtcNow);
                state.CompleteAction(StepResult.Unverified("未观察到可见变化"));
                Equal(MissionStatus.Replanning, state.View().Status);
                IsTrue(state.View().LastResult.Contains("未验证"));
                Equal(1, state.View().Subtasks[1].Failures);
                IsFalse(state.NoteFailure(failing, null, "目标不存在"));
                IsFalse(state.NoteFailure(failing, null, "目标不存在"));
                IsTrue(state.NoteFailure(failing, null, "目标不存在"));
                Equal(MissionStatus.Blocked, state.View().Status);
                IsTrue(state.CompletionIssue().Contains("受阻"));
                Equal(3, state.View().FailureCount(TaskState.Signature(failing)));
                IsTrue(state.Brief().Contains("受阻原因"));
                state.Pause("已暂停");
                Equal(MissionStatus.Paused, state.View().Status);
                state.ResumeFromObservation();
                Equal(MissionStatus.Planning, state.View().Status);
                state.Stop();
                Equal(MissionStatus.Stopped, state.View().Status);
                var fresh = new TaskState("目标");
                fresh.Complete("完成");
                Equal(MissionStatus.Completed, fresh.View().Status);
            });

            Test("ToolRegistry lists live tools and rejects unavailable delayed capture", delegate
            {
                var full = ToolRegistry.Create(true, true);
                IsTrue(full.DelayedCaptureAvailable);
                var capture = full.Find("delayed_capture");
                IsTrue(capture != null && capture.Available);
                IsTrue(full.Describe().Contains("delayed_capture seconds(1..15)"));
                IsTrue(full.Describe().Contains("本轮实际可用工具与参数"));
                IsTrue(full.Describe().Contains("内置倒计时捕获"));
                string issue;
                var plan = Plan.Parse(@"{""action"":""delayed_capture"",""seconds"":2}");
                IsTrue(full.Validate(plan, true, out issue));
                IsFalse(full.Validate(plan, false, out issue));
                IsTrue(issue.Contains("不可用"));
                var click = Plan.Parse(@"{""action"":""click"",""x"":1,""y"":2}");
                IsTrue(full.Validate(click, false, out issue));

                var front = ToolRegistry.Create(false, false);
                IsFalse(front.Find("fill").Available);
                IsFalse(front.Find("plan").Available);
                IsFalse(front.Find("delayed_capture").Available);
                IsTrue(front.Find("click").Available);
                IsTrue(front.Describe().Contains("当前不可用"));
                IsTrue(CaptureTools.Discover().Builtin);
                IsTrue(CaptureTools.Discover().Describe().Contains("内置倒计时捕获"));
            });

            Test("StepVerifier checks explicit expectations and unverified input against the new frame", delegate
            {
                var area = new Drawing.Rectangle(0, 0, 100, 100);
                var a = new ScreenFrame("data:image/png;base64,AAA", "窗口", area, DateTime.UtcNow);
                var b = new ScreenFrame("data:image/png;base64,BBB", "窗口", area, DateTime.UtcNow);
                var click = Plan.Parse(@"{""action"":""click"",""x"":10,""y"":10}");
                var same = StepVerifier.Verify(click, a, a, "");
                Equal(StepOutcome.Unverified, same.Outcome);
                IsTrue(same.Summary.Contains("未验证"));
                var moved = StepVerifier.Verify(click, a, b, "");
                Equal(StepOutcome.Succeeded, moved.Outcome);
                Equal("画面已变化", moved.Evidence);

                var expected = Plan.Parse(@"{""action"":""click"",""x"":10,""y"":10,""expect"":""保存成功|已保存""}");
                var hit = StepVerifier.Verify(expected, a, b, "窗口标题 保存成功");
                Equal(StepOutcome.Succeeded, hit.Outcome);
                Equal("保存成功", hit.Evidence);
                var miss = StepVerifier.Verify(expected, a, b, "窗口标题 仍然打开");
                Equal(StepOutcome.Unverified, miss.Outcome);
                IsTrue(miss.Detail.Contains("预期"));
                IsTrue(StepVerifier.Verify(expected, a, a, "没有任何可读文字").Outcome == StepOutcome.Unverified);
                Equal("已保存", StepVerifier.ContainsExpected("状态：已保存", "失败|已保存"));

                var wait = Plan.Parse(@"{""action"":""wait"",""ms"":100}");
                IsTrue(StepVerifier.Verify(wait, a, a, "").IsSuccess);
                var label = Plan.Parse(@"{""action"":""label"",""x"":1,""y"":2,""note"":""说明""}");
                IsTrue(StepVerifier.Verify(label, a, a, "").IsSuccess);
                var failed = StepResult.Failed("目标已变化");
                Equal("失败", failed.Label);
                var fromCapture = StepResult.From(new CaptureOutcome { Success = false, Detail = "画面没有变化", Signature = "s" });
                Equal(StepOutcome.Unverified, fromCapture.Outcome);
                IsTrue(fromCapture.Summary.Contains("画面没有变化"));
            });

            Test("CaptureTools saves real image data and verifies screen change", delegate
            {
                string dir = NewCaptureDir();
                try
                {
                    var area = new Drawing.Rectangle(0, 0, 8, 8);
                    var before = new ScreenFrame(PngDataUrl(1), "窗口", area, DateTime.UtcNow);
                    var menu = new ScreenFrame(PngDataUrl(2), "窗口", area, DateTime.UtcNow);
                    var unchanged = CaptureTools.SaveFrame(before, before, true, dir, "sig");
                    IsFalse(unchanged.Success);
                    IsFalse(unchanged.Changed);
                    IsTrue(unchanged.Detail.Contains("没有出现可见变化"));
                    IsTrue(File.Exists(unchanged.Path));
                    Equal(8, unchanged.Width); Equal(8, unchanged.Height);
                    var changed = CaptureTools.SaveFrame(menu, before, true, dir, "sig");
                    IsTrue(changed.Success);
                    IsTrue(changed.Changed);
                    IsTrue(changed.Bytes > 0);
                    IsTrue(File.Exists(changed.Path));
                    Equal(8, changed.Width);
                    IsTrue(changed.Path.EndsWith(".png"));
                    var keep = CaptureTools.SaveFrame(before, before, false, dir, "sig2");
                    IsTrue(keep.Success);
                    var unexpected = CaptureTools.SaveFrame(menu, before, false, dir, "sig3");
                    IsFalse(unexpected.Success);
                    IsTrue(unexpected.Detail.Contains("发生了变化"));
                    IsFalse(CaptureTools.SaveFrame(null, before, true, dir, "sig4").Success);
                    IsFalse(CaptureTools.SaveFrame(new ScreenFrame("not-an-image", "窗口", area, DateTime.UtcNow), before, true, dir, "sig5").Success);
                    byte[] bytes; string ext; string error;
                    IsFalse(CaptureTools.DecodeDataUrl("data:text/plain;base64,AAAA", out bytes, out ext, out error));
                    IsTrue(dir != null && Directory.GetFiles(dir, "*.png").Length >= 3);
                }
                finally { try { Directory.Delete(dir, true); } catch (Exception) { } }
            });

            Test("Closure loop arms a delayed capture, waits for the result and completes only after verification", delegate
            {
                string dir = NewCaptureDir();
                var view = new ScriptedView { Image = PngDataUrl(1) };
                bool menuOpened = false;
                var planner = new ScriptedPlanner(delegate(PlannerInput input)
                {
                    var st = input.State;
                    if (st == null) throw new Exception("state snapshot missing");
                    if (!st.CaptureArmed && !st.CaptureCompleted)
                    {
                        IsTrue(input.StateContext.Contains("delayed_capture"));
                        IsTrue(input.StateContext.Contains("本轮实际可用工具与参数"));
                        return Plan.Parse(@"{""action"":""delayed_capture"",""seconds"":1,""expect_change"":true,""precondition"":""菜单尚未打开"",""expect"":""画面出现菜单"",""constraints"":""只使用界面"",""success"":""捕获文件已保存"",""note"":""定时截菜单""}");
                    }
                    if (st.CaptureArmed)
                    {
                        if (!menuOpened)
                        {
                            menuOpened = true;
                            view.Image = PngDataUrl(2);
                        }
                        return Plan.Parse(@"{""action"":""wait"",""ms"":120}");
                    }
                    if (st.CaptureCompleted && st.LastCapture != null && st.LastCapture.Success)
                        return Plan.Parse(@"{""action"":""done"",""note"":""已捕获并验证会消失的菜单""}");
                    return Plan.Parse(@"{""action"":""ask"",""note"":""延时截图未通过，请确认目标""}");
                });
                var agent = ClosureAgent(view, planner, dir);
                try
                {
                    IsTrue(agent.StartAsync("截取会消失的右键菜单并验证").Wait(15000));
                    IsTrue(agent.Completed);
                    var mission = agent.LastMission.View();
                    Equal(MissionStatus.Completed, mission.Status);
                    IsTrue(mission.CaptureCompleted);
                    IsTrue(mission.LastCapture != null && mission.LastCapture.Success && mission.LastCapture.Changed);
                    IsTrue(File.Exists(mission.LastCapture.Path));
                    IsTrue(mission.LastCapture.Path.StartsWith(dir));
                    Equal("只使用界面", mission.Constraints);
                    Equal("捕获文件已保存", mission.SuccessCriteria);
                    IsTrue(mission.Actions.Exists(a => a.Contains("delayed_capture(")));
                    IsTrue(mission.Actions.Exists(a => a.Contains("done")));
                    IsTrue(planner.Calls >= 4);
                    var last = planner.Seen[planner.Seen.Count - 1];
                    IsTrue(last.State.CaptureCompleted && last.State.LastCapture.Success);
                    IsTrue(last.State.LastResult.Contains("延时截图成功"));
                    IsTrue(last.StateContext.Contains("上一步结果"));
                    IsTrue(last.StateContext.Contains("available") || last.StateContext.Contains("可用"));
                }
                finally { try { Directory.Delete(dir, true); } catch (Exception) { } }
            });

            Test("Closure loop replans after a failed capture and rejects completion before the countdown ends", delegate
            {
                string dir = NewCaptureDir();
                var view = new ScriptedView { Image = PngDataUrl(3) };
                int attempts = 0, prematureDone = 0;
                var planner = new ScriptedPlanner(delegate(PlannerInput input)
                {
                    var st = input.State;
                    if (st.CaptureArmed)
                    {
                        // A premature done must be rejected while the countdown is pending.
                        if (attempts == 1 && prematureDone == 0) { prematureDone++; return Plan.Parse(@"{""action"":""done"",""note"":""提前结束""}"); }
                        return Plan.Parse(@"{""action"":""wait"",""ms"":120}");
                    }
                    if (st.CaptureCompleted && st.LastCapture != null)
                    {
                        if (st.LastCapture.Success) return Plan.Parse(@"{""action"":""done"",""note"":""第二次捕获成功""}");
                        if (attempts < 2)
                        {
                            IsTrue(st.LastResult.Contains("未通过验证") || st.LastResult.Contains("没有出现可见变化"));
                            attempts++;
                            view.Image = PngDataUrl(4); // the target finally appears for the retry
                            return Plan.Parse(@"{""action"":""delayed_capture"",""seconds"":1,""expect_change"":true,""note"":""重试延时截图""}");
                        }
                        return Plan.Parse(@"{""action"":""ask"",""note"":""仍然没有捕获到菜单""}");
                    }
                    attempts = 1;
                    return Plan.Parse(@"{""action"":""delayed_capture"",""seconds"":1,""expect_change"":true,""note"":""第一次延时截图""}");
                });
                var agent = ClosureAgent(view, planner, dir);
                try
                {
                    IsTrue(agent.StartAsync("截取会消失的菜单，失败就重试").Wait(15000));
                    IsTrue(agent.Completed);
                    Equal(1, prematureDone);
                    Equal(2, attempts);
                    var mission = agent.LastMission.View();
                    Equal(MissionStatus.Completed, mission.Status);
                    IsTrue(mission.LastCapture != null && mission.LastCapture.Success);
                    int captureFailures = 0;
                    foreach (var pair in mission.Failures) if (pair.Key.StartsWith("delayed_capture")) captureFailures += pair.Value;
                    Equal(1, captureFailures);
                    IsTrue(mission.Actions.FindAll(a => a.Contains("delayed_capture(")).Count == 2);
                    IsTrue(planner.Seen.Exists(s => s.State != null && s.State.LastResult.Contains("延时截图成功")));
                    IsTrue(planner.Seen.Exists(s => s.State != null && s.State.LastResult.Contains("未通过验证")));
                }
                finally { try { Directory.Delete(dir, true); } catch (Exception) { } }
            });

            Test("Closure loop falls back when delayed capture is unavailable and blocks repeated retries", delegate
            {
                var view = new ScriptedView { Image = PngDataUrl(5) };
                int calls = 0;
                var planner = new ScriptedPlanner(delegate(PlannerInput input)
                {
                    var st = input.State;
                    IsTrue(input.StateContext.Contains("delayed_capture"));
                    IsTrue(input.Tools != null && !input.Tools.DelayedCaptureAvailable);
                    calls++;
                    if (calls > 1)
                        return Plan.Parse(@"{""action"":""ask"",""note"":""没有可用的延时截图方式，请确认是否改用其他入口""}");
                    return Plan.Parse(@"{""action"":""delayed_capture"",""seconds"":2,""note"":""尝试延时截图""}");
                });
                var agent = ClosureAgent(view, planner, NewCaptureDir());
                agent.CaptureAvailable = delegate { return false; };
                IsTrue(agent.StartAsync("截取菜单").Wait(8000));
                IsFalse(agent.Completed);
                Equal(2, planner.Calls);
                var seen = planner.Seen[0];
                IsTrue(seen.StateContext.Contains("当前不可用"));
                IsTrue(agent.Question != null && agent.Question.Contains("延时截图"));
                IsFalse(agent.LastMission.View().Actions.Exists(a => a.Contains("delayed_capture"))); // never executed
                IsTrue(agent.LastMission.View().FailureCount("tool:delayed_capture") == 1);

                // Repeated calls of the same unavailable tool hit the retry limit instead of looping.
                var stubborn = new ScriptedPlanner(delegate(PlannerInput input)
                {
                    return Plan.Parse(@"{""action"":""delayed_capture"",""seconds"":2}");
                });
                var blocked = ClosureAgent(view, stubborn, NewCaptureDir());
                blocked.CaptureAvailable = delegate { return false; };
                IsTrue(blocked.StartAsync("一直重试不可用工具").Wait(8000));
                IsFalse(blocked.Completed);
                Equal(3, stubborn.Calls);
                Equal(MissionStatus.Blocked, blocked.LastMission.View().Status);
                IsTrue(blocked.LastMission.View().BlockedReason.Contains("delayed_capture"));
                Equal(3, blocked.LastMission.View().FailureCount("tool:delayed_capture"));
            });

            Test("Closure loop verifies visible expectations in another task and reports unverified steps", delegate
            {
                var view = new ClosureView { Title = "文档 - 未保存", Image = PngDataUrl(11) };
                int retried = 0;
                var planner = new ScriptedPlanner(delegate(PlannerInput input)
                {
                    var st = input.State;
                    if (st == null || st.TotalSteps == 0)
                        return Plan.Parse(@"{""action"":""wait"",""ms"":80,""goals"":""核对保存状态|确认核对结果"",""stage"":1,""constraints"":""只读核对"",""success"":""看到已保存"",""precondition"":""文档仍处于未保存状态"",""expect"":""已保存"",""note"":""核对当前保存状态""}");
                    if (st.LastResult.Contains("未验证"))
                    {
                        if (retried++ == 0)
                        {
                            // Evidence was missing: update the visible state and re-verify with a new expectation.
                            view.Title = "文档 - 已保存";
                            view.Image = PngDataUrl(12);
                            return Plan.Parse(@"{""action"":""wait"",""ms"":80,""stage"":2,""precondition"":""界面已切换到已保存状态"",""expect"":""已保存"",""note"":""再次核对保存状态""}");
                        }
                        return Plan.Parse(@"{""action"":""ask"",""note"":""仍未看到已保存""}");
                    }
                    if (st.LastResult.Contains("已保存") || st.LastResult.Contains("预期已确认"))
                        return Plan.Parse(@"{""action"":""done"",""note"":""已核对保存结果""}");
                    return Plan.Parse(@"{""action"":""wait"",""ms"":80,""expect"":""已保存"",""note"":""核对当前保存状态""}");
                });
                var agent = ClosureAgent(view, planner, NewCaptureDir());
                try
                {
                    IsTrue(agent.StartAsync("核对文档是否已经保存").Wait(10000));
                    IsTrue(agent.Completed);
                    var m = agent.LastMission.View();
                    Equal(MissionStatus.Completed, m.Status);
                    Equal(2, m.Subtasks.Count);
                    Equal("s1", m.Subtasks[1].DependsOn);
                    Equal(SubtaskStatus.Done, m.Subtasks[0].Status);
                    Equal(SubtaskStatus.Done, m.Subtasks[1].Status);
                    IsTrue(m.Actions.Count >= 3);
                    IsTrue(m.Actions[0].Contains("未验证"));
                    IsTrue(m.Actions[1].Contains("成功"));
                    IsTrue(m.Actions[1].Contains("已保存") || m.Actions[1].Contains("预期已确认"));
                    IsTrue(planner.Seen[1].State.LastResult.Contains("未验证"));
                    IsTrue(planner.Seen[2].State.LastResult.Contains("已保存"));
                    Equal("只读核对", m.Constraints);
                    Equal("看到已保存", m.SuccessCriteria);
                    IsTrue(m.Actions[1].Contains("已保存"));
                }
                finally { }
            });

            Test("Closure pause and stop cancel a pending capture and release held inputs", delegate
            {
                var view = new ScriptedView { Image = PngDataUrl(6) };
                var planner = new ScriptedPlanner(delegate(PlannerInput input)
                {
                    var st = input.State;
                    if (st.CaptureArmed) return Plan.Parse(@"{""action"":""wait"",""ms"":120}");
                    if (st.LastCapture != null && !st.LastCapture.Success) return Plan.Parse(@"{""action"":""done"",""note"":""暂停后从新观察恢复并结束""}");
                    if (st.CaptureCompleted) return Plan.Parse(@"{""action"":""done"",""note"":""已完成""}");
                    return Plan.Parse(@"{""action"":""delayed_capture"",""seconds"":3,""note"":""长倒计时""}");
                });
                var agent = ClosureAgent(view, planner, NewCaptureDir());
                Equal(0, Win32.HeldInputs);
                Win32.ReleaseAll();
                Equal(0, Win32.HeldInputs);
                var run = agent.StartAsync("定时截图并暂停");
                IsTrue(SpinWait.SpinUntil(delegate { var m = agent.Mission; return m != null && m.View().CaptureArmed; }, 3000));
                agent.TogglePause();
                IsTrue(agent.IsPaused);
                var paused = agent.Mission.View();
                Equal(MissionStatus.Paused, paused.Status);
                if (paused.CaptureArmed) throw new Exception("armed still true after pause; last=" + paused.LastResult);
                IsTrue(paused.LastCapture != null && !paused.LastCapture.Success);
                IsTrue(paused.LastResult.Contains("取消") || paused.LastCapture.Detail.Contains("取消"));
                Equal(0, Win32.HeldInputs);
                agent.TogglePause();
                IsTrue(run.Wait(8000));
                IsTrue(agent.Completed);

                // Stop while armed leaves no pending capture and zero held inputs.
                var view2 = new ScriptedView { Image = PngDataUrl(7) };
                var slow = new ScriptedPlanner(delegate(PlannerInput input)
                {
                    var st = input.State;
                    if (st.CaptureArmed) return Plan.Parse(@"{""action"":""wait"",""ms"":200}");
                    return Plan.Parse(@"{""action"":""delayed_capture"",""seconds"":5,""note"":""等待停止""}");
                });
                var stopper = ClosureAgent(view2, slow, NewCaptureDir());
                var stopRun = stopper.StartAsync("定时截图并停止");
                IsTrue(SpinWait.SpinUntil(delegate { var m = stopper.Mission; return m != null && m.View().CaptureArmed; }, 3000));
                stopper.Stop();
                IsTrue(stopRun.Wait(4000));
                if (stopper.Completed) throw new Exception("stopper completed unexpectedly");
                Equal(MissionStatus.Stopped, stopper.LastMission.View().Status);
                if (stopper.LastMission.View().CaptureArmed) throw new Exception("armed still true after stop; last=" + stopper.LastMission.View().LastResult);
                Equal(0, Win32.HeldInputs);
            });
        }

        // Real-desktop end-to-end scenario (--visual): a separate process shows
        // a window whose menu hides itself after a few seconds. The same Agent
        // loop arms a delayed capture, opens the menu with a real background
        // button click, waits, captures the vanished-menu frame, verifies the
        // visible change and completes. No fixed step list: the scripted
        // planner reads the task state on every round.
        static void LiveClosureDelayedCapture()
        {
            var pad = new System.Diagnostics.Process();
            pad.StartInfo = new System.Diagnostics.ProcessStartInfo(System.Windows.Forms.Application.ExecutablePath, "--closure-pad")
            { UseShellExecute = false, CreateNoWindow = false };
            pad.Start();
            var overlay = new AnnotationWindow();
            string dir = NewCaptureDir();
            Agent agent = null;
            try
            {
                IntPtr hwnd = IntPtr.Zero;
                for (int i = 0; i < 120 && hwnd == IntPtr.Zero; i++)
                {
                    pad.Refresh();
                    IntPtr candidate = pad.MainWindowHandle;
                    if (candidate != IntPtr.Zero && Win32.WindowTitle(candidate) == "Computer Use Closure Pad") hwnd = candidate;
                    else PumpFor(60);
                }
                IsTrue(hwnd != IntPtr.Zero);
                PumpFor(350);
                var surface = new WindowSurface(hwnd);
                var settings = new AppSettings
                {
                    BaseUrl = "http://127.0.0.1:9", Model = "script", Mode = "independent",
                    CaptureIntervalMs = 60, VisionMaxWidth = 1280
                };
                var view = new WindowSource(settings, surface);
                int clickX = 500, clickY = 500;
                using (var shot = view.Capture())
                {
                    var snapshot = shot.Surfaces[0];
                    var center = ControlLookup.LocateByName(snapshot, "打开菜单");
                    IsTrue(center.HasValue);
                    clickX = Coords.Scale(center.Value.X - snapshot.Bounds.Left, shot.Area.Width);
                    clickY = Coords.Scale(center.Value.Y - snapshot.Bounds.Top, shot.Area.Height);
                }
                int phase = 0;
                string clickJson = "{\"action\":\"click\",\"x\":" + clickX + ",\"y\":" + clickY + ",\"target\":\"打开菜单\",\"precondition\":\"测试窗口可见“打开菜单”按钮\",\"expect\":\"画面出现菜单\",\"note\":\"打开会消失的菜单\"}";
                var planner = new ScriptedPlanner(delegate(PlannerInput input)
                {
                    var st = input.State;
                    if (st == null) return Plan.Parse(@"{""action"":""ask"",""note"":""缺少任务状态""}");
                    if (st.CaptureCompleted && st.LastCapture != null && st.LastCapture.Success)
                        return Plan.Parse(@"{""action"":""done"",""note"":""已捕获并验证会消失的菜单""}");
                    if (st.CaptureCompleted && st.LastCapture != null && !st.LastCapture.Success)
                        return Plan.Parse(@"{""action"":""ask"",""note"":""延时截图没有捕获到菜单""}");
                    if (!st.CaptureArmed)
                    {
                        phase = 1;
                        return Plan.Parse(@"{""action"":""delayed_capture"",""seconds"":2,""expect_change"":true,""precondition"":""目标菜单尚未打开"",""expect"":""画面出现菜单"",""constraints"":""只能通过界面完成"",""success"":""延时截图文件已保存且画面出现菜单"",""note"":""定时截取会消失的菜单""}");
                    }
                    if (phase == 1)
                    {
                        phase = 2;
                        return Plan.Parse(clickJson);
                    }
                    return Plan.Parse(@"{""action"":""wait"",""ms"":150}");
                });
                agent = new Agent(settings, overlay) { View = view, InteractiveQuestions = false };
                agent.Planner = planner;
                agent.CaptureDirectory = dir;
                Task run = null;
                var frame = new DispatcherFrame();
                var starter = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1) };
                starter.Tick += delegate
                {
                    starter.Stop();
                    run = agent.StartAsync("截取会消失的右键菜单，保存并验证画面确实出现菜单");
                    var watch = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(60) };
                    watch.Tick += delegate { if (run.IsCompleted) { watch.Stop(); frame.Continue = false; } };
                    watch.Start();
                };
                SynchronizationContext previous = SynchronizationContext.Current;
                SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
                try { starter.Start(); Dispatcher.PushFrame(frame); }
                finally { SynchronizationContext.SetSynchronizationContext(previous); }
                run.GetAwaiter().GetResult();
                IsTrue(agent.Completed);
                var mission = agent.LastMission.View();
                Equal(MissionStatus.Completed, mission.Status);
                IsTrue(mission.CaptureCompleted);
                IsTrue(mission.LastCapture != null && mission.LastCapture.Success && mission.LastCapture.Changed);
                IsTrue(File.Exists(mission.LastCapture.Path));
                var file = new FileInfo(mission.LastCapture.Path);
                IsTrue(file.Length > 1000);
                IsTrue(mission.LastCapture.Width > 100 && mission.LastCapture.Height > 100);
                IsTrue(mission.Actions.Exists(a => a.Contains("delayed_capture(")));
                IsTrue(mission.Actions.Exists(a => a.Contains("click(")));
                IsTrue(mission.Actions.Exists(a => a.Contains("done")));
                IsTrue(mission.Observations.Count > 0);
                Console.WriteLine("Live closure delayed capture: " + mission.LastCapture.Width + "x" + mission.LastCapture.Height +
                    " " + file.Length + " bytes, actions=" + mission.Actions.Count + ", calls=" + planner.Calls);
            }
            finally
            {
                if (agent != null) agent.Dispose();
                overlay.Close();
                try { if (!pad.HasExited) pad.Kill(); } catch (Exception) { }
                try { Directory.Delete(dir, true); } catch (Exception) { }
            }
        }

    // Child-process fixture for the real-desktop closure scenario. It belongs
    // to its own process, so the Agent can operate it as an external window.
    internal static class ClosurePadHost
    {
        internal static void Run()
        {
            System.Windows.Forms.Application.EnableVisualStyles();
            using (var form = new System.Windows.Forms.Form())
            using (var lifetime = new System.Windows.Forms.Timer { Interval = 120000 })
            using (var hide = new System.Windows.Forms.Timer { Interval = 3500 })
            {
                form.Text = "Computer Use Closure Pad";
                form.ClientSize = new Drawing.Size(640, 400);
                form.StartPosition = System.Windows.Forms.FormStartPosition.Manual;
                form.Location = new Drawing.Point(80, 80);
                form.BackColor = Drawing.Color.White;
                form.FormBorderStyle = System.Windows.Forms.FormBorderStyle.FixedSingle;
                form.MaximizeBox = false;
                var button = new System.Windows.Forms.Button
                {
                    Text = "打开菜单", Font = new Drawing.Font("Microsoft YaHei UI", 14), Bounds = new Drawing.Rectangle(40, 36, 200, 60),
                    FlatStyle = System.Windows.Forms.FlatStyle.Flat, BackColor = Drawing.Color.FromArgb(40, 46, 58), ForeColor = Drawing.Color.White
                };
                var panel = new System.Windows.Forms.Panel
                {
                    Bounds = new Drawing.Rectangle(270, 36, 320, 230), BackColor = Drawing.Color.FromArgb(248, 248, 250),
                    Visible = false, BorderStyle = System.Windows.Forms.BorderStyle.FixedSingle
                };
                panel.Controls.Add(new System.Windows.Forms.Label { Text = "复制", Font = new Drawing.Font("Microsoft YaHei UI", 14), Bounds = new Drawing.Rectangle(28, 18, 240, 42) });
                panel.Controls.Add(new System.Windows.Forms.Label { Text = "重命名", Font = new Drawing.Font("Microsoft YaHei UI", 14), Bounds = new Drawing.Rectangle(28, 86, 240, 42) });
                panel.Controls.Add(new System.Windows.Forms.Label { Text = "删除", Font = new Drawing.Font("Microsoft YaHei UI", 14), Bounds = new Drawing.Rectangle(28, 154, 240, 42) });
                var caption = new System.Windows.Forms.Label
                {
                    Text = "右键菜单会在几秒后自动消失", Font = new Drawing.Font("Microsoft YaHei UI", 11),
                    Bounds = new Drawing.Rectangle(40, 130, 380, 40), ForeColor = Drawing.Color.DimGray
                };
                hide.Tick += delegate { hide.Stop(); panel.Visible = false; };
                button.Click += delegate { panel.Visible = true; panel.BringToFront(); hide.Stop(); hide.Start(); };
                form.Controls.Add(button); form.Controls.Add(panel); form.Controls.Add(caption);
                lifetime.Tick += delegate { lifetime.Stop(); form.Close(); };
                lifetime.Start();
                System.Windows.Forms.Application.Run(form);
            }
        }
    }
    }
}
