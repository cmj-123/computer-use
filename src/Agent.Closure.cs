using System;
using System.Collections.Generic;
using System.Drawing;
using System.Threading;
using System.Threading.Tasks;

namespace ComputerUse
{
    internal sealed partial class Agent
    {
        // ---- Task planning and closed-loop control -----------------------
        // Planner (ITaskPlanner) -> executable Plan -> tool gate (ToolRegistry)
        // -> existing input/observer path -> next fresh frame -> StepVerifier
        // -> TaskState ledger -> next planning round. Nothing here assumes a
        // fixed task script; every round is driven by the latest observation
        // and the previous verified result.
        ITaskPlanner planner;
        TaskState mission;
        ToolRegistry toolRegistry;
        readonly object captureGate = new object();
        CaptureJob captureJob;
        CaptureOutcome captureDone;

        internal sealed class CaptureJob
        {
            internal int Seconds;
            internal bool ExpectChange;
            internal DateTime ArmedAt, Deadline;
            internal ScreenFrame Before;
            internal string Signature = "";
            internal CancellationTokenSource Cancel;
        }

        internal TaskState LastMission { get; private set; }
        internal TaskState Mission { get { return mission; } }
        internal ToolRegistry Tools { get { return toolRegistry; } }
        internal ITaskPlanner Planner { get { return planner; } set { if (value != null) planner = value; } }
        // Host hooks. CaptureAvailable overrides the built-in capability probe
        // (used by tests and restricted hosts); CaptureDirectory overrides the
        // default %LOCALAPPDATA%\ComputerUse\captures folder.
        internal Func<bool> CaptureAvailable { get; set; }
        internal string CaptureDirectory { get; set; }
        UserMemory preferences;
        internal UserMemory Memory
        {
            get { if (preferences == null) preferences = new UserMemory(); return preferences; }
            set { preferences = value; }
        }
        // Wall-clock cap and per-run deadline. Tests may lower it.
        internal TimeSpan TaskTimeLimit = TimeSpan.FromMinutes(15);
        internal DateTime TaskDeadline = DateTime.MaxValue;

        internal string BlockMessage(string heading)
        {
            var current = mission;
            if (current == null) return heading ?? "任务受阻";
            current.NoteBlocked(heading);
            return current.BlockReport(heading);
        }

        void FailProgress(string reason)
        {
            try { progress.Failed(reason); }
            catch (UserError error)
            {
                var current = mission;
                if (current != null) current.NoteBlocked(error.Message);
                throw new UserError(current != null ? current.BlockReport(error.Message) : error.Message);
            }
        }

        bool VerifyProgress(Plan plan, string visible, WindowSurface[] windows, out string issue, string reportIssue)
        {
            try { return progress.Verify(plan, visible, windows, out issue, reportIssue); }
            catch (UserError error)
            {
                throw new UserError(BlockMessage(error.Message));
            }
        }

        // Durable preference written by a planner "memory" field. Never let a
        // damaged store or a sensitive value abort the running task.
        void RememberPreference(string note)
        {
            if (String.IsNullOrWhiteSpace(note)) return;
            try
            {
                bool replaced;
                Memory.Add(note, "preference", "", false, out replaced);
            }
            catch (Exception) { }
        }


        void BeginClosure()
        {
            if (planner == null) planner = new ModelPlanner(realtime);
            CancelCapture("新任务开始");
            lock (captureGate) { captureDone = null; }
            mission = new TaskState(task ?? "");
            toolRegistry = ToolRegistry.Create(independent != null, CaptureAvailableNow());
        }

        void EndClosure()
        {
            CancelCapture("任务结束");
            TaskState finished;
            lock (captureGate)
            {
                captureDone = null;
                finished = mission;
                mission = null;
            }
            if (finished != null)
            {
                if (!Completed && finished.Status != MissionStatus.Stopped && finished.Status != MissionStatus.Blocked)
                    finished.Stop();
                LastMission = finished;
            }
            toolRegistry = null;
        }

        internal bool CaptureAvailableNow()
        {
            var probe = CaptureAvailable;
            if (probe != null) return probe();
            return CaptureTools.CanCapture(View);
        }

        // Called from the loop after every fresh observation and before the
        // planner runs: collect any finished delayed capture, verify the
        // previous action against what is actually visible now, and record the
        // observation in the ledger.
        void UpdateMissionBeforePlanning(ScreenFrame current, string observedText, string hints)
        {
            if (mission == null) return;
            if (mission.View().Status == MissionStatus.Paused) mission.ResumeFromObservation();
            if (mission.PendingAction != null && mission.PendingPlan != null)
            {
                Plan pending = mission.PendingPlan;
                ScreenFrame before = mission.PendingBefore;
                string visible = (current.ForegroundTitle ?? "") + "\n" + (hints ?? "") + "\n" + (observedText ?? "");
                StepResult result = StepVerifier.Verify(pending, before, current, visible);
                mission.CompleteAction(result);
            }
            // The capture result is newer than the action that ran while the
            // countdown was pending, so it becomes the latest result.
            CaptureOutcome finished = TakeCapture();
            if (finished != null)
            {
                mission.CompleteCapture(finished);
                previous = "延时截图结果：" + finished.Summary + "。请根据验证结果决定下一步：成功则核对并结束，未通过则更换方式，不要把捕获当作已完成。";
                if (finished.Success) lastResult = finished.Summary;
                if (overlay != null) overlay.ClearMark();
            }
            string summary = String.IsNullOrEmpty(observedText) ? "" : observedText;
            mission.NoteObservation(current, summary, DateTime.UtcNow);
        }

