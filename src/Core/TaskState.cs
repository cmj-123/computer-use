using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace ComputerUse
{
    internal enum MissionStatus { Planning, Acting, Replanning, WaitingUser, Paused, Blocked, Completed, Stopped }
    internal enum SubtaskStatus { Pending, Active, Done, Failed, Skipped }

    internal sealed class Subtask
    {
        internal string Id = "", Title = "", Precondition = "", SuccessCriteria = "", Evidence = "", LastError = "";
        internal List<string> DependsOn = new List<string>();
        internal SubtaskStatus Status = SubtaskStatus.Pending;
        internal int Attempts, Failures;
    }

    internal sealed class ActionRecord
    {
        internal int Step;
        internal string Tool = "", Args = "", Precondition = "", Expected = "", Outcome = "", Detail = "", Evidence = "", Signature = "";
        internal bool Verified;
        internal DateTime AtUtc;
        internal long DurationMs;
    }

    internal sealed class ObservationRecord
    {
        internal int Step;
        internal string Title = "", Summary = "", Signature = "";
        internal bool Changed;
        internal DateTime AtUtc;
    }

    // Immutable copy for planners, tests and UI readers.
    internal sealed class SubtaskInfo
    {
        internal string Id = "", Title = "", DependsOn = "", Evidence = "", Precondition = "", SuccessCriteria = "", LastError = "";
        internal SubtaskStatus Status;
        internal int Attempts, Failures;
    }

    internal sealed class TaskStateView
    {
        internal string Goal = "", Constraints = "", SuccessCriteria = "", LastResult = "", LastFailure = "", BlockedReason = "";
        internal string LatestInstruction = "";
        internal bool EffectUnclear;
        internal MissionStatus Status;
        internal int CurrentStage, TotalSteps, Rejections, RetryLimit;
        internal bool CaptureArmed, CaptureCompleted;
        internal int CaptureSeconds;
        internal CaptureOutcome LastCapture;
        internal readonly List<SubtaskInfo> Subtasks = new List<SubtaskInfo>();
        internal readonly List<string> Actions = new List<string>();
        internal readonly List<string> Observations = new List<string>();
        internal readonly Dictionary<string, int> Failures = new Dictionary<string, int>();

        internal int FailureCount(string signature)
        {
            int value;
            return signature != null && Failures.TryGetValue(signature, out value) ? value : 0;
        }
    }

    // Explicit task state machine and ledger for one run: goal, constraints,
    // success criteria, subtasks with dependencies and progress, key
    // observations, executed actions with their precondition/expected outcome,
    // failure reasons and per-action retry counts. The Agent loop drives the
    // transitions; planners only see a snapshot and the Brief() text.
    internal sealed class TaskState
    {
        internal const int RetryLimit = 3;
        internal const int MaxActions = 60;
        internal const int MaxObservations = 12;
        readonly object sync = new object();

        internal string Goal = "", Constraints = "", SuccessCriteria = "";
        internal string LatestInstruction = "";
        internal bool EffectUnclear;
        internal readonly List<Subtask> Subtasks = new List<Subtask>();
        internal int CurrentStage;
        internal MissionStatus Status = MissionStatus.Planning;
        internal string LastResult = "", LastFailure = "", LastPrecondition = "", LastExpectation = "", BlockedReason = "";
        internal int Rejections, TotalSteps;
        internal readonly List<ActionRecord> Actions = new List<ActionRecord>();
        internal readonly List<ObservationRecord> Observations = new List<ObservationRecord>();
        internal readonly Dictionary<string, int> Failures = new Dictionary<string, int>();
        internal ActionRecord PendingAction;
        internal ScreenFrame PendingBefore;
        internal Plan PendingPlan;
        internal bool CaptureArmed, CaptureCompleted;
        internal int CaptureSeconds;
        internal CaptureOutcome LastCapture;
        internal string CaptureSignature = "";

        internal TaskState(string goal, string constraints = "", string success = "")
        {
            Goal = (goal ?? "").Trim();
            Constraints = (constraints ?? "").Trim();
            SuccessCriteria = (success ?? "").Trim();
        }

        Subtask ActiveSubtask()
        {
            if (Subtasks.Count == 0 || CurrentStage < 0 || CurrentStage >= Subtasks.Count) return null;
            return Subtasks[CurrentStage];
        }

        // A user correction/amendment changes the goal without discarding
        // verified facts, completed subtasks or the action ledger.
        internal void Revise(string updatedTask, string instruction)
        {
            lock (sync)
            {
                if (!String.IsNullOrEmpty(updatedTask)) Goal = updatedTask.Trim();
                LatestInstruction = (instruction ?? "").Trim();
                PendingAction = null;
                PendingPlan = null;
                PendingBefore = null;
                if (CaptureArmed)
                {
                    CaptureArmed = false;
                    CaptureCompleted = true;
                    LastCapture = CaptureTools.Fail("目标已修改，倒计时取消", CaptureSignature);
                }
                Status = MissionStatus.Replanning;
                EffectUnclear = false;
                LastResult = "用户修改/补充了目标" + (LatestInstruction.Length > 0 ? "：" + Shorten(LatestInstruction, 120) : "") +
                    "。请按最新指令重新核对当前画面与已执行动作，保留已证实事实；对可能已生效的副作用步骤先确认，不要盲目重复。";
            }
        }

        // Track the planner's current subtask list (goals) and stage without
        // discarding evidence already gathered for identically named steps.
        internal void ApplyPlan(Plan plan)
        {
            if (plan == null) return;
            lock (sync)
            {
                if (plan.Constraints.Length > 0) Constraints = plan.Constraints;
                if (plan.Success.Length > 0) SuccessCriteria = plan.Success;
                if (plan.Goals.Length > 0)
                {
                    var parts = plan.Goals.Split(new[] { '|' }, StringSplitOptions.RemoveEmptyEntries)
                        .Select(x => x.Trim()).Where(x => x.Length > 0).Take(8).ToArray();
                    if (parts.Length >= 2) SetSubtasks(parts);
                }
                if (plan.Stage > 0 && Subtasks.Count > 0 && plan.Stage <= Subtasks.Count)
                {
                    int next = plan.Stage - 1;
                    if (next > CurrentStage)
                        for (int i = CurrentStage; i < next && i < Subtasks.Count; i++)
                            if (Subtasks[i].Status == SubtaskStatus.Active || Subtasks[i].Status == SubtaskStatus.Pending)
                                Subtasks[i].Status = SubtaskStatus.Done;
                    CurrentStage = next;
                }
                if (Subtasks.Count > 0 && CurrentStage >= 0 && CurrentStage < Subtasks.Count)
                {
                    if (Subtasks[CurrentStage].Status == SubtaskStatus.Pending || Subtasks[CurrentStage].Status == SubtaskStatus.Failed)
                        Subtasks[CurrentStage].Status = SubtaskStatus.Active;
                    if (plan.Precondition.Length > 0) Subtasks[CurrentStage].Precondition = plan.Precondition;
                }
                LastPrecondition = plan.Precondition ?? "";
                LastExpectation = plan.Expected ?? "";
                if (Status == MissionStatus.Planning || Status == MissionStatus.Replanning || Status == MissionStatus.WaitingUser || Status == MissionStatus.Acting)
                    Status = MissionStatus.Acting;
            }
        }

        void SetSubtasks(string[] parts)
        {
            var next = new List<Subtask>();
            for (int i = 0; i < parts.Length; i++)
            {
                Subtask prior = null;
                for (int j = 0; j < Subtasks.Count; j++) if (Subtasks[j].Title == parts[i]) { prior = Subtasks[j]; break; }
                var item = new Subtask { Id = "s" + (i + 1), Title = parts[i], Status = i == 0 ? SubtaskStatus.Active : SubtaskStatus.Pending };
                if (i > 0) item.DependsOn.Add("s" + i);
                if (prior != null)
                {
                    item.Status = prior.Status;
                    item.Evidence = prior.Evidence;
                    item.Attempts = prior.Attempts;
                    item.Failures = prior.Failures;
                    item.LastError = prior.LastError;
                    item.Precondition = prior.Precondition;
                    item.SuccessCriteria = prior.SuccessCriteria;
                }
                next.Add(item);
            }
            bool same = next.Count == Subtasks.Count;
            for (int i = 0; same && i < next.Count; i++) same = next[i].Title == Subtasks[i].Title;
            if (!same)
            {
                Subtasks.Clear();
                Subtasks.AddRange(next);
                CurrentStage = 0;
            }
            if (Subtasks.Count > 0 && Subtasks[0].Status == SubtaskStatus.Pending) Subtasks[0].Status = SubtaskStatus.Active;
        }

        internal void BeginAction(Plan plan, ScreenFrame before, DateTime now)
        {
            if (plan == null) return;
            lock (sync)
            {
                TotalSteps++;
                PendingPlan = plan;
                PendingBefore = before;
                PendingAction = new ActionRecord
                {
                    Step = TotalSteps, Tool = plan.Action, Args = DescribeArgs(plan),
                    Precondition = plan.Precondition ?? "", Expected = plan.Expected ?? "",
                    Signature = Signature(plan), AtUtc = now, Outcome = "执行中"
                };
                if (Status != MissionStatus.Blocked) Status = MissionStatus.Acting;
            }
        }

        internal void CompleteAction(StepResult result, long durationMs = 0)
        {
            if (result == null) return;
            lock (sync)
            {
                var record = PendingAction;
                if (record != null)
                {
                    record.Outcome = result.Label;
                    record.Detail = result.Detail ?? "";
                    record.Evidence = result.Evidence ?? "";
                    record.Verified = result.IsSuccess;
                    record.DurationMs = durationMs;
                    Actions.Add(record);
                    while (Actions.Count > MaxActions) Actions.RemoveAt(0);
                }
                Plan attempted = PendingPlan;
                PendingAction = null;
                PendingPlan = null;
                PendingBefore = null;
                LastResult = (record == null ? "" : record.Tool + " → ") + result.Summary;
                if (attempted != null && attempted.IsInput) EffectUnclear = !result.IsSuccess;
                if (!result.IsSuccess)
                {
                    LastFailure = result.Summary;
                    var active = ActiveSubtask();
                    if (active != null)
                    {
                        active.Attempts++;
                        active.Failures++;
                        active.LastError = result.Summary;
                        if (result.Outcome == StepOutcome.Unverified || result.Outcome == StepOutcome.Failed) active.Status = SubtaskStatus.Failed;
                    }
                    if (Status != MissionStatus.Blocked) Status = MissionStatus.Replanning;
                }
                else
                {
                    var active = ActiveSubtask();
                    if (active != null)
                    {
                        if (active.Status == SubtaskStatus.Failed) active.Status = SubtaskStatus.Active;
                        if (result.Evidence.Length > 0 && active.Evidence.Length == 0) active.Evidence = result.Evidence;
                    }
                    if (Status != MissionStatus.Blocked) Status = MissionStatus.Planning;
                }
            }
        }

        // Count a failed attempt for one action signature. Returns true when
        // the limit is reached and the task state becomes Blocked.
        internal bool NoteFailure(Plan plan, string signature, string reason)
        {
            lock (sync)
            {
                string key = signature ?? (plan == null ? "" : Signature(plan));
                int count;
                Failures.TryGetValue(key, out count);
                count++;
                Failures[key] = count;
                LastFailure = Shorten(reason, 200);
                LastResult = "失败（第 " + count + " 次，上限 " + RetryLimit + "）：" + LastFailure;
                if (plan != null && plan.IsInput) EffectUnclear = true;
                var active = ActiveSubtask();
                if (active != null) { active.Attempts++; active.Failures++; active.LastError = LastFailure; }
                if (count >= RetryLimit)
                {
                    Status = MissionStatus.Blocked;
                    BlockedReason = "同一动作已连续失败 " + count + " 次：" + LastFailure;
                    return true;
                }
                if (Status != MissionStatus.Blocked) Status = MissionStatus.Replanning;
                return false;
            }
        }

        internal bool NoteBlocked(string reason)
        {
            lock (sync)
            {
                LastFailure = Shorten(reason, 200);
                LastResult = "受阻：" + LastFailure;
                Status = MissionStatus.Blocked;
                BlockedReason = LastFailure;
                return true;
            }
        }

        internal int RejectCompletion(string issue)
        {
            lock (sync)
            {
                Rejections++;
                LastResult = "完成校验未通过：" + issue;
                LastFailure = LastResult;
                Status = MissionStatus.Replanning;
                return Rejections;
            }
        }

        internal void WaitingUser(string question)
        {
            lock (sync)
            {
                Status = MissionStatus.WaitingUser;
                if (!String.IsNullOrEmpty(question)) LastResult = "等待用户：" + Shorten(question, 160);
            }
        }

        internal void NoteObservation(ScreenFrame frame, string summary, DateTime now)
        {
            if (frame == null) return;
            lock (sync)
            {
                string signature = SignatureForFrame(frame);
                ObservationRecord last = Observations.Count == 0 ? null : Observations[Observations.Count - 1];
                bool changed = last == null || last.Signature != signature;
                if (!changed && TotalSteps - last.Step < 5 && (summary ?? "") == last.Summary) return;
                if (!changed && TotalSteps - last.Step < 3) return;
                Observations.Add(new ObservationRecord
                {
                    Step = TotalSteps, Title = Shorten(frame.ForegroundTitle ?? "", 80), Summary = Shorten(summary ?? "", 120),
                    Signature = signature, Changed = changed, AtUtc = now
                });
                while (Observations.Count > MaxObservations) Observations.RemoveAt(0);
            }
        }

        static string SignatureForFrame(ScreenFrame frame)
        {
            string data = frame.DataUrl ?? "";
            return data.Length + ":" + data.GetHashCode();
        }

        internal void ArmCapture(int seconds, Plan plan)
        {
            lock (sync)
            {
                CaptureArmed = true;
                CaptureCompleted = false;
                CaptureSeconds = seconds;
                LastCapture = null;
                CaptureSignature = plan == null ? "" : Signature(plan);
                if (Status != MissionStatus.Blocked) Status = MissionStatus.Acting;
                LastResult = "已启动延时截图倒计时（" + seconds + " 秒）；请在到期前用其他动作打开目标，再等待自动捕获结果";
            }
        }

        internal bool CompleteCapture(CaptureOutcome outcome)
        {
            lock (sync)
            {
                CaptureArmed = false;
                CaptureCompleted = true;
                LastCapture = outcome;
                LastResult = outcome == null ? "延时截图没有返回结果" : outcome.Summary;
                if (outcome != null && !outcome.Success)
                {
                    LastFailure = LastResult;
                    string key = outcome.Signature.Length > 0 ? outcome.Signature : CaptureSignature;
                    int count;
                    Failures.TryGetValue(key, out count);
                    count++;
                    Failures[key] = count;
                    var active = ActiveSubtask();
                    if (active != null) { active.Attempts++; active.Failures++; active.LastError = LastFailure; }
                    if (count >= RetryLimit)
                    {
                        Status = MissionStatus.Blocked;
                        BlockedReason = "延时截图连续未通过验证 " + count + " 次：" + Shorten(outcome.Detail, 120);
                        return true;
                    }
                    Status = MissionStatus.Replanning;
                    return false;
                }
                if (Status == MissionStatus.Acting) Status = MissionStatus.Planning;
                return false;
            }
        }

        internal void CancelCapture(string reason)
        {
            lock (sync)
            {
                if (!CaptureArmed) return;
                CaptureArmed = false;
                CaptureCompleted = true;
                var outcome = CaptureTools.Fail(reason, CaptureSignature);
                LastCapture = outcome;
                LastResult = outcome.Summary;
                if (Status == MissionStatus.Acting) Status = MissionStatus.Planning;
            }
        }

        internal string CompletionIssue()
        {
            lock (sync)
            {
                if (CaptureArmed && !CaptureCompleted)
                    return "延时截图倒计时尚未结束，捕获与验证还没有结果；请先用 wait 或打开目标，等自动捕获结果返回后再结束";
                if (Status == MissionStatus.Blocked && BlockedReason.Length > 0)
                    return "任务已受阻（" + BlockedReason + "），请改用其他方式或 ask 说明障碍，不要重复同一动作";
                return null;
            }
        }

        internal void Pause(string reason)
        {
            lock (sync)
            {
                if (Status == MissionStatus.Completed || Status == MissionStatus.Stopped) return;
                Status = MissionStatus.Paused;
                if (!String.IsNullOrEmpty(reason)) LastResult = "已暂停：" + Shorten(reason, 100);
            }
        }

        internal void ResumeFromObservation()
        {
            lock (sync)
            {
                if (Status != MissionStatus.Paused) return;
                Status = MissionStatus.Planning;
                LastResult = "已从最新画面恢复，请重新核对当前状态";
            }
        }

        internal void Stop()
        {
            lock (sync)
            {
                Status = MissionStatus.Stopped;
                PendingAction = null;
                PendingPlan = null;
                PendingBefore = null;
                if (CaptureArmed)
                {
                    CaptureArmed = false;
                    CaptureCompleted = true;
                    LastCapture = CaptureTools.Fail("任务已停止，倒计时取消", CaptureSignature);
                    LastResult = LastCapture.Summary;
                }
            }
        }

        internal void Complete(string note)
        {
            lock (sync)
            {
                Status = MissionStatus.Completed;
                for (int i = 0; i < Subtasks.Count; i++)
                    if (Subtasks[i].Status != SubtaskStatus.Skipped) Subtasks[i].Status = SubtaskStatus.Done;
                LastResult = "已完成" + (String.IsNullOrEmpty(note) ? "" : "：" + Shorten(note, 160));
            }
        }

        internal static string Signature(Plan plan)
        {
            if (plan == null) return "";
            string target = plan.Target ?? "";
            string key = plan.Key ?? "";
            string cell = plan.Cell ?? "";
            return String.Join("|", new[]
            {
                plan.Action, plan.X.ToString(), plan.Y.ToString(), plan.X2.ToString(), plan.Y2.ToString(),
                plan.Seconds.ToString(), plan.ExpectChange ? "1" : "0", target, key, cell
            });
        }

        internal static string DescribeArgs(Plan plan)
        {
            if (plan == null) return "";
            var parts = new List<string>();
            if (plan.HasPoint) parts.Add("x=" + plan.X + ",y=" + plan.Y);
            if (plan.HasEnd) parts.Add("x2=" + plan.X2 + ",y2=" + plan.Y2);
            if (plan.Action == "delayed_capture") parts.Add("seconds=" + plan.Seconds + ",expect_change=" + (plan.ExpectChange ? "true" : "false"));
            if (plan.Action == "wait") parts.Add("ms=" + plan.Ms);
            if (plan.Action == "zoom") parts.Add("region=" + plan.ZoomX + "," + plan.ZoomY + "," + plan.ZoomW + "," + plan.ZoomH);
            if (plan.Action == "type" || plan.Action == "fill") parts.Add("text_len=" + (plan.Text ?? "").Length);
            if (plan.Action == "key") parts.Add("key=" + plan.Key);
            if (plan.Action == "scroll") parts.Add("delta=" + plan.Delta);
            if (!String.IsNullOrEmpty(plan.Target)) parts.Add("target=“" + plan.Target + "”");
            if (plan.Options != null && plan.Options.Length > 0) parts.Add("options=" + plan.Options.Length);
            if (plan.Action == "plan" && plan.Steps != null) parts.Add("steps=" + plan.Steps.Count);
            return String.Join(" ", parts.ToArray());
        }

        internal string SignatureForCapture()
        {
            lock (sync) return CaptureSignature;
        }

        internal int FailureCount(string signature)
        {
            lock (sync)
            {
                int value;
                return signature != null && Failures.TryGetValue(signature, out value) ? value : 0;
            }
        }

        internal string BlockReport(string heading)
        {
            lock (sync)
            {
                var text = new StringBuilder();
                text.Append(heading ?? "任务受阻");
                if (BlockedReason.Length > 0) text.Append("；卡点：").Append(Shorten(BlockedReason, 160));
                else if (LastFailure.Length > 0) text.Append("；最近失败：").Append(Shorten(LastFailure, 160));
                var done = new List<string>();
                var open = new List<string>();
                foreach (var s in Subtasks)
                {
                    if (s.Status == SubtaskStatus.Done) done.Add(s.Title + (s.Evidence.Length > 0 ? "（证据：" + Shorten(s.Evidence, 40) + "）" : ""));
                    else if (s.Status != SubtaskStatus.Skipped) open.Add(s.Title + "（" + s.Status + "）");
                }
                if (done.Count > 0) text.Append("；已完成：").Append(Shorten(String.Join("；", done.ToArray()), 220));
                if (open.Count > 0) text.Append("；未完成：").Append(Shorten(String.Join("；", open.ToArray()), 160));
                int verified = 0, unverified = 0;
                foreach (var a in Actions)
                {
                    if (a.Verified) verified++;
                    else if (a.Outcome == "未验证" || a.Outcome == "失败" || a.Outcome == "超时" || a.Outcome == "阻塞") unverified++;
                }
                text.Append("；已验证动作 ").Append(verified).Append(" 个，未验证/失败 ").Append(unverified).Append(" 个");
                if (EffectUnclear) text.Append("；上一步是否已生效尚未确认，先核对画面再重试，避免重复有副作用的操作");
                if (PendingAction != null) text.Append("；尚有未核对的动作 ").Append(PendingAction.Tool);
                text.Append("。可换入口、搜索策略或工具，或说明所需的最少帮助。");
                return text.ToString();
            }
        }

        internal string DeliverySummary()
        {
            lock (sync)
            {
                var verified = new List<string>();
                var unverified = new List<string>();
                var unfinished = new List<string>();
                foreach (var s in Subtasks)
                {
                    if (s.Status == SubtaskStatus.Done) verified.Add(s.Title + (s.Evidence.Length > 0 ? "（" + Shorten(s.Evidence, 40) + "）" : ""));
                    else if (s.Status != SubtaskStatus.Skipped) unfinished.Add(s.Title + "（" + s.Status + "）");
                }
                foreach (var a in Actions)
                {
                    if (a.Outcome == "未验证" || a.Outcome == "失败" || a.Outcome == "超时" || a.Outcome == "阻塞")
                        unverified.Add(a.Tool + (a.Detail.Length > 0 ? "：" + Shorten(a.Detail, 32) : ""));
                    else if (verified.Count == 0 && a.Verified && a.Evidence.Length > 0)
                        verified.Add(Shorten(a.Evidence, 40));
                }
                var text = new StringBuilder("交付核对：已验证 ");
                text.Append(verified.Count == 0 ? "无" : Shorten(String.Join("；", verified.ToArray()), 160));
                text.Append("；未验证 ").Append(unverified.Count == 0 ? "无" : Shorten(String.Join("；", unverified.ToArray()), 120));
                text.Append("；未完成 ").Append(unfinished.Count == 0 ? "无" : Shorten(String.Join("；", unfinished.ToArray()), 120));
                if (EffectUnclear) text.Append("；上一步效果待确认");
                return text.ToString();
            }
        }

        internal string Brief()
        {
            lock (sync)
            {
                var text = new StringBuilder();
                text.Append("目标：").Append(Shorten(Goal, 200));
                if (Constraints.Length > 0) text.Append("；约束：").Append(Shorten(Constraints, 160));
                if (SuccessCriteria.Length > 0) text.Append("；成功条件：").Append(Shorten(SuccessCriteria, 120));
                text.Append("；状态：").Append(Status).Append("；第 ").Append(TotalSteps).Append(" 步");
                text.Append('\n');
                if (LatestInstruction.Length > 0) text.Append("最新用户指令（优先于旧目标、旧计划与长期偏好）：").Append(Shorten(LatestInstruction, 160)).Append('\n');
                if (Subtasks.Count > 0)
                {
                    text.Append("子任务（").Append(Math.Min(CurrentStage + 1, Subtasks.Count)).Append('/').Append(Subtasks.Count).Append("）：");
                    for (int i = 0; i < Subtasks.Count; i++)
                    {
                        var s = Subtasks[i];
                        if (i > 0) text.Append("；");
                        text.Append("[").Append(s.Id).Append(' ').Append(s.Status).Append("] ").Append(Shorten(s.Title, 36));
                        if (s.DependsOn.Count > 0) text.Append("（依赖 ").Append(String.Join(",", s.DependsOn.ToArray())).Append("）");
                        if (s.Failures > 0) text.Append(" 失败").Append(s.Failures).Append('/').Append(RetryLimit);
                        if (s.Evidence.Length > 0) text.Append(" 证据：").Append(Shorten(s.Evidence, 40));
                    }
                    text.Append('\n');
                }
                if (LastPrecondition.Length > 0) text.Append("本步前提：").Append(Shorten(LastPrecondition, 120)).Append('\n');
                if (LastExpectation.Length > 0) text.Append("本步预期：").Append(Shorten(LastExpectation, 100)).Append('\n');
                if (LastResult.Length > 0) text.Append("上一步结果：").Append(Shorten(LastResult, 240)).Append('\n');
                if (EffectUnclear) text.Append("注意：上一步操作可能已生效但尚未确认，先核对最新画面/页面是否已经生效，再决定重试或换方法；不要重复有副作用的操作。\n");
                if (LastFailure.Length > 0 && LastFailure != LastResult) text.Append("最近失败：").Append(Shorten(LastFailure, 160)).Append('\n');
                if (CaptureArmed) text.Append("延时截图：倒计时 ").Append(CaptureSeconds).Append(" 秒进行中，到期自动捕获并验证\n");
                else if (LastCapture != null) text.Append("延时截图结果：").Append(Shorten(LastCapture.Summary, 220)).Append('\n');
                if (Observations.Count > 0)
                {
                    text.Append("关键观察：");
                    int start = Math.Max(0, Observations.Count - 3);
                    for (int i = start; i < Observations.Count; i++)
                    {
                        if (i > start) text.Append("；");
                        text.Append("#").Append(Observations[i].Step).Append(' ').Append(Shorten(Observations[i].Title, 36));
                        if (Observations[i].Summary.Length > 0) text.Append(" · ").Append(Shorten(Observations[i].Summary, 50));
                        if (Observations[i].Changed) text.Append("（已变化）");
                    }
                    text.Append('\n');
                }
                if (Actions.Count > 0)
                {
                    text.Append("已执行：");
                    int start = Math.Max(0, Actions.Count - 4);
                    for (int i = start; i < Actions.Count; i++)
                    {
                        if (i > start) text.Append("；");
                        var a = Actions[i];
                        text.Append(a.Step).Append(".").Append(a.Tool);
                        if (a.Args.Length > 0) text.Append("(").Append(Shorten(a.Args, 40)).Append(")");
                        text.Append("→").Append(a.Outcome);
                    }
                    text.Append('\n');
                }
                if (Failures.Count > 0)
                {
                    text.Append("失败与重试（上限 ").Append(RetryLimit).Append("）：");
                    int shown = 0;
                    foreach (var pair in Failures)
                    {
                        if (shown++ > 0) text.Append("；");
                        text.Append(Shorten(pair.Key, 60)).Append(" ×").Append(pair.Value);
                        if (shown >= 4) break;
                    }
                    text.Append('\n');
                }
                if (Status == MissionStatus.Blocked && BlockedReason.Length > 0)
                    text.Append("受阻原因：").Append(Shorten(BlockedReason, 160)).Append('\n');
                string value = text.ToString();
                return value.Length <= 1900 ? value : value.Substring(0, 1900);
            }
        }

        internal TaskStateView View()
        {
            lock (sync)
            {
                var view = new TaskStateView
                {
                    Goal = Goal, Constraints = Constraints, SuccessCriteria = SuccessCriteria,
                    LatestInstruction = LatestInstruction, EffectUnclear = EffectUnclear,
                    LastResult = LastResult, LastFailure = LastFailure, BlockedReason = BlockedReason,
                    Status = Status, CurrentStage = CurrentStage, TotalSteps = TotalSteps, Rejections = Rejections,
                    RetryLimit = RetryLimit, CaptureArmed = CaptureArmed, CaptureCompleted = CaptureCompleted,
                    CaptureSeconds = CaptureSeconds, LastCapture = LastCapture
                };
                foreach (var s in Subtasks)
                    view.Subtasks.Add(new SubtaskInfo
                    {
                        Id = s.Id, Title = s.Title, DependsOn = String.Join(",", s.DependsOn.ToArray()),
                        Evidence = s.Evidence, Precondition = s.Precondition, SuccessCriteria = s.SuccessCriteria,
                        LastError = s.LastError, Status = s.Status, Attempts = s.Attempts, Failures = s.Failures
                    });
                foreach (var a in Actions)
                    view.Actions.Add(a.Step + "." + a.Tool + "(" + a.Args + ")→" + a.Outcome + (a.Expected.Length > 0 ? " 预期:" + a.Expected : ""));
                foreach (var o in Observations) view.Observations.Add("#" + o.Step + " " + o.Title + (o.Changed ? "（已变化）" : ""));
                foreach (var pair in Failures) view.Failures[pair.Key] = pair.Value;
                return view;
            }
        }

        static string Shorten(string value, int max)
        {
            if (String.IsNullOrEmpty(value)) return "";
            string text = value.Replace('\r', ' ').Replace('\n', ' ').Trim();
            return text.Length <= max ? text : text.Substring(0, max) + "…";
        }
    }
}
