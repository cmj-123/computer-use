using System;
using System.Linq;
using System.Speech.Recognition;
using System.Threading.Tasks;

namespace ComputerUse
{
    internal sealed partial class MainWindow
    {
        MicrophoneStream microphone;
        IAudioFrameSource voiceFrames;
        ContinuousAsrStream remoteAsr;
        SpeechRecognitionEngine recognizer;
        string lastSpeech = "";
        DateTime lastVoiceAt;
        int voiceRevision;
        long? dictationStarted;
        Task voiceRelease = Task.FromResult(0);
        bool previewVoice, opening;
        bool Listening { get { return previewVoice || opening || recognizer != null || remoteAsr != null; } }

        double CurrentLevel()
        {
            if (previewMode) return .55 + .36 * Math.Sin(Environment.TickCount * .007);
            if (voiceFrames == null) return 0;
            var frames = voiceFrames.Snapshot();
            if (frames.Count == 0) return 0;
            var last = frames[frames.Count - 1];
            return (DateTime.UtcNow - last.CapturedAt).TotalMilliseconds < 350 ? VoiceIsland.Level(last.Pcm16) : 0;
        }


        void ToggleVoice()
        {
            if (Listening) { StopVoice(); return; }
            if (previewMode) { previewVoice = true; VoiceStatus(""); return; }
            RestoreTarget();
            lastSpeech = "";
            StartVoice();
        }

        async void StartVoice()
        {
            int request = ++voiceRevision;
            opening = true;
            VoiceStatus("正在打开麦克风");
            speaker.Stop();
            try
            {
                await voiceRelease;
                if (request != voiceRevision || closing) return;
                if (settings.DeepSeekAsrEnabled)
                {
                    var device = new MicrophoneStream(64);
                    bool available = await Task.Run(() => device.Start());
                    if (request != voiceRevision || closing) { await device.ReleaseAsync(); return; }
                    if (!available) { device.Dispose(); throw new InvalidOperationException("无法打开麦克风设备。"); }
                    microphone = device;
                    BeginTranscription(microphone,new DeepSeekAsrClient(settings));
                    return;
                }
                var info = SpeechRecognitionEngine.InstalledRecognizers()
                    .FirstOrDefault(x => x.Culture.Name.Equals(settings.Locale, StringComparison.OrdinalIgnoreCase))
                    ?? SpeechRecognitionEngine.InstalledRecognizers().FirstOrDefault();
                if (info == null) throw new InvalidOperationException("未找到 Windows 语音识别器。");
                lastSpeech = "";
                recognizer = new SpeechRecognitionEngine(info);
                recognizer.LoadGrammar(new DictationGrammar());
                recognizer.SpeechDetected += delegate(object sender, SpeechDetectedEventArgs e)
                {
                    PostToUi(delegate { if (sender == recognizer) dictationStarted = queue.Generation; });
                };
                recognizer.SpeechRecognized += Voice_Recognized;
                recognizer.SpeechHypothesized += delegate(object sender, SpeechHypothesizedEventArgs e)
                {
                    if (e.Result != null) PostToUi(delegate {
                        if (sender == recognizer && !queue.Running) VoiceStatus(e.Result.Text);
                    });
                };
                recognizer.SpeechRecognitionRejected += delegate(object sender, SpeechRecognitionRejectedEventArgs e)
                {
                    PostToUi(delegate {
                        if (sender != recognizer) return;
                        dictationStarted = null;
                        VoiceStatus("");
                    });
                };
                recognizer.RecognizeCompleted += Voice_Completed;
                recognizer.SetInputToDefaultAudioDevice();
                microphone = new MicrophoneStream();
                microphone.Start();
                voiceFrames = microphone;
                agent.AttachMicrophone(microphone);
                recognizer.RecognizeAsync(RecognizeMode.Multiple);
                VoiceStatus("");
            }
            catch (Exception error)
            {
                if (request != voiceRevision || closing) return;
                StopVoice();
                if (queue.Running) { sessionStatus = error.Message; Refresh(); }
                else SetState(error.Message, Phase.Error);
            }
            finally { if (request == voiceRevision) { opening = false; Refresh(); } }
        }

        internal void BeginTranscription(IAudioFrameSource input, IAudioTranscriber transcriber)
        {
            voiceFrames = input;
            agent.AttachMicrophone(input);
            remoteAsr = new ContinuousAsrStream(new VoiceTranscriber(transcriber,() => agent.IsRunning),input);
            var source = remoteAsr;
            long? heardDuring = null;
            source.Transcript += text => PostToUi(delegate {
                if (remoteAsr != source) return;
                Recognized(text,heardDuring);
            });
            source.StatusChanged += status => PostToUi(delegate {
                if (remoteAsr != source) return;
                sessionStatus = "ASR " + status;
                if (status == "正在听")
                {
                    heardDuring = queue.Generation;
                    if (!settings.Independent && agent.IsRunning && !agent.IsPaused) agent.TakeOver("听到新语音");
                    VoiceStatus("ASR 正在听");
                }
                else if (status == "识别中" || status.StartsWith("错误")) VoiceStatus(sessionStatus);
                else if (status == "监听中" && message.StartsWith("ASR ")) VoiceStatus("");
            });
            source.Start();
            VoiceStatus("");
        }


