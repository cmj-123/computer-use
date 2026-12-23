using System;
using System.Linq;
using System.Speech.Recognition;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;

namespace ComputerUse
{
    internal sealed class MainWindow : Window
    {
        const uint WDA_EXCLUDEFROMCAPTURE = 0x11;
        [DllImport("user32.dll")] static extern bool SetWindowDisplayAffinity(IntPtr hwnd, uint affinity);
        readonly AppSettings settings;
        readonly AnnotationWindow overlay;
        readonly Agent agent;
        readonly Button micButton;
        readonly VoiceIsland island;
        Phase phase;
        Point dragOrigin;
        bool pressed;
        readonly VoiceSpeaker speaker;
        MicrophoneStream microphone;
        ContinuousAsrStream remoteAsr;
        string sessionStatus = "空闲";
        ConfirmWindow confirmationWindow;
        MenuItem pauseItem;
        MenuItem voiceItem;
        SpeechRecognitionEngine recognizer;
        string lastSpeech;
        DateTime lastVoiceAt = DateTime.MinValue;
        string lastSpokenState;
        bool closing;
        Point pointerDown;
        bool pointerDragging;

        readonly bool previewMode;

        public MainWindow(bool preview = false)
        {
            previewMode = preview;
            settings = AppSettings.Load();
            speaker = previewMode ? new VoiceSpeaker(delegate { }) : new VoiceSpeaker { Enabled = settings.SpeechEnabled };
            Title = "Computer Use";
            island = new VoiceIsland(CurrentLevel, SystemParameters.ClientAreaAnimation && !SystemParameters.HighContrast);
            Width = island.Root.Width; Height = island.Root.Height;
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ShowInTaskbar = previewMode;
            Topmost = true;
            ResizeMode = ResizeMode.NoResize;
            WindowStartupLocation = WindowStartupLocation.Manual;
            Loaded += PositionWindow;
            if (!previewMode) Loaded += ExcludeFromCapture;
            Loaded += delegate
            {
                var backdrop = new GlassBackdrop(this, island.Body);
                island.SetBackdrop(backdrop.Enabled);
                if (previewMode) Title = "Computer Use · " + (backdrop.Enabled ? "Acrylic" : "Tint");
            };
            Closed += MainWindow_Closed;
            Content = island.Root;
            micButton = island.Mic;
            micButton.Click += Mic_Click;
            micButton.PreviewMouseLeftButtonDown += SurfaceDown;
            micButton.PreviewMouseMove += SurfaceMove;
            micButton.PreviewMouseLeftButtonUp += SurfaceUp;
            micButton.LostMouseCapture += delegate { pressed = false; island.Press(false); };
            micButton.ToolTip = previewMode ? "预览 · 点击切换状态，Esc 退出" : "点击说话，按住拖动，右键打开菜单";
            if (previewMode)
            {
                PreviewKeyDown += delegate(object sender, KeyEventArgs e)
                {
                    if (e.Key == Key.Escape) Close();
                    if (e.Key >= Key.D1 && e.Key <= Key.D6) island.SetMode((IslandMode)(e.Key - Key.D1));
                };
                return;
            }

            var menu = new ContextMenu();
            var text = new MenuItem { Header = "输入文字..." }; text.Click += delegate { OpenPrompt(); };
            voiceItem = new MenuItem { Header = "开启连续聆听" }; voiceItem.Click += delegate { ToggleVoice(); };
            var stop = new MenuItem { Header = "停止当前任务" }; stop.Click += delegate { agent.Stop(); };
            pauseItem = new MenuItem { Header = "暂停 / 继续" }; pauseItem.Click += delegate { agent.TogglePause(); };
            var settingsItem = new MenuItem { Header = "设置..." }; settingsItem.Click += Settings_Click;
            var exit = new MenuItem { Header = "退出" }; exit.Click += delegate { Close(); };
            menu.Items.Add(text); menu.Items.Add(voiceItem); menu.Items.Add(pauseItem); menu.Items.Add(stop); menu.Items.Add(new Separator()); menu.Items.Add(settingsItem); menu.Items.Add(exit);
            micButton.ContextMenu = menu;
            menu.Opened += delegate
            {
                stop.IsEnabled = pauseItem.IsEnabled = agent.IsRunning;
                pauseItem.Header = agent.IsPaused ? "继续当前任务" : "暂停当前任务";
            };

            overlay = new AnnotationWindow();
            agent = new Agent(settings, overlay);
            agent.Message += Agent_Message;
            agent.StateChanged += Agent_StateChanged;
            agent.SessionChanged += Agent_SessionChanged;
            Win32.EscapePressed += EscapePressed;
            Win32.UserMouseActivity += UserMouseActivity;
            Win32.StartEscapeMonitor();
            Win32.StartMouseMonitor();
        }