        string PlanningContext(ScreenFrame current)
        {
            if (mission == null) return null;
            string brief = mission.Brief();
            string tools = toolRegistry == null ? "" : toolRegistry.Describe();
            string memory = "";
            try
            {
                string context = (task ?? "") + " " + (current != null ? (current.ForegroundTitle ?? "") : "") + " " +
                    mission.LatestInstruction + " " + previous;
                memory = Memory.ForPrompt(context);
            }
            catch (Exception) { }
            return brief + (memory.Length > 0 ? "\n" + memory : "") + "\n" + tools;
        }

        // Executor gate before dispatch. Returns false with a planner-facing
        // issue when the tool is unavailable this round.
        bool CheckTool(Plan plan, out string issue)
        {
            issue = "";
            if (toolRegistry == null) return true;
            return toolRegistry.Validate(plan, CaptureAvailableNow(), out issue);
        }

        void RecordToolRejected(Plan plan, string issue)
        {
            if (mission == null) return;
            mission.NoteFailure(plan, "tool:" + (plan == null ? "" : plan.Action), issue);
        }

        bool MissionBlocked(string fallback)
        {
            if (mission == null) return false;
            var view = mission.View();
            if (view.Status != MissionStatus.Blocked) return false;
            if (fallback != null && fallback.Length > 0) return true;
            return true;
        }

        void ReleaseInputs()
        {
            try { Win32.ReleaseAll(); } catch (Exception) { }
        }

        // ---- delayed capture ---------------------------------------------
        void ArmDelayedCapture(Plan plan, ScreenFrame current, ScreenSampler sampler, CancellationToken token)
        {
            var owner = mission;
            if (owner == null || owner.View().Status == MissionStatus.Stopped) return;
            CancelCapture("被新的延时截图替换");
            var job = new CaptureJob
            {
                Seconds = plan.Seconds, ExpectChange = plan.ExpectChange, ArmedAt = DateTime.UtcNow,
                Deadline = DateTime.UtcNow.AddSeconds(plan.Seconds), Before = current,
                Signature = TaskState.Signature(plan), Cancel = new CancellationTokenSource()
            };
            lock (captureGate)
            {
                if (!Object.ReferenceEquals(mission, owner) || owner.View().Status == MissionStatus.Stopped) return;
                captureJob = job;
                captureDone = null;
            }
            owner.CompleteAction(StepResult.Succeeded("已启动 " + plan.Seconds + " 秒倒计时；到期自动捕获、保存并验证画面变化", "", false));
            owner.ArmCapture(plan.Seconds, plan);
            State(Phase.Watching, "延时截图 · " + plan.Seconds + " 秒后自动捕获");
            previous = "已启动延时截图倒计时（" + plan.Seconds + " 秒）。请在到期前用其他动作打开目标（例如右键菜单），并等待自动捕获结果；倒计时未结束前不要 done。";
            if (overlay != null)
            {
                try { overlay.ShowMark(null, "延时截图 · " + plan.Seconds + " 秒后自动捕获", Win32.VirtualScreen); }
                catch (Exception) { }
            }
            StartCaptureJob(job, sampler, token);
        }

        void StartCaptureJob(CaptureJob job, ScreenSampler sampler, CancellationToken taskToken)
        {
            string directory = CaptureDirectory;
            Task.Run(async delegate
            {
                CaptureOutcome outcome = null;
                try
                {
                    using (var linked = CancellationTokenSource.CreateLinkedTokenSource(taskToken, job.Cancel.Token))
                    {
                        TimeSpan wait = job.Deadline - DateTime.UtcNow;
                        if (wait > TimeSpan.Zero) await Task.Delay(wait, linked.Token).ConfigureAwait(false);
                        var frames = await sampler.FreshAsync(job.Deadline, job.Deadline.AddMilliseconds(-1), linked.Token).ConfigureAwait(false);
                        ScreenFrame after = frames != null && frames.Count > 0 ? frames[frames.Count - 1] : null;
                        outcome = CaptureTools.SaveFrame(after, job.Before, job.ExpectChange, directory, job.Signature);
                    }
                }
                catch (OperationCanceledException) { outcome = CaptureTools.Fail("倒计时被暂停、停止或接管取消，未完成捕获", job.Signature); }
                catch (FrameUnavailable) { outcome = CaptureTools.Fail("倒计时结束时屏幕画面不可用", job.Signature); }
                catch (UserError error) { outcome = CaptureTools.Fail("倒计时期间无法取得新画面：" + error.Message, job.Signature); }
                catch (Exception error) { outcome = CaptureTools.Fail("延时截图失败：" + error.Message, job.Signature); }
                lock (captureGate)
                {
                    if (!Object.ReferenceEquals(captureJob, job)) return;
                    captureJob = null;
                    captureDone = outcome;
                }
            });
        }

        CaptureOutcome TakeCapture()
        {
            lock (captureGate) { var value = captureDone; captureDone = null; return value; }
        }

        bool CapturePending()
        {
            lock (captureGate) return captureJob != null || captureDone != null;
        }

        void CancelCapture(string reason)
        {
            CaptureJob job;
            TaskState owner;
            lock (captureGate)
            {
                job = captureJob;
                captureJob = null;
                captureDone = null;
                owner = mission;
            }
            if (job != null)
            {
                try { job.Cancel.Cancel(); } catch (ObjectDisposedException) { }
            }
            // Idempotent: also clears a capture armed by a step that raced with stop.
            if (owner != null) owner.CancelCapture("倒计时被暂停、停止或接管取消（" + (reason ?? "") + "）");
        }

        // When a wait is running and the delayed capture already finished,
        // stop waiting so the planner can see its result right away.
        bool CaptureFinished()
        {
            lock (captureGate) return captureDone != null;
        }
    }
}
