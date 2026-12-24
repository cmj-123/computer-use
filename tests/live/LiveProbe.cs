using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Speech.AudioFormat;
using System.Speech.Synthesis;
using System.Threading;
using System.Threading.Tasks;

namespace ComputerUse
{
    internal static partial class LiveProbe
    {
        const string Phrase = "把蓝色数字填进输入框，然后点击完成。";
        static readonly Stopwatch Timer = Stopwatch.StartNew();
        static void Log(string text) { Console.WriteLine("{0,6} ms  {1}", Timer.ElapsedMilliseconds, text); }
        static AppSettings Settings()
        {
            var local = AppSettings.Load();
            if (String.IsNullOrWhiteSpace(local.ApiKey) || local.BaseUrl.TrimEnd('/') != "https://api.deepseek.com")
                throw new InvalidOperationException("No official DeepSeek key in local settings");
            return new AppSettings { ApiKey = local.ApiKey, Model = "deepseek-flash", SpeechEnabled = false,
                CaptureIntervalMs = 85, Stream = true, VisionMaxWidth = 800, VisionJpegQuality = 80 };
        }

        [STAThread]
        static int Main(string[] args)
        {
            Timer.Restart();
            Console.OutputEncoding = System.Text.Encoding.UTF8;
            try
            {
                if(args.Length==1 && args[0]=="--modal-pad") { ModalPad(); return 0; }
                if(args.Length==1 && args[0]=="--routing-check") return RoutingCheck();
                if(args.Length==1 && args[0]=="--browser-mode-check") return BrowserModeCheck().GetAwaiter().GetResult();
                if(args.Length==1 && args[0]=="--chrome-mode-check") return BrowserModeCheck("chrome").GetAwaiter().GetResult();
                if(args.Length==1 && args[0]=="--browser-default-check") return DefaultBrowserCheck().GetAwaiter().GetResult();
                if(args.Length==1 && args[0]=="--lookup-check") return LookupCheck().GetAwaiter().GetResult();
                if(args.Length==1 && (args[0]=="--island-public" || args[0]=="--island-form")) return IslandFlow(args[0]=="--island-public");
                if(args.Length>=2 && args[0]=="--public-task") return PublicProbe(args[1],false,0,args.Skip(2).ToArray());
                if(args.Length==3 && args[0]=="--public-amend")
                {
                    testAmendment=args[2];
                    return PublicProbe(args[1]);
                }
                if(args.Length>=3 && args[0]=="--public-recovery")
                {
                    replaceTestWindow=true;
                    return PublicProbe(args[1],false,0,args.Skip(2).ToArray());
                }
                if(args.Length==2 && args[0]=="--assisted-task") return PublicProbe(args[1],true);
                if(args.Length==3 && args[0]=="--read-window") {
                    uint pid;
                    if(!uint.TryParse(args[1],out pid) || pid==0) return 2;
                    return PublicProbe(args[2],true,pid);
                }
                if(args.Length==1 && args[0]=="--reason-check") return ReasonCheck().GetAwaiter().GetResult();
                if (args.Length == 1 && args[0] == "--speech-check")
                {
                    bool acoustic;
                    var transcript = Listen(Settings(), out acoustic);
                    return IsTask(transcript) && acoustic ? 0 : 2;
                }
                if (args.Length==1 && args[0]=="--package-check")
                {
                    string package;
                    if(!PackagedApps.Prepare().GetAwaiter().GetResult().TryGetValue("计算器",out package) || package==null)
                        throw new Exception("Calculator missing from app index");
                    var existing=WindowSurface.Visible(Win32.VirtualScreen,true,true).Where(w=>AppLaunch.IsApp(w,"计算器")).ToArray();
                    bool activated=false;
                    var result=AppLaunch.EnsureAsync("打开计算器",CancellationToken.None,msg=>{
                        Log(msg); if(msg.Contains("核对商店")) activated=true;
                    }).GetAwaiter().GetResult();
                    if(result.Completed==null || result.Windows.Count!=1 ||
                        (!activated && !existing.Any(w=>w.Root==result.Windows[0].Root)) ||
                        !AppLaunch.IsApp(result.Windows[0],"计算器")) throw new Exception("Package not verified");
                    Log(activated?"PASS Calculator package activation":"PASS Calculator index and existing window reuse");
                    return 0;
                }
                if (args.Length==1 && args[0]=="--tray-check") return TrayCheck();
                if (args.Length==1 && args[0]=="--wechat-check") return WeChatCheck();
                if (args.Length==1 && args[0]=="--launch-check")
                {
                    Func<WindowSurface[]> paint=()=>WindowSurface.Visible(Win32.VirtualScreen,true).Where(w=>AppLaunch.IsApp(w,"paint")).ToArray();
                    int before=paint().Length;
                    AppLaunch.EnsureAsync("打开画图",CancellationToken.None).GetAwaiter().GetResult();
                    var first=paint();
                    AppLaunch.EnsureAsync("打开画图",CancellationToken.None).GetAwaiter().GetResult();
                    if(first.Length!=Math.Max(1,before) || !first.Select(w=>w.Root).OrderBy(h=>h.ToInt64()).SequenceEqual(paint().Select(w=>w.Root).OrderBy(h=>h.ToInt64())))
                        throw new Exception("Paint launch or reuse failed");
                    Log("PASS Paint "+(before==0?"launch and reuse":"reuse"));
                    return 0;
                }
                if (args.Length==2 && args[0]=="--drop-target") return DropProbe.Run(args[1]);
                if (args.Length==1 && args[0]=="--deepseek-ask") return AskProbe();
                if (args.Length==1 && args[0]=="--open-web") return WebProbe().GetAwaiter().GetResult();
                if (args.Length==1 && args[0]=="--deepseek-workflow") return DesktopFlow(true,true,true);
                if (args.Length==1 && args[0]=="--deepseek-tabs") return DesktopFlow(true,true);
                if (args.Length == 1 && args[0] == "--deepseek-desktop") return DesktopFlow(true);
                if (args.Length == 1 && args[0] == "--desktop-flow") return DesktopFlow();
                if (args.Length == 1 && args[0] == "--vision") return Vision();
                if (args.Length == 1 && args[0] == "--office-view") return OfficeView();
                if (args.Length == 1 && (args[0] == "--office" || args[0] == "--office-interrupt" ||
                    args[0] == "--office-resume" || args[0] == "--office-change" || args[0] == "--office-observe" ||
                    args[0] == "--office-voice" || args[0] == "--office-session"))
                    return OfficeTask(args[0]);
                if (args.Length == 1 && args[0] == "--pad") { TestPad.ShowPad(); return 0; }
                if (args.Length == 1 && args[0] == "--native-pad") { TestPad.ShowPad(true); return 0; }
                if (args.Length == 1 && args[0] == "--wpf-pad") { WpfPad(); return 0; }
                if (args.Length == 1 && args[0] == "--background-controls") return BackgroundControls();
                if (args.Length == 1 && args[0] == "--local-voice") return LocalVoice();
                if (args.Length == 1 && args[0] == "--ocr") return OcrSmoke();
                if (args.Length == 1 && args[0] == "--release-check") return ReleaseCheck(false);
                if (args.Length == 1 && args[0] == "--retire-idle-release") return ReleaseCheck(true);
                if (args.Length == 1 && args[0] == "--microphone-health") return MicrophoneHealth();
                if (args.Length == 1 && (args[0] == "--direct" || args[0] == "--interrupt" || args[0] == "--acoustic"))
                    return Run(args[0]);
                Log("Specify --direct, --interrupt, --acoustic, --speech-check or --vision");
                return 1;
            }
            catch (Exception ex) { Log("FAIL " + ex.GetType().Name + " " + SafeError(ex.Message)); return 1; }
        }