        double CurrentLevel()
        {
            if (previewMode) return .55 + .36 * Math.Sin(Environment.TickCount * .007);
            if (microphone == null) return 0;
            var frames = microphone.Snapshot();
            if (frames.Count == 0) return 0;
            var last = frames[frames.Count - 1];
            return (DateTime.UtcNow - last.CapturedAt).TotalMilliseconds < 350 ? VoiceIsland.Level(last.Pcm16) : 0;
        }

        void SurfaceDown(object sender, MouseButtonEventArgs e)
        {
            e.Handled = true;
            pointerDown = PointToScreen(e.GetPosition(this));
            dragOrigin = new Point(Left, Top);
            pointerDragging = false;
            pressed = micButton.CaptureMouse();
            island.Press(pressed);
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
            Left = dragOrigin.X + delta.X;
            Top = dragOrigin.Y + delta.Y;
            e.Handled = true;
        }

        void SurfaceUp(object sender, MouseButtonEventArgs e)
        {
            if (!pressed) return;
            e.Handled = true;
            bool click = !pointerDragging && VisualTreeHelper.HitTest(micButton, e.GetPosition(micButton)) != null;
            pressed = false;
            micButton.ReleaseMouseCapture();
            if (click) Mic_Click(sender, e);
            else
            {
                var screen = System.Windows.Forms.Screen.FromHandle(new WindowInteropHelper(this).Handle);
                var area = screen.WorkingArea;
                var matrix = PresentationSource.FromVisual(this).CompositionTarget.TransformFromDevice;
                var start = matrix.Transform(new Point(area.Left, area.Top));
                var end = matrix.Transform(new Point(area.Right, area.Bottom));
                Left = Math.Max(start.X, Math.Min(end.X - Width, Left));
                Top = Math.Max(start.Y, Math.Min(end.Y - Height, Top));
            }
        }

        void PositionWindow(object sender, RoutedEventArgs e)
        {
            Rect area = SystemParameters.WorkArea;
            Left = Math.Round(area.Left + (area.Width - Width) / 2);
            Top = area.Top + 12;
        }

        void ExcludeFromCapture(object sender, RoutedEventArgs e)
        {
            try { SetWindowDisplayAffinity(new WindowInteropHelper(this).Handle, WDA_EXCLUDEFROMCAPTURE); }
            catch { }
        }

        void Mic_Click(object sender, RoutedEventArgs e)
        {
            if (previewMode)
            {
                island.SetMode((IslandMode)(((int)island.Mode + 1) % 6));
                return;
            }
            if (agent.IsRunning)
            {
                agent.Stop();
                if (recognizer != null || remoteAsr != null) StopVoice(true);
                return;
            }
            if (recognizer != null || remoteAsr != null)
            {
                StopVoice(true);
                return;
            }
            StartVoice();
        }

        void StartVoice()
        {
            try
            {
                if (settings.DeepSeekAsrEnabled)
                {
                    StartRemoteAsr();
                    return;
                }
                var info = SpeechRecognitionEngine.InstalledRecognizers()
                    .FirstOrDefault(x => x.Culture.Name.Equals(settings.Locale, StringComparison.OrdinalIgnoreCase))
                    ?? SpeechRecognitionEngine.InstalledRecognizers().FirstOrDefault();
                if (info == null) throw new InvalidOperationException("未找到 Windows 语音识别器。");
                lastSpeech = "";
                recognizer = new SpeechRecognitionEngine(info);
                recognizer.LoadGrammar(new DictationGrammar());
                recognizer.SpeechRecognized += Voice_Recognized;
                recognizer.RecognizeCompleted += Voice_Completed;
                recognizer.SetInputToDefaultAudioDevice();
                microphone = new MicrophoneStream();
                microphone.Start();
                agent.AttachMicrophone(microphone);
                recognizer.RecognizeAsync(RecognizeMode.Multiple);
                if (voiceItem != null) voiceItem.Header = "关闭连续聆听";
                SetState("连续聆听中", agent.IsRunning ? phase : Phase.Idle);
            }
            catch (Exception error)
            {
                StopVoice(true);
                SetState(error.Message, Phase.Error);
            }
        }

