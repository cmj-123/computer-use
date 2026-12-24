using System;
using System.Diagnostics;
using System.IO;
using System.Speech.AudioFormat;
using System.Speech.Synthesis;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using Cursor = System.Windows.Forms.Cursor;

namespace ComputerUse
{
    internal static partial class LiveProbe
    {
        static async Task<long> FeedAsync(SyntheticSource source, string text)
        {
            var pcm = await Task.Run(() => Synthesize(text,2));
            var elapsed = Stopwatch.StartNew();
            long spoken = 0;
            for (int offset = 0; offset < pcm.Length + 22400; offset += 3200)
            {
                var data = new byte[3200];
                if (offset < pcm.Length) Buffer.BlockCopy(pcm,offset,data,0,Math.Min(3200,pcm.Length-offset));
                int delay = (int)(100 + offset / 32 - elapsed.ElapsedMilliseconds);
                if (delay > 0) await Task.Delay(delay);
                source.Ring.Add(data);
                if (SpeechSegments.Rms(data) >= 140) spoken = Timer.ElapsedMilliseconds;
            }
            return spoken;
        }

        const string OfficeSpeech = "把左边表格里的蓝色四位数字填到下面的黄色格子，再把同一个数字写到右边文档的末尾。";
        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
        struct InputTime { public uint Size, Time; }
        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool GetLastInputInfo(ref InputTime info);
        static uint LastUserInteraction()
        {
            var info = new InputTime { Size = 8 };
            return GetLastInputInfo(ref info) ? info.Time : 0;
        }
        static byte[] Synthesize(string text, int rate)
        {
            using (var voice = new SpeechSynthesizer())
            using (var buffer = new MemoryStream())
            {
                voice.SelectVoiceByHints(VoiceGender.Female, VoiceAge.Adult, 0, new System.Globalization.CultureInfo("zh-CN"));
                voice.Rate = rate;
                voice.SetOutputToAudioStream(buffer,new SpeechAudioFormatInfo(16000,AudioBitsPerSample.Sixteen,AudioChannel.Mono));
                voice.Speak(text);
                voice.SetOutputToNull();
                return buffer.ToArray();
            }
        }

        static void SaveOffice(WindowSource source, string stage)
        {
            using (var shot = source.Capture())
                File.WriteAllBytes(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"office-" + stage + ".jpg"),
                    Convert.FromBase64String(shot.DataUrl.Split(',')[1]));
        }

        static int OfficeTask(string option)
        {
            var settings = Settings();
            settings.Mode = "independent";
            settings.VisionMaxWidth = 1500;
            settings.VisionJpegQuality = 82;
            settings.CaptureIntervalMs = 170;
            if (option == "--office-resume") settings.OcrMode = "on";
            if (option == "--office")
            {
                var user = AppSettings.Load();
                settings.Mode = user.Mode;
                if (!settings.Independent) throw new Exception("Set independent mode to test local preferences");
                settings.VisionMaxWidth = user.VisionMaxWidth;
                settings.VisionJpegQuality = user.VisionJpegQuality;
                settings.Stream = user.Stream;
                settings.CaptureIntervalMs = user.CaptureIntervalMs;
                settings.OcrMode = user.OcrMode;
            }
            using (var fixture = new OfficeFixture())
            {
                fixture.Open();
                return RunOffice(settings,option,fixture);
            }
        }