        static int OcrSmoke()
        {
            var settings = new AppSettings { VisionJpegQuality = 80 };
            var bitmap = new System.Drawing.Bitmap(1000,540);
            using (var g = System.Drawing.Graphics.FromImage(bitmap))
            using (var font = new System.Drawing.Font("Microsoft YaHei UI",32))
            {
                g.Clear(System.Drawing.Color.White);
                g.DrawString("测试编号",font,System.Drawing.Brushes.Black,340,120);
                g.DrawString("6136",font,System.Drawing.Brushes.Blue,390,250);
            }
            using (var shot = Screen.Encode(settings,bitmap,new System.Drawing.Rectangle(0,0,1000,540),IntPtr.Zero,"fixture"))
            using (var stop = new CancellationTokenSource(4500))
            {
                var frame = new ScreenFrame(shot.DataUrl,"fixture",shot.Area,DateTime.UtcNow);
                for (int i=0;i<3;i++)
                {
                    var t = Stopwatch.StartNew();
                    string result = Ocr.ReadFrameAsync(frame,settings.Locale,stop.Token).GetAwaiter().GetResult();
                    Log("OCR " + t.ElapsedMilliseconds + " ms " + result.Trim().Replace("\n"," ").Replace("\r",""));
                    if (!result.Contains("6136") || !result.Contains("测试编号"))
                    {
                        Log("OCR raw " + Ocr.ReadAsync(bitmap,settings.Locale,stop.Token).GetAwaiter().GetResult());
                        return 1;
                    }
                }
                return 0;
            }
        }