        void StartRemoteAsr()
        {
            microphone = new MicrophoneStream();
            if (!microphone.Start()) throw new InvalidOperationException("无法打开麦克风设备。");
            agent.AttachMicrophone(microphone);
            remoteAsr = new ContinuousAsrStream(new DeepSeekAsrClient(settings), microphone);
            remoteAsr.Transcript += RemoteAsr_Transcript;
            remoteAsr.StatusChanged += RemoteAsr_StatusChanged;
            remoteAsr.Start();
            if (voiceItem != null) voiceItem.Header = "关闭连续聆听";
            SetState("DeepSeek ASR 连续聆听中", agent.IsRunning ? phase : Phase.Idle);
        }

        void RemoteAsr_Transcript(string text)
        {
            string command = text == null ? "" : text.Trim();
            if (command.Length == 0) return;
            PostToUi(delegate
            {
                if (closing) return;
                agent.SetLiveTranscript(command);
                micButton.ToolTip = "听到：" + command + "\n正在处理，可继续说下一条";
                HandleVoiceCommand(command);
            });
        }

        void RemoteAsr_StatusChanged(string status)
        {
            PostToUi(delegate
            {
                if (closing) return;
                sessionStatus = "ASR " + status;
                micButton.ToolTip = "会话：" + sessionStatus + "\n左键：语音 / 停止";
            });
        }

        void Voice_Recognized(object sender, SpeechRecognizedEventArgs e)
        {
            if (e.Result != null && (e.Result.Confidence <= 0 || e.Result.Confidence >= 0.30) && !String.IsNullOrWhiteSpace(e.Result.Text))
            {
                string text = e.Result.Text.Trim();
                DateTime now = DateTime.UtcNow;
                if (String.Equals(text, lastSpeech, StringComparison.OrdinalIgnoreCase) && (now - lastVoiceAt).TotalMilliseconds < 1200) return;
                lastSpeech = text;
                lastVoiceAt = now;
                agent.SetLiveTranscript(text);
                Dispatcher.BeginInvoke((Action)delegate
                {
                    micButton.ToolTip = "听到：" + text + "\n正在处理，可继续说下一条";
                    HandleVoiceCommand(text);
                });
            }
        }

        void PostToUi(Action action)
        {
            Dispatcher.BeginInvoke(action);
        }

        void Voice_Completed(object sender, RecognizeCompletedEventArgs e)
        {
            if (!closing && e.Error != null)
            {
                StopVoice(true);
                SetState("语音识别已停止：" + e.Error.Message, Phase.Error);
            }
            else if (!closing && recognizer == null) SetState("就绪", agent.IsRunning ? phase : Phase.Idle);
        }

        void StopVoice(bool cancelled)
        {
            var current = recognizer;
            recognizer = null;
            if (current != null)
            {
                try
                {
                    if (cancelled) current.RecognizeAsyncCancel();
                    else current.RecognizeAsyncStop();
                    current.Dispose();
                }
                catch { }
            }
            if (remoteAsr != null) { remoteAsr.Dispose(); remoteAsr = null; }
            if (microphone != null) { microphone.Dispose(); microphone = null; agent.AttachMicrophone(null); }
            if (voiceItem != null) voiceItem.Header = "开启连续聆听";
            if (!closing) SetState("就绪", agent.IsRunning ? phase : Phase.Idle);
        }

        void ToggleVoice()
        {
            if (recognizer != null || remoteAsr != null) StopVoice(true); else StartVoice();
        }

        void OpenPrompt()
        {
            if (agent.IsRunning) agent.Stop();
            var prompt = new PromptWindow(StartTask) { Owner = this };
            prompt.Show();
        }

        void HandleVoiceCommand(string text)
        {
            string normalized = text.Trim().ToLowerInvariant();
            if (normalized == "暂停" || normalized == "暂停任务" || normalized == "先暂停" || normalized.StartsWith("暂停一下", StringComparison.Ordinal))
            {
                if (agent.IsRunning && !agent.IsPaused) agent.TogglePause();
                return;
            }
            if (normalized == "继续" || normalized == "继续任务" || normalized == "恢复" || normalized.StartsWith("继续一下", StringComparison.Ordinal))
            {
                if (agent.IsRunning && agent.IsPaused) agent.TogglePause();
                return;
            }
            if (normalized == "停止" || normalized == "停止任务" || normalized == "取消" || normalized == "取消任务" || normalized.StartsWith("停止一下", StringComparison.Ordinal))
            {
                agent.Stop();
                return;
            }
            StartTask(text);
        }