        void VoiceStatus(string status)
        {
            if (!queue.Running && queue.FollowUp == null) SetState(status, Phase.Idle);
            else Refresh();
        }

        void Voice_Recognized(object sender, SpeechRecognizedEventArgs e)
        {
            if (e.Result != null && (e.Result.Confidence <= 0 || e.Result.Confidence >= .30))
            {
                string text = e.Result.Text;
                PostToUi(delegate {
                    if (sender != recognizer) return;
                    var generation = dictationStarted;
                    dictationStarted = null;
                    Recognized(text,generation);
                });
            }
        }

        void Voice_Completed(object sender, RecognizeCompletedEventArgs e)
        {
            PostToUi(delegate {
                if (sender != recognizer) return;
                StopVoice();
                if (e.Error != null) VoiceStatus("识别中断 · " + e.Error.Message);
            });
        }

        void StopVoice()
        {
            voiceRevision++;
            dictationStarted = null;
            opening = false;
            previewVoice = false;
            var current = recognizer;
            recognizer = null;
            if (current != null)
            {
                voiceRelease = Task.WhenAll(voiceRelease,Task.Run(delegate {
                    try { current.RecognizeAsyncCancel(); current.Dispose(); } catch { }
                }));
            }
            var stream = remoteAsr;
            remoteAsr = null;
            if (stream != null) stream.Dispose();
            voiceFrames = null;
            if (agent != null) agent.AttachMicrophone(null);
            if (microphone != null) { voiceRelease = Task.WhenAll(voiceRelease,microphone.ReleaseAsync()); microphone = null; }
            if (!closing) VoiceStatus("");
        }

        internal void Recognized(string text, long? heardDuring = null)
        {
            if (!Listening || String.IsNullOrWhiteSpace(text)) return;
            // Speech can complete after the user has moved to another task.
            // Explicitly queued speech is allowed to cross that boundary.
            if (settings.Independent && heardDuring.HasValue && heardDuring.Value != queue.Generation &&
                !text.TrimStart().StartsWith("排队",StringComparison.Ordinal)) return;
            DispatchTranscript(text);
        }

        void DispatchTranscript(string text)
        {
            if (String.IsNullOrWhiteSpace(text)) return;
            text = text.Trim();
            var normalized = text.TrimEnd('。','，','！','.', '!', '?','？').Trim().ToLowerInvariant();
            if (normalized.Length == 0) return;
            var command = VoiceCommands.Parse(text);
            if (command == VoiceCommand.Stop)
            {
                StopAll(); return;
            }
            if (command == VoiceCommand.Pause)
            {
                if (queue.Running && phase != Phase.Paused) PauseResume();
                return;
            }
            if (command == VoiceCommand.Resume)
            {
                if (phase == Phase.Asking && !previewMode && agent.LoginPending) Reply("继续");
                else if (phase == Phase.Paused) PauseResume();
                else if (!previewMode && agent.WaitingForChange) agent.Recheck();
                return;
            }
            var now = DateTime.UtcNow;
            if (String.Equals(lastSpeech, text, StringComparison.OrdinalIgnoreCase) && (now - lastVoiceAt).TotalMilliseconds < 1500) return;
            lastSpeech = text;
            lastVoiceAt = now;
            bool enqueue = normalized.StartsWith("排队") && text.Length > 2;
            bool replace = normalized.StartsWith("改为") || normalized.StartsWith("改成") || normalized.StartsWith("换成");
            bool amend = normalized.StartsWith("补充");
            if (phase == Phase.Asking && !enqueue && !replace)
            {
                if (!amend && !normalized.StartsWith("回答")) return;
                string answer = text.Substring(2).TrimStart('，',' ','：',',',':');
                if (String.IsNullOrWhiteSpace(answer.TrimEnd('。','！','.', '!','？','?'))) return;
                if (queue.Running) Reply(answer);
                else Submit(answer,false);
                return;
            }
            if (settings.Independent && queue.Running && !(enqueue || amend || replace))
            {
                if(AppLaunch.Single(text)!=null) ShowBusyHint();
                return;
            }
            if (replace || amend || enqueue)
            {
                string body = text.Substring(2).TrimStart('，',' ','：',',',':');
                if (String.IsNullOrWhiteSpace(body.TrimEnd('。','！','.', '!','？','?'))) return;
                if (replace) text = body;
            }
            if (enqueue) text = text.Substring(2).TrimStart('，', ' ', '：');
            if (amend && TryAmend(text)) return;
            if (replace && !previewMode) agent.Forget();
            if (!enqueue && queue.Running && normalized.StartsWith("补充") && text.Length > 2)
                text = queue.Active + "\n用户补充 " + text.Substring(2).TrimStart('，',' ', '：');
            if (text.Length > 4000)
            {
                if (queue.Running && !previewMode && !settings.Independent) agent.TakeOver("语音指令超过 4000 字，请精简");
                else if (!queue.Running) SetState("语音指令超过 4000 字，请精简", Phase.Error);
                return;
            }
            if (!previewMode && !enqueue) agent.SetLiveTranscript(text);
            Submit(text, !enqueue && queue.Running);
        }
    }
}