        static int RunOffice(AppSettings settings,string option,OfficeFixture fixture)
        {
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            var window = new MainWindow(false,false,settings);
            window.island.Input.IsEnabled = false;
            window.island.More.IsEnabled = false;
            int exit = 1;
            window.Loaded += async delegate
            {
                try
                {
                    await Task.Delay(480);
                    var agent = window.TestAgent;
                    await window.TestChooseWindows(fixture.ExcelPane,fixture.WordPane);
                    Log("Menu selected Excel and Word, width=" + settings.VisionMaxWidth + " quality=" +
                        settings.VisionJpegQuality + " interval=" + settings.CaptureIntervalMs + " OCR=" + settings.OcrMode);
                    var view = (WindowSource)agent.View;
                    agent.ExecuteInput = delegate { throw new Exception("Global input attempted"); };
                    string prefix = option == "--office" ? "typed-" : option.Substring("--office-".Length) + "-";
                    SaveOffice(view,prefix + "before");
                    int count = 0, headers = 0, actions = 0, approvals = 0;
                    bool paused = false, missing = false, changed = false, stale = false;
                    bool observe = option == "--office-observe";
                    string answer = "";
                    var fg = Win32.GetForegroundWindow();
                    var cursor = Cursor.Position;
                    int userActivity = 0, previousUser = 0, betweenChanges = 0;
                    uint inputTime = LastUserInteraction();
                    Win32.UserMouseActivity += delegate { userActivity++; };
                    Win32.UserKeyActivity += delegate { userActivity++; };
                    Win32.StartMouseMonitor();
                    Action anchor = delegate
                    {
                        if (fg != Win32.GetForegroundWindow() || cursor != Cursor.Position) betweenChanges++;
                        fg = Win32.GetForegroundWindow();
                        cursor = Cursor.Position;
                        previousUser = userActivity;
                        inputTime = LastUserInteraction();
                    };
                    Action unchanged = delegate
                    {
                        if (userActivity > previousUser || inputTime != LastUserInteraction())
                        {
                            Log("External input while testing, recording new cursor baseline");
                            anchor(); return;
                        }
                        if (fg != Win32.GetForegroundWindow()) throw new Exception("Foreground changed from " +
                            WindowSurface.Class(fg) + " to " + WindowSurface.Class(Win32.GetForegroundWindow()));
                        if (Cursor.Position != cursor) throw new Exception("System cursor changed " + cursor + " to " + Cursor.Position);
                    };
                    agent.StateChanged += (state,detail) => {
                        if (state == Phase.Done) answer = detail;
                        if (!changed && state == Phase.Thinking && (observe || option == "--office-change"))
                        {
                            // The step's frame is already frozen. Deliberately
                            // invalidate its source before the reply can write.
                            fixture.ReplaceSourceNumber();
                            changed = true;
                            Log("Changed the last digit of the source during planning");
                        }
                        if (state == Phase.Watching && detail.Contains("已拦截旧输入")) stale = true;
                        if (state == Phase.Watching && detail.Contains("等待窗口恢复")) missing = true;
                        if (state == Phase.Acting) anchor();
                        if (state == Phase.Confirming) approvals++;
                        if (state != Phase.Seeing) Log("UI " + state + " " + SafeError(detail));
                    };
                    agent.SessionChanged += status => {
                        if (status == "已连接") Interlocked.Increment(ref headers);
                        if (status == "空闲") Log("Request " + agent.Latency.Requests + " " + agent.Latency.LastRequestMs + " ms");
                    };
                    agent.BeforeIndependentInput = (plan,target,label) => {
                        unchanged();
                        if (observe) throw new Exception("Read-only test cannot send input");
                        if (!target.Surface.Isolated || (target.Surface.Handle != fixture.ExcelPane.Handle && target.Surface.Handle != fixture.WordPane.Handle) ||
                            !agent.Pointer.IsVisible || agent.Pointer.Position != target.Point) throw new Exception("Outside test surface");
                        if (plan.Action == "click" || plan.Action == "double_click" || plan.Action == "move") return;
                        if (label != "Excel B3" && label != "Word 正文") throw new Exception("Wrong destination " + label);
                        if (plan.Action == "key" && (plan.Key == "end" || (label == "Excel B3" && plan.Key == "enter"))) return;
                        if (!plan.WritesText || plan.Text != fixture.Number.ToString()) throw new Exception("Unexpected write");
                    };
                    agent.IndependentAction += (plan,label) => {
                        unchanged();
                        actions++;
                        if (plan.WritesText) count++;
                        Log("Virtual " + plan.Describe() + " " + plan.Cell + plan.Anchor + " " + label + " visits=" + agent.Pointer.Visits);
                    };
                    string text = observe ? "只读取 Excel 中蓝色的四位数字，在 done 的 note 中报告这个编号，禁止操作或标注。" : OfficeFixture.TaskText;
                    if (option == "--office-interrupt" || option == "--office-voice")
                    {
                        text = await Task.Run(() => StreamSpeech(settings,Synthesize(OfficeSpeech,2)));
                        if (!text.Contains("蓝色") || !text.Contains("黄色") || !text.Contains("文档")) throw new Exception("Speech mismatch");
                        Log("ASR " + text);
                    }
                    if (option == "--office-interrupt")
                    {
                        window.TestSpeech("观察这张测试表格");
                        await Until(() => Volatile.Read(ref headers) >= 1,6500,"Esc test request");
                        if (!agent.IsRunning || actions != 0) throw new Exception("Request ended early");
                        var t = Stopwatch.StartNew();
                        window.TestEscape();
                        await Until(() => !agent.IsRunning && !window.queue.Running,1200,"stopping");
                        if (actions != 0 || agent.Completed) throw new Exception("Late input after Esc");
                        Log("Esc handler to idle " + t.ElapsedMilliseconds + " ms");
                    }
                    int before = Volatile.Read(ref headers);
                    var elapsed = Stopwatch.StartNew();
                    if (option == "--office-session")
                    {
                        var audio = new SyntheticSource();
                        window.BeginTranscription(audio,new DeepSeekAsrClient(settings));
                        long speechEnd = await FeedAsync(audio,OfficeSpeech);
                        await Until(() => agent.IsRunning,11000,"speech session");
                        if (!window.queue.Active.Contains("蓝色") || !window.queue.Active.Contains("文档"))
                            throw new Exception("Speech command mismatch");
                        Log("Speech end to task " + (Timer.ElapsedMilliseconds-speechEnd) + " ms");
                        elapsed.Restart();
                        window.TestMouse(); window.TestKey();
                        if (agent.IsPaused) throw new Exception("Incidental pause");
                        long atPause = 0, atResume = 0;
                        agent.StateChanged += (state,detail) => {
                            if (state == Phase.Paused) atPause = Timer.ElapsedMilliseconds;
                            if (state == Phase.Thinking && atPause > 0 && atResume == 0) atResume = Timer.ElapsedMilliseconds;
                        };
                        speechEnd = await FeedAsync(audio,"暂停");
                        await Until(() => agent.IsPaused,4500,"spoken pause");
                        Log("Spoken pause to paused " + (atPause-speechEnd) + " ms");
                        int held = actions;
                        await Task.Delay(380);
                        if (actions != held || agent.Pointer.IsVisible || !agent.IsPaused) throw new Exception("Unstable pause");
                        speechEnd = await FeedAsync(audio,"继续");
                        await Until(() => atResume != 0,8500,"spoken resume");
                        Log("Spoken resume to fresh frame " + (atResume-speechEnd) + " ms");
                        paused = true;
                    }
                    else if (observe || option == "--office" || option == "--office-resume" || option == "--office-change")
                    {
                        window.island.Input.Text = text;
                        window.SendDraft(false);
                    }
                    else window.TestSpeech(text);
                    if (option == "--office-resume")
                    {
                        await Until(() => Volatile.Read(ref headers) > before,6500,"in-flight visual request");
                        fixture.Minimize(true);
                        await Until(() => missing,5000,"waiting for missing window");
                        long saved = agent.Latency.Requests;
                        await Task.Delay(850);
                        if (agent.IsPaused || !agent.IsRunning || actions != 0 || agent.Latency.Requests != saved)
                            throw new Exception("Lost isolation while minimized");
                        Log("No writes or model calls while minimized");
                        fixture.Minimize(false);
                        var timer = Stopwatch.StartNew();
                        await Until(() => agent.Latency.Requests > saved,3500,"recovering after restore");
                        Log("Window restore to fresh request " + timer.ElapsedMilliseconds + " ms");
                        SaveOffice(view,"restored");
                        Log("Restored " + view.Area);
                    }
                    if (option == "--office-interrupt")
                    {
                        await Until(() => Volatile.Read(ref headers) > before,6500,"pause request");
                        var t = Stopwatch.StartNew();
                        window.TestMouse(); window.TestKey(); window.TestSpeech("现在我在用电脑");
                        if (!agent.IsRunning || agent.IsPaused || window.queue.Active != text) throw new Exception("Unexpected interruption");
                        window.TestSpeech("暂停。");
                        if (!agent.IsPaused) throw new Exception("Pause failed");
                        Log("Explicit pause " + t.ElapsedMilliseconds + " ms");
                        await Task.Delay(450);
                        if (!agent.IsPaused || actions != 0) throw new Exception("Input while paused");
                        t.Restart();
                        long previous = agent.Latency.Requests;
                        window.TestSpeech("继续。");
                        await Until(() => agent.Latency.Requests > previous,2200,"fresh request");
                        Log("Resume to new request " + t.ElapsedMilliseconds + " ms");
                        paused = true;
                    }
                    await Until(delegate {
                        if (agent.Reviewing || agent.IsPaused || agent.Latency.Requests > 14) throw new Exception("Review, spurious pause or loop");
                        return !window.queue.Running;
                    },45000,"completing Office task");
                    await Task.Delay(200);
                    anchor();
                    SaveOffice(view,prefix + "after");
                    bool verified = observe ? (changed && agent.Latency.Requests >= 2 && answer.Contains(fixture.Number.ToString()) &&
                        fixture.UnmodifiedDestinations()) : fixture.Verified();
                    if (option == "--office-change" && (!changed || !stale)) throw new Exception("Expected changed data to reject stale write");
                    Log("Readback=" + verified + " writes=" + count + " approvals=" + approvals + " pointer=" + agent.Pointer.IsVisible);
                    if (!agent.Completed || !verified || count != (observe ? 0 : 2) || approvals != 0 || agent.Pointer.IsVisible)
                        throw new Exception("Completion not verified");
                    Log("PASS " + option + " " + elapsed.ElapsedMilliseconds + " ms, actions=" + actions +
                        " requests=" + agent.Latency.Requests + " pause=" + paused + " input signals=" + userActivity +
                        " changes between actions=" + betweenChanges + " cursor and foreground checks passed");
                    exit = 0;
                }
                catch (Exception ex) { Log("FAIL " + ex.GetType().Name + " " + SafeError(ex.Message)); }
                finally { window.TestStop(); window.Close(); app.Shutdown(exit); }
            };
            app.Run(window);
            GC.Collect(); GC.WaitForPendingFinalizers();
            return exit;
        }
    }
}
