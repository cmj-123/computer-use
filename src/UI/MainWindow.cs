using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace ComputerUse
{
    internal sealed partial class MainWindow : Window
    {
        [DllImport("user32.dll")] static extern bool SetWindowDisplayAffinity(IntPtr hwnd, uint affinity);
        readonly AppSettings settings;
        readonly UserMemory preferences;
        readonly AnnotationWindow overlay;
        readonly Agent agent;
        readonly VoiceSpeaker speaker;
        readonly bool previewMode;
        internal readonly VoiceIsland island;
        internal readonly TaskQueue queue = new TaskQueue();
        internal Phase phase;
        readonly DispatcherTimer dismiss = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
        readonly DispatcherTimer forget = new DispatcherTimer { Interval = TimeSpan.FromMinutes(3) };
        readonly DispatcherTimer foreground = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150) };
        IntPtr lastTarget;
        uint lastPid;
        string feedback = "", message = "", sessionStatus = "空闲";
        ConfirmWindow confirmationWindow;
        bool closing, pressed, pointerDragging, micPress;
        Point pointerDown, dragOrigin;
        ContextMenu menu;

        public MainWindow(bool preview = false, bool inspect = false, AppSettings configured = null, UserMemory memory = null)
        {
            previewMode = preview;
            preferences = memory ?? new UserMemory();
            settings = preview ? new AppSettings() : configured ?? AppSettings.Load();
            speaker = preview ? new VoiceSpeaker(delegate { }) : new VoiceSpeaker { Enabled = settings.SpeechEnabled };
            Title = "Computer Use";
            island = new VoiceIsland(CurrentLevel, SystemParameters.ClientAreaAnimation && !SystemParameters.HighContrast);
            Width = island.Root.Width; Height = island.Root.Height;
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ShowInTaskbar = preview;
            ShowActivated = false;
            Topmost = true;
            ResizeMode = ResizeMode.NoResize;
            WindowStartupLocation = WindowStartupLocation.Manual;
            Content = island.Root;
            PositionWindow();
            Loaded += delegate
            {
                bool excluded = SetWindowDisplayAffinity(new WindowInteropHelper(this).Handle, 0x11);
                bool live = excluded && !SystemParameters.HighContrast;
                Action freeze = preview && inspect ? (Action)delegate { SetWindowDisplayAffinity(new WindowInteropHelper(this).Handle, 0); } : null;
                if (live) new GlassBackdrop(this, island, freeze);
                else island.SetGlass(null);
                if (preview) Title = "Computer Use · " + (live ? "Glass" : "Tint");
            };
            Closed += MainWindow_Closed;
            dismiss.Tick += delegate { dismiss.Stop(); if (!queue.Running && phase != Phase.Asking) SetState("", Phase.Idle); };
            island.Mic.Click += delegate { Primary(); };
            island.More.Click += delegate { OpenMenu(); };
            island.Body.MouseRightButtonUp += delegate(object sender, MouseButtonEventArgs e) { e.Handled = true; OpenMenu(); };
            island.Status.Click += delegate
            {
                if (phase == Phase.Confirming && confirmationWindow != null) confirmationWindow.Activate();
                else if (phase == Phase.Asking) island.Input.Focus();
                else if (queue.Running) PauseResume();
                else if ((phase == Phase.Done || phase == Phase.Error) && feedback.Length > 0) ShowFeedback();
                else if (queue.Count > 0) OpenMenu();
                else if (numberSet != null) { ClearNumbers(true); SetState("已隐藏编号", Phase.Idle); }
                else if (Listening) ToggleVoice();
                else SetState("", Phase.Idle);
            };
            island.Body.PreviewMouseLeftButtonDown += SurfaceDown;
            island.Body.PreviewMouseMove += SurfaceMove;
            island.Body.PreviewMouseLeftButtonUp += SurfaceUp;
            island.Body.LostMouseCapture += delegate { pressed = false; island.Press(false); };
            island.Input.PreviewKeyDown += InputKey;
            island.Input.GotKeyboardFocus += delegate { if (!preview && !settings.Independent && agent.IsRunning && !agent.Reviewing) agent.TakeOver("正在编辑"); };
            PreviewKeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (preview && e.Key == Key.Escape && !island.HasDraft)
                {
                    if (queue.Running || Listening) StopAll(); else Close();
                    e.Handled = true;
                }
            };
            if (preview) return;
            if(settings.Independent) PackagedApps.Prepare();
            overlay = new AnnotationWindow();
            agent = new Agent(settings, overlay) { InteractiveQuestions = true, ConversationEnabled = true, Memory = preferences };
            forget.Tick += delegate {
                forget.Stop();
                if (!queue.Running) agent.Forget();
            };
            agent.QuestionArea = () => System.Windows.Forms.Screen.FromHandle(new WindowInteropHelper(this).Handle).WorkingArea;
            agent.PointerHome = AssistantBounds;
            agent.Message += messageText => SpeakFeedback(messageText);
            agent.StateChanged += Agent_StateChanged;
            agent.SessionChanged += status => PostToUi(delegate { sessionStatus = status; Refresh(); });
            foreground.Tick += delegate { RememberTarget(); };
            Win32.EscapePressed += EscapePressed;
            Win32.StartEscapeMonitor();
            if (!Win32.EscapeMonitorActive)
                SetState("全局 Esc 不可用 · 请用停止按钮",Phase.Error);
            ConfigureInputMode();
        }

        // Physical pixel bounds of the floating island capsule. The virtual
        // mouse runs out from its nearest edge, so the launch follows the
        // window wherever the user dragged it. Safe to call from any thread.
        internal System.Drawing.Rectangle AssistantBounds()
        {
            try
            {
                if (Dispatcher.CheckAccess())
                {
                    var body = island.Body;
                    if (body == null || body.ActualWidth < 1 || body.ActualHeight < 1) return System.Drawing.Rectangle.Empty;
                    Point a = body.PointToScreen(new Point(0, 0));
                    Point b = body.PointToScreen(new Point(body.ActualWidth, body.ActualHeight));
                    int cw = (int)Math.Round(b.X - a.X), ch = (int)Math.Round(b.Y - a.Y);
                    return cw < 2 || ch < 2 ? System.Drawing.Rectangle.Empty :
                        new System.Drawing.Rectangle((int)Math.Round(a.X), (int)Math.Round(a.Y), cw, ch);
                }
                var rect = WindowSurface.Rect(new WindowInteropHelper(this).Handle);
                if (rect.Width < 4 || rect.Height < 4) return System.Drawing.Rectangle.Empty;
                double sx = rect.Width / 340.0, sy = rect.Height / 104.0;
                return new System.Drawing.Rectangle(rect.Left + (int)Math.Round(16 * sx), rect.Top + (int)Math.Round(12 * sy),
                    Math.Max(2, (int)Math.Round(308 * sx)), Math.Max(2, (int)Math.Round(46 * sy)));
            }
            catch (InvalidOperationException) { return System.Drawing.Rectangle.Empty; }
        }

        void ConfigureInputMode()
        {
            System.Windows.Automation.AutomationProperties.SetHelpText(this,
                (settings.Independent ? "独立指针" : "前台模式") + (Win32.EscapeMonitorActive ? " · Esc 停止" : " · 按钮停止"));
            Win32.UserMouseActivity -= UserMouseActivity;
            Win32.UserKeyActivity -= UserKeyActivity;
            RememberTarget();
            foreground.Start();
            if (settings.Independent)
            {
                Win32.StopMouseMonitor();
                return;
            }
            Win32.UserMouseActivity += UserMouseActivity;
            Win32.UserKeyActivity += UserKeyActivity;
            Win32.StartMouseMonitor();
        }

        internal void ShowExisting()
        {
            if (closing) return;
            if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
            if (!IsVisible) Show();
            if (!queue.Running && !Listening && phase == Phase.Idle && !island.HasDraft)
            {
                PositionWindow();
                SetState(settings.Independent ? "独立指针 · 可以开始" : "可以开始",Phase.Idle);
            }
        }

        void RememberTarget()
        {
            IntPtr hwnd = Win32.GetForegroundWindow();
            if (hwnd != IntPtr.Zero && !Win32.OwnWindow(hwnd))
            {
                lastTarget = hwnd;
                lastPid = WindowSurface.Owner(hwnd);
            }
        }

        void RestoreTarget()
        {
            if (previewMode || settings.Independent) return;
            RememberTarget();
            if (lastTarget != IntPtr.Zero && Win32.OwnWindow(Win32.GetForegroundWindow())) Win32.SetForegroundWindow(lastTarget);
        }

        void PostToUi(Action action)
        {
            Dispatcher.BeginInvoke((Action)delegate { if (!closing) action(); });
        }

        void SurfaceDown(object sender, MouseButtonEventArgs e)
        {
            if (island.More.IsMouseOver || (island.Input.IsMouseOver && (island.Input.IsKeyboardFocused || island.HasDraft))) return;
            micPress = island.Mic.IsMouseOver;
            pointerDown = PointToScreen(e.GetPosition(this));
            dragOrigin = PointToScreen(new Point());
            pointerDragging = false;
            pressed = island.Body.CaptureMouse();
            if (pressed && micPress) island.Press(true);
            e.Handled = pressed;
        }

        internal static bool DragThreshold(Vector delta)
        {
            return Math.Abs(delta.X) >= SystemParameters.MinimumHorizontalDragDistance ||
                   Math.Abs(delta.Y) >= SystemParameters.MinimumVerticalDragDistance;
        }

        void SurfaceMove(object sender, MouseEventArgs e)
        {
            if (!pressed || e.LeftButton != MouseButtonState.Pressed) return;
            Vector pixels = PointToScreen(e.GetPosition(this)) - pointerDown;
            Vector delta = PresentationSource.FromVisual(this).CompositionTarget.TransformFromDevice.Transform(pixels);
            if (!pointerDragging && !DragThreshold(delta)) return;
            pointerDragging = true;
            MovePixels(dragOrigin.X + pixels.X, dragOrigin.Y + pixels.Y);
            e.Handled = true;
        }


        static bool Inside(FrameworkElement target, MouseEventArgs args)
        {
            return new Rect(target.RenderSize).Contains(args.GetPosition(target));
        }

        void SurfaceUp(object sender, MouseButtonEventArgs e)
        {
            if (!pressed) return;
            e.Handled = true;
            pressed = false;
            island.Body.ReleaseMouseCapture();
            if (!pointerDragging)
            {
                if (!micPress && Inside(island.Input, e)) island.Input.Focus();
                else if (micPress && Inside(island.Mic, e)) Primary();
                return;
            }
            var screen = System.Windows.Forms.Screen.FromHandle(new WindowInteropHelper(this).Handle);
            var area = screen.WorkingArea;
            var origin = PointToScreen(new Point());
            var size = PointToScreen(new Point(ActualWidth, ActualHeight)) - origin;
            var destination = Clamp(area, origin, size);
            MovePixels(destination.X, destination.Y);
        }

        internal static Point Clamp(System.Drawing.Rectangle area, Point origin, Vector size)
        {
            return new Point(Math.Max(area.Left, Math.Min(area.Right - size.X, origin.X)),
                Math.Max(area.Top, Math.Min(area.Bottom - size.Y, origin.Y)));
        }

        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int width, int height, uint flags);
        void MovePixels(double x, double y)
        {
            SetWindowPos(new WindowInteropHelper(this).Handle, IntPtr.Zero, (int)Math.Round(x), (int)Math.Round(y), 0, 0, 0x15);
        }

        void PositionWindow()
        {
            Rect area = SystemParameters.WorkArea;
            Left = Math.Round(area.Left + (area.Width - Width) / 2);
            Top = area.Top + 5;
        }

        void InputKey(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape && !previewMode && !Win32.EscapeMonitorActive && (queue.Running || Listening))
            { StopAll(); e.Handled = true; return; }
            if (e.Key == Key.Escape && island.HasDraft && !queue.Running) { island.Input.Clear(); e.Handled = true; }
            if (e.Key != Key.Enter || !island.HasDraft) return;
            e.Handled = true;
            SendDraft((Keyboard.Modifiers & ModifierKeys.Control) != 0);
        }

        void Primary()
        {
            if (queue.Running && phase != Phase.Asking) StopAll();
            else if (island.HasDraft) SendDraft(false);
            else ToggleVoice();
        }

        internal void SendDraft(bool replace)
        {
            string text = island.Input.Text;
            if (String.IsNullOrWhiteSpace(text)) return;
            if (TryMemoryCommand(text)) { island.Input.Clear(); return; }
            if (!replace && phase == Phase.Asking && queue.Running)
            {
                if (Reply(text)) island.Input.Clear();
                return;
            }
            if (replace && !previewMode) agent.Forget();
            if (!replace && TryAmend(text)) { island.Input.Clear(); return; }
            island.Input.Clear();
            Submit(text, replace);
        }

        // Explicit local memory management commands (remember / show / correct
        // / forget / clear). Ordinary task text never enters this path.
        bool TryMemoryCommand(string text)
        {
            string reply;
            if (!MemoryCommands.TryHandle(text, preferences, out reply)) return false;
            if (String.IsNullOrEmpty(reply)) return false;
            if (previewMode) { SetState(reply, Phase.Idle); return true; }
            if (Listening) StopVoice();
            speaker.Speak(reply);
            if (queue.Running)
            {
                message = reply;
                Refresh();
            }
            else
            {
                SetState(reply.Length > 80 ? reply.Substring(0, 78) + "…" : reply, Phase.Idle);
                if (reply.Length > 90) new PromptWindow(null, reply) { Owner = this }.Show();
            }
            return true;
        }

        // Mid-task natural steering: the sentence itself is the new constraint
        // (no leading “补充” required). Same revision/Amendment path as above.
        bool TrySteer(string text)
        {
            if (!queue.Running || !settings.Independent || phase == Phase.Asking) return false;
            string detail = (text ?? "").Trim();
            if (String.IsNullOrWhiteSpace(detail.TrimEnd('。','！','.', '!','？','?','，',','))) return false;
            if (queue.Active.Length + 6 + detail.Length > 4000)
            {
                SetState("修改后超过 4000 字，请精简", phase);
                return true;
            }
            if (!previewMode && starting == null && !agent.Amend(detail)) return false;
            queue.Supplement(detail);
            speaker.Stop();
            SetState("已改为 · 重新核对", phase == Phase.Paused ? Phase.Paused : Phase.Thinking);
            return true;
        }

        bool TryAmend(string text)
        {
            if (!queue.Running || !settings.Independent || phase==Phase.Asking || !text.TrimStart().StartsWith("补充")) return false;
            string detail=text.TrimStart().Substring(2).TrimStart('，',' ','：',',',':');
            if (String.IsNullOrWhiteSpace(detail.TrimEnd('。','！','.', '!','？','?'))) return false;
            if (queue.Active.Length+6+detail.Trim().Length>4000)
            {
                SetState("补充后超过 4000 字，请精简",phase);
                return true;
            }
            if (!previewMode && starting==null && !agent.Amend(detail)) return false;
            queue.Supplement(detail);
            speaker.Stop();
            SetState("已收到补充",phase==Phase.Paused ? Phase.Paused : Phase.Thinking);
            return true;
        }

        internal bool Reply(string text)
        {
            if (phase != Phase.Asking || !queue.Running || String.IsNullOrWhiteSpace(text)) return false;
            if (queue.Active.Length + 6 + text.Trim().Length > 4000)
            {
                SetState("任务和回答合计不能超过 4000 字，请精简或 Ctrl+Enter 换任务", Phase.Asking);
                return false;
            }
            if (!previewMode && !agent.Asking) return false;
            speaker.Stop();
            RestoreTarget();
            queue.Supplement(text);
            SetState("已收到回答，重新读取画面", Phase.Thinking);
            if (!previewMode) agent.Answer(text);
            return true;
        }

        void Submit(string text, bool replace)
        {
            if (TryMemoryCommand(text)) return;
            if (TryNumberCommand(text)) return;
            ClearNumbers(true);
            if (TryWorkflowCommand(text)) return;
            if (!previewMode)
            {
                string blocked;
                if (!ProviderCapabilities.Default.CanRunScreen(settings, out blocked))
                {
                    SetState(blocked, Phase.Error);
                    return;
                }
            }
            WindowSurface origin=null;
            if (!previewMode && settings.Independent && selected.Count==0 && settings.Display.Length==0)
            {
                RememberTarget();
                if(lastPid!=0 && WindowSurface.Owner(lastTarget)==lastPid)
                    origin=new WindowSurface(lastTarget);
            }
            if (queue.Submit(text, replace,origin)) RunQueue();
            else if (replace && queue.Running)
            {
                if (previewMode) FinishPreview(false);
                else { if(starting!=null) starting.Cancel(); CloseReview(); agent.Stop(); }
            }
            else Refresh();
        }

        System.Threading.CancellationTokenSource starting;
        async System.Threading.Tasks.Task<string> PrepareWindows(string request,System.Threading.CancellationToken token)
        {
            SetState("正在定位应用",Phase.Seeing);
            var browser=await OpenIntent.LookupBrowser(agent.LaunchModel,request,token);
            token.ThrowIfCancellationRequested();
            if(browser!=null && request==queue.Active)
            {
                agent.Web=agent.Browsers.Create(browser,request);
                return null;
            }
            var launch=await AppLaunch.EnsureAsync(queue.Active,token,label=>SetState(label,Phase.Acting),null,agent.LaunchModel);
            token.ThrowIfCancellationRequested();
            if(launch.Completed!=null && request==queue.Active) return launch.Completed;
            var targets=AppRouter.Resolve(queue.Active,queue.Origin,launch.Windows);
            foreach(var w in targets)
                if(WindowSurface.IsIconic(w.Root))
                {
                    SetState("恢复任务窗口",Phase.Acting);
                    AppLaunch.RestoreBound(w);
                }
            agent.View=targets.Length==0 ? (IScreenSource)new DesktopSource(settings) : new WindowSource(settings,targets){DiscoveryTask=queue.Active};
            agent.AutoTools=true;
            return null;
        }

        async void RunQueue()
        {
            while (!closing && queue.Running)
            {
                RestoreTarget();
                SetState("执行中", Phase.Thinking);
                if (previewMode) return;
                agent.AutoTools=false;
                forget.Stop();
                try
                {
                    if (pendingWorkflow != null)
                    {
                        PendingWorkflowRun run = pendingWorkflow;
                        pendingWorkflow = null;
                        await agent.StartWorkflowAsync(run.Definition, run.Args);
                    }
                    else if (agent.TryContinue(queue.Active))
                        SetState("接着上次的结果 · 核对窗口",Phase.Seeing);
                    else if (settings.Independent && selected.Count==0 && settings.Display.Length==0 &&
                        (agent.View is DesktopSource || agent.View is WindowSource))
                    {
                        string completed;
                        using(var startup=new System.Threading.CancellationTokenSource())
                        {
                            starting=startup;
                            try { completed=await PrepareWindows(queue.Active,startup.Token); }
                            finally { starting=null; }
                        }
                        if(completed!=null)
                        {
                            Agent_StateChanged(Phase.Done,completed);
                            if(!queue.Finish(true,"")) break;
                            continue;
                        }
                    }
                    else if(settings.Independent && AppLaunch.Single(queue.Active)!=null)
                        throw new UserError("已限制操作范围，请在操作窗口中切回自动识别");
                    await agent.StartAsync(queue.Active);
                }
                catch (OperationCanceledException) { if(queue.Running && queue.Finish(false,"")) continue; break; }
                catch (MissingApp error)
                {
                    if (queue.Finish(false,"")) continue;
                    queue.AskAppName();
                    Agent_StateChanged(Phase.Asking,error.Message);
                    break;
                }
                catch (WindowChoice error)
                {
                    if (queue.Finish(false, error.Message, true)) continue;
                    Agent_StateChanged(Phase.Asking, error.Message);
                    break;
                }
                catch (Exception error) { if(queue.Finish(false, "")) continue; Agent_StateChanged(Phase.Error,error.Message); break; }
                if (closing || !queue.Finish(agent.Completed, agent.Question)) break;
            }
            if (!closing && agent!=null && agent.HasContext) forget.Start();
            if (!closing) Refresh();
        }

        internal void FinishPreview(bool success)
        {
            if (!previewMode || !queue.Running) return;
            if (queue.Finish(success, "")) RunQueue();
            else SetState(success ? "已完成" : "已停止", success ? Phase.Done : Phase.Idle);
        }

        void StopAll()
        {
            ClearNumbers(true);
            pendingWorkflow = null;
            queue.Stop();
            if(starting!=null) starting.Cancel();
            if (previewMode) FinishPreview(false);
            else { agent.Stop(); CloseReview(); }
            StopVoice();
            speaker.Stop();
            SetState("已停止", Phase.Idle);
        }

        void PauseResume()
        {
            if (!queue.Running || phase == Phase.Asking) return;
            if (phase == Phase.Paused) RestoreTarget();
            if (previewMode)
            {
                if (phase == Phase.Paused) SetState("执行中", Phase.Thinking);
                else SetState("已暂停", Phase.Paused);
            }
            else agent.TogglePause();
        }

        void SpeakFeedback(string text)
        {
            // Prevent synthesized feedback from becoming another remote instruction.
            if (!Listening) speaker.Speak(text);
        }

        internal void Agent_StateChanged(Phase state, string text)
        {
            if (closing) return;
            if (state == Phase.Asking) queue.QuestionStarted();
            if (state != Phase.Confirming) CloseReview();
            SetState(state == Phase.Confirming ? "等待审阅" : text, state);
            if (state == Phase.Paused || state == Phase.Asking || state == Phase.Done || state == Phase.Error) SpeakFeedback(text);
            if (state == Phase.Confirming)
            {
                SpeakFeedback("请审阅本次操作");
                var target = agent.ReviewTarget;
                ConfirmWindow dialog = null;
                dialog = new ConfirmWindow(text, delegate(bool yes)
                {
                    if (confirmationWindow != dialog || closing) return;
                    confirmationWindow = null;
                    if (yes && target != IntPtr.Zero && Win32.OwnWindow(Win32.GetForegroundWindow())) Win32.SetForegroundWindow(target);
                    agent.Confirm(yes);
                });
                confirmationWindow = dialog;
                dialog.Owner = this;
                dialog.Show();
            }
        }

        void CloseReview()
        {
            var dialog = confirmationWindow;
            confirmationWindow = null;
            if (dialog != null) dialog.Close();
        }

        void SetState(string text, Phase state)
        {
            phase = state;
            message = text;
            if (state == Phase.Asking || state == Phase.Done || state == Phase.Error) feedback = text;
            dismiss.Stop();
            if (state == Phase.Done || (state == Phase.Idle && !Listening && text.Length > 0)) dismiss.Start();
            Refresh();
        }

        void ShowFeedback()
        {
            if (queue.Running || feedback.Length == 0) return;
            new PromptWindow(null, feedback) { Owner = this }.Show();
        }

        long busyGeneration=-1;
        int busyNotice;
        async void ShowBusyHint()
        {
            busyGeneration=queue.Generation;
            int id=++busyNotice;
            Refresh();
            await System.Threading.Tasks.Task.Delay(3500);
            if(closing || id!=busyNotice) return;
            busyGeneration=-1;
            Refresh();
        }

        void Refresh()
        {
            string label = message;
            if (queue.Running && Listening) label = "聆听中 · " + label;
            if (phase == Phase.Paused) label = label.Replace(" · 已暂停", "") + " · 点击继续";
            if (phase == Phase.Thinking && sessionStatus == "重连中") label = "重新连接中";
            if (phase == Phase.Thinking && sessionStatus == "重新分析中") label = "响应不完整 · 重新分析中";
            if(queue.Running && phase!=Phase.Confirming && phase!=Phase.Paused && phase!=Phase.Asking)
            {
                if(queue.Generation==busyGeneration) label="任务中 · 请说“改成”或“排队”";
                else if(queue.Count>0 && agent!=null && agent.WaitingForChange) label="前一任务等待中 · 说“继续”";
            }
            island.Present(phase, Listening, label, queue.Count);
            island.Status.ToolTip = Tip(message + (queue.Running ? "\n" + queue.Active : "") + "\n会话 · " + sessionStatus);
            island.More.ToolTip = Tip("更多选项 · " + sessionStatus + (settings.Independent ?
                "\n独立指针 · " + (selected.Count == 0 ? ScopeLabel : "限 " + selected.Count + " 个窗口") + "\nEsc 停止 · 点击状态暂停或继续" : ""));
        }

        void EscapePressed()
        {
            if (queue.Running || Listening || queue.FollowUp != null || overlay.IsVisible || agent.HasContext)
                Dispatcher.BeginInvoke(DispatcherPriority.Send,(Action)delegate { if (!closing) StopAll(); });
        }
        void UserMouseActivity(bool click)
        {
            if (!settings.Independent && agent.IsRunning && (click || !agent.Reviewing) && !agent.IsPaused) agent.NotifyUserMouseActivity();
        }
        void UserKeyActivity()
        {
            if (!settings.Independent && agent.IsRunning && !agent.IsPaused) agent.TakeOver("键盘接管");
        }

        void MainWindow_Closed(object sender, EventArgs e)
        {
            closing = true;
            if(starting!=null) starting.Cancel();
            dismiss.Stop(); foreground.Stop(); forget.Stop();
            if (!previewMode)
            {
                Win32.EscapePressed -= EscapePressed;
                Win32.UserMouseActivity -= UserMouseActivity;
                Win32.UserKeyActivity -= UserKeyActivity;
                Win32.StopEscapeMonitor();
                StopVoice();
                CloseReview();
                agent.Dispose();
                overlay.Close();
            }
            speaker.Dispose();
        }
    }
}