        static int Vision()
        {
            var settings = Settings();
            var bitmap = new System.Drawing.Bitmap(800, 440);
            using (var g = System.Drawing.Graphics.FromImage(bitmap))
            using (var font = new System.Drawing.Font("Arial", 40))
            {
                g.Clear(System.Drawing.Color.White);
                g.DrawString("5739", font, System.Drawing.Brushes.Blue, 310, 65);
                g.DrawRectangle(System.Drawing.Pens.Black, 120, 160, 560, 84);
                g.FillRectangle(System.Drawing.Brushes.Green, 240, 300, 320, 90);
                g.DrawString("Finish", font, System.Drawing.Brushes.White, 320, 310);
            }
            using (var frame = Screen.Encode(settings, bitmap, new System.Drawing.Rectangle(0,0,800,440), IntPtr.Zero, "Test"))
            using (var client = new ModelClient(settings))
            using (var timeout = new CancellationTokenSource(30000))
            {
                client.ResponseHeaders += ms => Log("Headers " + ms);
                int passed = 0;
                foreach (bool stream in new [] { true, false })
                {
                    settings.Stream = stream;
                    Log("Vision stream=" + stream);
                    try
                    {
                        var result = client.NextAsync(Phrase, new [] { frame.DataUrl }, "", "Test", "", timeout.Token).GetAwaiter().GetResult();
                        Log("Action=" + result.Action + " x=" + result.X + " y=" + result.Y);
                        if (result.Action == "click" && result.X > 150 && result.X < 850 && result.Y > 360 && result.Y < 560) passed++;
                    }
                    catch (Exception ex) { Log(SafeError(ex.Message)); }
                }
                return passed == 2 ? 0 : 1;
            }
        }

        static int LocalVoice()
        {
            int ok = 0, wrong = 0;
            using (var local = new ControlRecognizer())
            foreach (var text in new [] { "暂停", "继续", "停止", "暂停任务", "继续任务", "停止任务",
                "大家好", "在这里", "今天", "计算", "好的", "嗯", "等下", "暂停一下视频", "继续下单", "这本书",
                "请停止音乐", "继续开会", "我说继续", "请暂停任务提示", "暂停任务提醒", "执行", "继续输入", "停止录音", "停止下雨" })
            {
                var pcm = Synthesize(text,2);
                var ring = new AudioRingBuffer(64);
                for (int i = 0; i < pcm.Length+16000; i+=3200)
                {
                    var frame = new byte[3200];
                    if (i < pcm.Length) Buffer.BlockCopy(pcm,i,frame,0,Math.Min(3200,pcm.Length-i));
                    ring.Add(frame);
                }
                var frames = new SpeechSegments().Next(ring.Snapshot());
                var t = Stopwatch.StartNew();
                string command = local.Match(frames);
                Log(text + " -> " + command + " heard=" + local.Heard + " confidence=" + local.Confidence +
                    " audio=" + local.StartMs + "-" + local.EndMs + " frames=" + (frames == null ? 0 : frames.Count) +
                    " cost=" + t.ElapsedMilliseconds + " ms");
                if (command.Length > 0 && command != text) wrong++;
                if (command == text) ok++;
            }
            Log("Matched " + ok + " of 6, " + (6-ok) + " delegated, false triggers=" + wrong);
            return ok >= 3 && wrong == 0 ? 0 : 1;
        }

        // No file, playback or upload. Only check packet sizes, sequence and
        // that the physical input endpoint can be released and re-opened.
        static int MicrophoneHealth()
        {
            for (int cycle = 0; cycle < 3; cycle++)
            using (var mic = new MicrophoneStream())
            {
                if (!mic.Start()) throw new Exception("Cannot open system microphone");
                if (!SpinWait.SpinUntil(() => mic.Snapshot().Count >= 6,2500)) throw new Exception("Missing microphone frames");
                var timer = Stopwatch.StartNew();
                Task release = mic.ReleaseAsync();
                long detach = timer.ElapsedMilliseconds;
                if (!release.Wait(2500)) throw new Exception("Slow microphone release");
                var frames = mic.Snapshot();
                if (frames.Any(f => f.Pcm16.Length != 3200) || mic.IsRunning) throw new Exception("Invalid microphone shutdown");
                for (int i=1;i<frames.Count;i++)
                    if (frames[i].Sequence != frames[i-1].Sequence+1) throw new Exception("Dropped frame");
                Log("Microphone cycle " + (cycle+1) + " 16 kHz frames=" + frames.Count + " detach=" + detach +
                    " ms release=" + timer.ElapsedMilliseconds + " ms");
            }
            return 0;
        }

        static string SafeError(string error)
        {
            return System.Text.RegularExpressions.Regex.Replace(error, @"sk-[\w-]+", "[redacted]").Split('\n')[0];
        }

        static bool IsTask(string text)
        {
            return text != null && text.Contains("蓝色") && text.Contains("输入框") && text.Contains("完成");
        }