        async void StartTask(string text)
        {
            if (String.IsNullOrWhiteSpace(text)) return;
            try
            {
                if (agent.IsRunning)
                {
                    agent.Stop();
                    for (int i = 0; i < 20 && agent.IsRunning; i++) await Task.Delay(50);
                    if (agent.IsRunning) { SetState("正在停止上一条任务", Phase.Paused); return; }
                }
                SetState("执行中", Phase.Thinking);
                await agent.StartAsync(text.Trim());
            }
            catch (Exception error)
            {
                SetState(error.Message, Phase.Error);
            }
        }

        void Agent_Message(string message)
        {
            Dispatcher.BeginInvoke((Action)delegate
            {
                if (message.StartsWith("已完成", StringComparison.Ordinal) ||
                    message.StartsWith("需要补充", StringComparison.Ordinal) ||
                    message.StartsWith("检测到鼠标接管", StringComparison.Ordinal) ||
                    message.StartsWith("已停止", StringComparison.Ordinal) ||
                    message.StartsWith("错误", StringComparison.Ordinal) ||
                    message.StartsWith("模型：", StringComparison.Ordinal)) speaker.Speak(message);
                micButton.ToolTip = message + "\n会话：" + sessionStatus;
            });
        }

        void Agent_StateChanged(Phase phase, string text)
        {
            Dispatcher.BeginInvoke((Action)delegate
            {
                if (closing) return;
                this.phase = phase;
                SetState(text, phase);
                if (pauseItem != null) pauseItem.Header = agent.IsPaused ? "继续当前任务" : "暂停当前任务";
                if (voiceItem != null) voiceItem.Header = recognizer == null && remoteAsr == null ? "开启连续聆听" : "关闭连续聆听";
                if ((phase == Phase.Paused || phase == Phase.Confirming || phase == Phase.Asking) && text != lastSpokenState)
                {
                    lastSpokenState = text;
                    speaker.Speak(text);
                }
                if (phase == Phase.Confirming) ShowConfirmation(text);
            });
        }

        void ShowConfirmation(string description)
        {
            if (closing || confirmationWindow != null) return;
            confirmationWindow = new ConfirmWindow(description, delegate(bool yes)
            {
                confirmationWindow = null;
                agent.Confirm(yes);
                if (!yes) SetState("已拒绝，任务已暂停", Phase.Paused);
            });
            confirmationWindow.Owner = this;
            confirmationWindow.Show();
        }

        void Agent_SessionChanged(string status)
        {
            PostToUi(delegate
            {
                if (closing) return;
                sessionStatus = status ?? "空闲";
                micButton.ToolTip = "会话：" + sessionStatus + "\n左键：语音 / 停止\n右键：文字、设置、退出";
            });
        }

        void SetState(string text, Phase state)
        {
            bool listening = recognizer != null || remoteAsr != null;
            island.SetMode(VoiceIsland.Resolve(state, listening));
            micButton.ToolTip = text + "\n会话：" + sessionStatus + "\n按住拖动 · 右键打开菜单";
        }

        void Settings_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new SettingsWindow(settings) { Owner = this };
            dialog.ShowDialog();
            micButton.ToolTip = "设置已保存。点击说话，右键打开更多选项。";
        }

        void EscapePressed()
        {
            Dispatcher.BeginInvoke((Action)delegate
            {
                if (agent.IsRunning) agent.Stop();
                else if (recognizer != null || remoteAsr != null) StopVoice(true);
            });
        }

        void UserMouseActivity()
        {
            Dispatcher.BeginInvoke((Action)delegate
            {
                if (agent.IsRunning) agent.NotifyUserMouseActivity();
            });
        }

        void MainWindow_Closed(object sender, EventArgs e)
        {
            closing = true;
            if (previewMode) { speaker.Dispose(); return; }
            Win32.EscapePressed -= EscapePressed;
            StopVoice(true);
            agent.Dispose();
            if (confirmationWindow != null) confirmationWindow.Close();
            Win32.StopEscapeMonitor();
            Win32.UserMouseActivity -= UserMouseActivity;
            if (overlay != null) overlay.Close();
            speaker.Dispose();
        }
    }
}
