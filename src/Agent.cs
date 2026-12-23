using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace ComputerUse
{
    internal sealed class Agent
    {
        readonly AppSettings settings;
        readonly ModelClient model;
        readonly RealtimeSession realtime;
        readonly AnnotationWindow overlay;
        readonly ExecutionGate gate = new ExecutionGate();
        MicrophoneStream microphone;
        CancellationTokenSource stop;
        TaskCompletionSource<bool> confirmation;
        string task;
        readonly object transcriptGate = new object();
        string liveTranscript = "";

        public event Action<string> Message;
        public event Action<Phase, string> StateChanged;
        public event Action<string> SessionChanged;
        public bool IsRunning { get { return stop != null; } }
        public bool IsPaused { get { return gate.IsPaused; } }

        public Agent(AppSettings settings, AnnotationWindow overlay)
        {
            this.settings = settings; this.model = new ModelClient(settings); this.realtime = new RealtimeSession(model); this.overlay = overlay;
            this.realtime.StatusChanged += delegate(string status) { var handler = SessionChanged; if (handler != null) handler(status); };
        }

        public void AttachMicrophone(MicrophoneStream stream)
        {
            microphone = stream;
        }

        public void SetLiveTranscript(string text)
        {
            lock (transcriptGate) liveTranscript = text ?? "";
        }

        string ConsumeLiveTranscript()
        {
            lock (transcriptGate)
            {
                string value = liveTranscript;
                liveTranscript = "";
                return value;
            }
        }

        public Task StartAsync(string userTask)
        {
            if (IsRunning) throw new UserError("当前已有任务在运行。");
            if (String.IsNullOrWhiteSpace(userTask)) throw new UserError("请先输入任务。");
            task = userTask.Trim();
            stop = new CancellationTokenSource();
            gate.Reset();
            return LoopAsync(stop.Token);
        }

        public void TogglePause()
        {
            if (!IsRunning) return;
            bool paused = gate.TogglePause();
            if (paused)
            {
                realtime.Interrupt();
                State(Phase.Paused, "已暂停，等待继续");
            }
            else State(Phase.Watching, "继续执行");
        }

        public void Stop()
        {
            var source = stop;
            if (source != null) source.Cancel();
            realtime.Interrupt();
            var pending = confirmation;
            if (pending != null) pending.TrySetResult(false);
        }

        public void Dispose()
        {
            Stop();
            realtime.Dispose();
        }

        public void Confirm(bool yes)
        {
            var pending = confirmation;
            if (pending != null) pending.TrySetResult(yes);
        }

        public void NotifyUserMouseActivity()
        {
            if (!IsRunning || !gate.Takeover()) return;
            realtime.Interrupt();
            Say("检测到鼠标接管，已自动暂停");
            State(Phase.Paused, "检测到鼠标接管，已暂停");
        }

        async Task LoopAsync(CancellationToken token)
        {
            string previous = "";
            using (var sampler = new ScreenSampler(settings))
            try
            {
                sampler.Start();
                State(Phase.Seeing, "读取屏幕");
                for (int step = 0; step < 200; step++)
                {
                    token.ThrowIfCancellationRequested();
                    await WaitPauseAsync(token);
                    State(Phase.Seeing, "读取屏幕 · 第 " + (step + 1) + " 步");
                    IList<ScreenFrame> frames = sampler.Snapshot();
                    if (frames.Count == 0)
                    {
                        using (ScreenObservation first = Screen.Capture(settings))
                        {
                            frames = new List<ScreenFrame> { new ScreenFrame(first.DataUrl, first.ForegroundTitle, first.Area, DateTime.UtcNow) };
                        }
                    }
                    ScreenFrame current = frames[frames.Count - 1];
                    string ocr = "";
                    if (String.Equals(settings.OcrMode, "on", StringComparison.OrdinalIgnoreCase))
                    {
                        using (ScreenObservation ocrShot = Screen.Capture(settings))
                            ocr = await Ocr.ReadAsync(ocrShot.Bitmap, settings.Locale, token);
                    }
                    State(Phase.Thinking, "持续观察屏幕 · 等待模型决定");
                    IList<AudioFrame> audio = microphone == null ? new List<AudioFrame>() : microphone.Snapshot();
                    string transcript = ConsumeLiveTranscript();
                    RealtimeMediaWindow media = RealtimeMediaWindow.Align(frames, audio, transcript);
                    Plan plan = null;
                    bool retryAfterPause = false;
                    try
                    {
                        plan = await realtime.DecideAsync(task, media, ocr, current.ForegroundTitle, previous, token);
                    }
                    catch (OperationCanceledException)
                    {
                        if (token.IsCancellationRequested) throw;
                        if (gate.IsPaused)
                        {
                            State(Phase.Paused, "实时请求已中断，等待继续");
                            retryAfterPause = true;
                        }
                        else throw;
                    }
                    if (retryAfterPause)
                    {
                        await WaitPauseAsync(token);
                        continue;
                    }
                    if (gate.IsPaused)
                    {
                        State(Phase.Paused, "已暂停，等待继续");
                        await WaitPauseAsync(token);
                        continue;
                    }
                    previous = plan.Describe();
                    if (!String.IsNullOrWhiteSpace(plan.Note)) Say("模型：" + plan.Note);
                    if (plan.Action == "done")
                    {
                        ClearOverlay(); Say("已完成：" + plan.Note); State(Phase.Done, "完成"); return;
                    }
                    if (plan.Action == "ask")
                    {
                        ShowOverlay(null, plan.Note);
                        Say("需要补充：" + plan.Note); State(Phase.Asking, "等待补充"); return;
                    }
                    if (plan.Action == "mark")
                    {
                        ShowOverlay(plan, plan.Note); Say("标注：" + plan.Note);
                        State(Phase.Watching, "屏幕标注中"); await Task.Delay(1200, token); continue;
                    }
                    if (settings.ControlMode == ControlMode.Guide)
                    {
                        if (plan.HasPoint) ShowOverlay(plan, plan.Note);
                        Say("指导模式只标注，不执行 " + plan.Describe());
                        State(Phase.Paused, "指导模式已暂停"); gate.Takeover(); continue;
                    }
                    if (Safety.NeedsReview(settings.ControlMode, plan, task))
                    {
                        ShowOverlay(plan, plan.Note);
                        State(Phase.Confirming, "等待你的确认");
                        bool yes = await AskConfirmationAsync(plan.Describe(), token);
                        ClearOverlay();
                        if (!yes) { Say("已拒绝这一步。"); State(Phase.Paused, "等待你的下一条指令"); gate.Takeover(); continue; }
                    }
                    else ClearOverlay();
                    State(Phase.Acting, plan.Describe());
                    Win32.Execute(plan, current.Area, delegate { token.ThrowIfCancellationRequested(); gate.WaitBlocking(token); });
                    State(Phase.Watching, "持续观察画面反馈");
                    await Task.Delay(settings.CaptureIntervalMs, token);
                }
                throw new UserError("达到单次任务的安全步数上限（200），已暂停。");
            }
            catch (OperationCanceledException) { Say("已停止。"); State(Phase.Idle, "已停止"); }
            catch (Exception error) { Say("错误：" + error.Message); State(Phase.Error, "已停止"); }
            finally
            {
                ClearOverlay();
                var source = stop; stop = null;
                if (source != null) source.Dispose();
                confirmation = null;
            }
        }

        async Task WaitPauseAsync(CancellationToken token)
        {
            await gate.WaitAsync(token);
        }

        async Task<bool> AskConfirmationAsync(string description, CancellationToken token)
        {
            confirmation = new TaskCompletionSource<bool>();
            using (token.Register(delegate { confirmation.TrySetCanceled(); }))
            {
                try { return await confirmation.Task; }
                catch (TaskCanceledException) { return false; }
                finally { confirmation = null; }
            }
        }

        void Say(string text) { var handler = Message; if (handler != null) handler(text); }
        void State(Phase phase, string text) { var handler = StateChanged; if (handler != null) handler(phase, text); }
        void ClearOverlay() { if (overlay != null) overlay.ClearMark(); }
        void ShowOverlay(Plan plan, string text) { if (overlay != null) overlay.ShowMark(plan, text); }
    }
}