        static string Listen(AppSettings settings, out bool acoustic, bool direct = false)
        {
            acoustic = false;
            using (var voice = new SpeechSynthesizer())
            using (var buffer = new MemoryStream())
            using (var mic = new MicrophoneStream(96))
            using (var asr = new DeepSeekAsrClient(settings))
            {
                voice.SelectVoiceByHints(VoiceGender.Female, VoiceAge.Adult, 0, new System.Globalization.CultureInfo("zh-CN"));
                voice.SetOutputToAudioStream(buffer, new SpeechAudioFormatInfo(16000, AudioBitsPerSample.Sixteen, AudioChannel.Mono));
                voice.Speak(Phrase);
                voice.SetOutputToNull();
                var pcm = buffer.ToArray();
                Log("Synthetic reference duration=" + pcm.Length / 32 + " ms");
                string result = "";
                if (!direct && mic.Start())
                {
                    Log("Microphone open, 16 kHz mono");
                    Thread.Sleep(350);
                    voice.SetOutputToDefaultAudioDevice();
                    voice.Speak(Phrase);
                    Log("Playback ended");
                    Thread.Sleep(510);
                    mic.Dispose();
                    var frames = mic.Snapshot();
                    var peak = frames.Count == 0 ? 0 : frames.Max(f => VoiceIsland.Level(f.Pcm16));
                    Log("Microphone frames=" + frames.Count + " peak=" + peak.ToString("F3"));
                    if (peak > .005)
                    {
                        result = Transcribe(asr, frames);
                        acoustic = IsTask(result);
                        Log("Microphone ASR task matched=" + acoustic);
                    }
                }
                else if (!direct) Log("Microphone unavailable");
                if (!acoustic)
                {
                    Log("Direct synthesis PCM, no microphone for this ASR");
                    result = StreamSpeech(settings, pcm);
                }
                if (IsTask(result)) Log("ASR task validated");
                return result;
            }
        }

        sealed class SyntheticSource : IAudioFrameSource
        {
            public readonly AudioRingBuffer Ring = new AudioRingBuffer(64);
            public IList<AudioFrame> Snapshot() { return Ring.Snapshot(); }
        }

        static string StreamSpeech(AppSettings settings, byte[] pcm)
        {
            var source = new SyntheticSource();
            var done = new TaskCompletionSource<string>();
            long upload = 0;
            using (var stream = new ContinuousAsrStream(new DeepSeekAsrClient(settings), source))
            {
                stream.StatusChanged += status => {
                    if (status == "识别中") upload = Timer.ElapsedMilliseconds;
                    Log("ASR " + SafeError(status));
                };
                stream.Transcript += text => {
                    Log("DeepSeek ASR upload to result=" + (Timer.ElapsedMilliseconds-upload) + " ms");
                    done.TrySetResult(text);
                };
                stream.Start();
                var playback = Stopwatch.StartNew();
                for (int offset = 0; offset < pcm.Length + 22400 && !done.Task.IsCompleted; offset += 3200)
                {
                    var data = new byte[3200];
                    if (offset < pcm.Length) Buffer.BlockCopy(pcm,offset,data,0,Math.Min(3200,pcm.Length-offset));
                    int delay = (int)(100 + offset / 32 - playback.ElapsedMilliseconds);
                    if (delay > 0) Thread.Sleep(delay);
                    source.Ring.Add(data);
                }
                if (!done.Task.Wait(12000)) throw new Exception("No ASR transcript");
                return done.Task.Result;
            }
        }

        static string Control(AppSettings settings, string phrase)
        {
            using (var voice = new SpeechSynthesizer())
            using (var buffer = new MemoryStream())
            using (var asr = new DeepSeekAsrClient(settings))
            {
                voice.SelectVoiceByHints(VoiceGender.Female, VoiceAge.Adult, 0, new System.Globalization.CultureInfo("zh-CN"));
                voice.SetOutputToAudioStream(buffer, new SpeechAudioFormatInfo(16000,AudioBitsPerSample.Sixteen,AudioChannel.Mono));
                voice.Speak(phrase + "。");
                voice.SetOutputToNull();
                var result = Transcribe(asr,new [] { new AudioFrame(buffer.ToArray(),DateTime.UtcNow,1) });
                if (result.Trim().TrimEnd('。','！','.','!','，') != phrase) throw new Exception("ASR control mismatch");
                Log("Validated control " + phrase);
                return result;
            }
        }

        static string Transcribe(DeepSeekAsrClient asr, IList<AudioFrame> frames)
        {
            var timer = Stopwatch.StartNew();
            using (var cts = new CancellationTokenSource(12000))
            {
                var result = asr.TranscribeAsync(frames,cts.Token).GetAwaiter().GetResult();
                Log("DeepSeek ASR " + timer.ElapsedMilliseconds + " ms, " + result.Length + " chars");
                return result;
            }
        }
    }
}
