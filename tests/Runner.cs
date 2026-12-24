using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace ComputerUse.Tests
{
    internal static partial class Runner
    {
        static int passed, failed;
        [STAThread]
        static void Main()
        {
            if (Array.IndexOf(Environment.GetCommandLineArgs(), "--closure-pad") >= 0)
            {
                ClosurePadHost.Run();
                return;
            }
            Test("Json accepts object and rejects duplicate", delegate
            {
                var map = Json.Object(@"{""action"":""click"",""x"":1}");
                Equal("click", map["action"] as string);
                Throws(delegate { Json.Object(@"{""x"":1,""x"":2}"); });
            });
            Test("Plan bounds and exact fields", delegate
            {
                var click = Plan.Parse(@"{""action"":""click"",""x"":500,""y"":250,""note"":""go""}");
                Equal("click", click.Action); Equal(500, click.X); Equal(250, click.Y);
                Throws(delegate { Plan.Parse(@"{""action"":""click"",""x"":1001,""y"":1}"); });
                Throws(delegate { Plan.Parse(@"{""action"":""type"",""text"":""x"",""extra"":1}"); });
                string fence = new string((char)96, 3) + "json\n{\"action\":\"done\",\"note\":\"ok\"}\n" + new string((char)96, 3);
                Equal("done", Plan.Parse(fence).Action);
            });
            Test("Plan key allow-list", delegate
            {
                Equal("ctrl+v", Plan.Parse(@"{""action"":""key"",""key"":""ctrl+v""}").Key);
                Throws(delegate { Plan.Parse(@"{""action"":""key"",""key"":""alt+f4""}"); });
            });
            Test("Coordinate mapping", delegate
            {
                Equal(0, Coords.Pixel(0, 1920)); Equal(1919, Coords.Pixel(1000, 1920));
                Equal(960, Coords.Pixel(500, 1921));
                Equal(0, Coords.Scale(0, 100)); Equal(1000, Coords.Scale(99, 100));
            });
            Test("Safety review", delegate
            {
                var click = Plan.Parse(@"{""action"":""click"",""x"":10,""y"":10}");
                var submit = Plan.Parse(@"{""action"":""click"",""x"":10,""y"":10,""note"":""发送""}");
                IsFalse(Safety.NeedsReview(ControlMode.Auto, click, "打开设置"));
                IsTrue(Safety.NeedsReview(ControlMode.Auto, submit, "完成任务"));
                IsTrue(Safety.NeedsReview(ControlMode.Review, click, "打开设置"));
                IsFalse(Safety.NeedsReview(ControlMode.Guide, submit, "完成任务"));
            });
            Test("Settings round trip uses bounded fields", delegate
            {
                string old = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".json");
                try
                {
                    var settings = AppSettings.Load(old); settings.BaseUrl = "http://localhost:1"; settings.CaptureIntervalMs = 123; settings.DeepSeekAsrEnabled = true; settings.Save(old);
                    var loaded = AppSettings.Load(old);
                    Equal("http://localhost:1", loaded.BaseUrl); Equal(123, loaded.CaptureIntervalMs); IsTrue(loaded.DeepSeekAsrEnabled);
                }
                finally { if (File.Exists(old)) File.Delete(old); }
            });
            Test("Execution gate pauses and resumes", delegate
            {
                var gate = new ExecutionGate();
                IsFalse(gate.IsPaused);
                IsTrue(gate.Takeover());
                IsTrue(gate.IsPaused);
                IsFalse(gate.Takeover());
                IsTrue(gate.TogglePause() == false);
                IsFalse(gate.IsPaused);
            });
            Test("Mouse takeover ignores injected input and filters tiny moves", delegate
            {
                var detector = new MouseTakeoverDetector();
                DateTime now = DateTime.UtcNow;
                IsFalse(detector.Observe(false, false, 10, 10, now));
                IsFalse(detector.Observe(true, false, 80, 80, now.AddMilliseconds(200)));
                IsFalse(detector.Observe(false, false, 12, 12, now.AddMilliseconds(200)));
                IsTrue(detector.Observe(false, false, 30, 30, now.AddMilliseconds(400)));
                IsTrue(detector.Observe(false, true, 30, 30, now.AddMilliseconds(600)));
            });
            Test("Voice speaker emits enabled messages", delegate
            {
                string spoken = "";
                using (var speaker = new VoiceSpeaker(delegate(string value) { spoken = value; }))
                {
                    speaker.Speak("任务已完成");
                    Equal("任务已完成", spoken);
                    speaker.Enabled = false;
                    speaker.Speak("不会播报");
                    Equal("任务已完成", spoken);
                }
            });
            Test("Audio ring buffer keeps newest frames", delegate
            {
                var ring = new AudioRingBuffer(2);
                ring.Add(new byte[] { 1 }); ring.Add(new byte[] { 2 }); ring.Add(new byte[] { 3 });
                var frames = ring.Snapshot();
                Equal(2, frames.Count); Equal((byte)2, frames[0].Pcm16[0]); Equal((byte)3, frames[1].Pcm16[0]);
            });
            Test("Audio WAV encoder writes PCM headers", delegate
            {
                var frames = new List<AudioFrame> { new AudioFrame(new byte[] { 1, 2, 3, 4 }, DateTime.UtcNow, 1) };
                byte[] wav = AudioWav.Encode(frames);
                Equal(48, wav.Length);
                Equal((byte)'R', wav[0]); Equal((byte)'I', wav[1]); Equal((byte)'F', wav[2]); Equal((byte)'F', wav[3]);
                Equal((byte)'W', wav[8]); Equal((byte)'A', wav[9]); Equal((byte)'V', wav[10]); Equal((byte)'E', wav[11]);
            });
            Test("Realtime media aligns audio to the latest screen timestamp", delegate
            {
                DateTime anchor = DateTime.UtcNow;
                var screens = new List<ScreenFrame>
                {
                    new ScreenFrame("data:one", "a", new System.Drawing.Rectangle(0, 0, 10, 10), anchor.AddMilliseconds(-100), 1),
                    new ScreenFrame("data:two", "a", new System.Drawing.Rectangle(0, 0, 10, 10), anchor, 2)
                };
                var audio = new List<AudioFrame>
                {
                    new AudioFrame(new byte[] { 1 }, anchor.AddMilliseconds(-500), 1),
                    new AudioFrame(new byte[] { 2 }, anchor.AddMilliseconds(-1400), 2),
                    new AudioFrame(new byte[] { 3 }, anchor.AddMilliseconds(400), 3)
                };
                var media = RealtimeMediaWindow.Align(screens, audio, "你好");
                Equal(2, media.ScreenDataUrls.Count); Equal(1, media.AudioFrames.Count); IsTrue(media.DescribeAudio().Contains("你好"));
            });
            Test("Continuous ASR stream is interruptible", delegate
            {
                var source = new FakeAudioSource();
                DateTime now = DateTime.UtcNow;
                source.AddPhrase(now);
                var transcriber = new BlockingTranscriber();
                var stream = new ContinuousAsrStream(transcriber, source);
                stream.Start(); Thread.Sleep(120); stream.Stop();
                for (int i = 0; i < 20 && stream.IsRunning; i++) Thread.Sleep(25);
                IsTrue(transcriber.Cancelled); IsFalse(stream.IsRunning); stream.Dispose();
            });
            Test("Continuous ASR stream recovers after transcription errors", delegate
            {
                var source = new FakeAudioSource();
                DateTime now = DateTime.UtcNow;
                source.AddPhrase(now);
                var transcriber = new RecoveringTranscriber(source, now);
                var completed = new ManualResetEvent(false);
                string text = "";
                var stream = new ContinuousAsrStream(transcriber, source);
                stream.Transcript += delegate(string value) { text = value; completed.Set(); };
                stream.Start();
                IsTrue(completed.WaitOne(2500));
                Equal("恢复", text); IsTrue(stream.IsRunning); IsTrue(transcriber.Attempts >= 3);
                stream.Stop(); stream.Dispose(); completed.Close();
            });
            Test("DeepSeek ASR client uploads WAV and parses text", delegate
            {
                string requestBody = "";
                var listener = new TcpListener(IPAddress.Loopback, 0); listener.Start();
                int port = ((IPEndPoint)listener.LocalEndpoint).Port;
                var server = new Thread(new ThreadStart(delegate
                {
                    using (TcpClient client = listener.AcceptTcpClient())
                    using (NetworkStream stream = client.GetStream())
                    {
                        requestBody = Encoding.UTF8.GetString(ReadRequest(stream));
                        WriteResponse(stream, 200, "{\"text\":\"打开浏览器\"}");
                    }
                }));
                server.Start();
                try
                {
                    var settings = new AppSettings { BaseUrl = "http://127.0.0.1:" + port, Model = "test" };
                    using (var asr = new DeepSeekAsrClient(settings))
                    {
                        string text = asr.TranscribeAsync(new List<AudioFrame> { new AudioFrame(new byte[] { 1, 2 }, DateTime.UtcNow, 1) }, CancellationToken.None).GetAwaiter().GetResult();
                        Equal("打开浏览器", text);
                    }
                    IsTrue(requestBody.Contains("speech.wav"));
                }
                finally { listener.Stop(); if (server.IsAlive) server.Join(1000); }
            });
            Test("Model request and agent complete end to end", delegate
            {
                string requestBody = "";
                var listener = new TcpListener(IPAddress.Loopback, 0);
                listener.Start();
                int port = ((IPEndPoint)listener.LocalEndpoint).Port;
                var server = new Thread(new ThreadStart(delegate
                {
                    using (TcpClient client = listener.AcceptTcpClient())
                    using (NetworkStream stream = client.GetStream())
                    {
                        var bytes = new List<byte>();
                        int contentLength = 0;
                        var header = new StringBuilder();
                        int previous = -1, current;
                        while ((current = stream.ReadByte()) >= 0)
                        {
                            header.Append((char)current);
                            if (previous == 13 && current == 10 && header.ToString().EndsWith("\r\n\r\n", StringComparison.Ordinal)) break;
                            previous = current;
                        }
                        string headers = header.ToString();
                        foreach (string line in headers.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
                            if (line.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase)) Int32.TryParse(line.Substring(15).Trim(), out contentLength);
                        for (int i = 0; i < contentLength; i++) bytes.Add((byte)stream.ReadByte());
                        requestBody = Encoding.UTF8.GetString(bytes.ToArray());
                        string payload = "{\"choices\":[{\"message\":{\"content\":\"{\\\"action\\\":\\\"done\\\",\\\"note\\\":\\\"e2e\\\"}\"}}]}";
                        string response = "HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nContent-Length: " + Encoding.UTF8.GetByteCount(payload) + "\r\nConnection: close\r\n\r\n" + payload;
                        byte[] output = Encoding.UTF8.GetBytes(response); stream.Write(output, 0, output.Length);
                    }
                }));
                server.Start();
                try
                {
                    var settings = new AppSettings { BaseUrl = "http://127.0.0.1:" + port, Model = "test", VisionMaxWidth = 320, CaptureIntervalMs = 80 };
                    var agent = new Agent(settings, null);
                    Phase last = Phase.Idle; agent.StateChanged += delegate(Phase phase, string text) { last = phase; };
                    agent.StartAsync("测试屏幕任务").GetAwaiter().GetResult();
                    IsFalse(agent.IsRunning); Equal(Phase.Done, last);
                    IsTrue(requestBody.Contains("image_url")); IsTrue(requestBody.Contains("detail"));
                }
                finally { listener.Stop(); if (server.IsAlive) server.Join(1000); }
            });
            Test("Agent pauses and resumes an active realtime request", delegate
            {
                var listener = new TcpListener(IPAddress.Loopback, 0);
                listener.Start();
                int port = ((IPEndPoint)listener.LocalEndpoint).Port;
                var server = new Thread(new ThreadStart(delegate
                {
                    for (int attempt = 0; attempt < 2; attempt++)
                    {
                        using (TcpClient client = listener.AcceptTcpClient())
                        using (NetworkStream stream = client.GetStream())
                        {
                            ReadRequest(stream);
                            if (attempt == 0)
                            {
                                Thread.Sleep(500);
                                try { WriteResponse(stream, 200, "{\"choices\":[{\"message\":{\"content\":\"{\\\"action\\\":\\\"watch\\\"}\"}}]}"); } catch { }
                            }
                            else WriteResponse(stream, 200, "{\"choices\":[{\"message\":{\"content\":\"{\\\"action\\\":\\\"done\\\"}\"}}]}");
                        }
                    }
                }));
                server.Start();
                Agent agent = null;
                try
                {
                    var settings = new AppSettings { BaseUrl = "http://127.0.0.1:" + port, Model = "test", CaptureIntervalMs = 80 };
                    agent = new Agent(settings, null);
                    Phase last = Phase.Idle;
                    agent.StateChanged += delegate(Phase phase, string text) { last = phase; };
                    Task running = agent.StartAsync("暂停恢复测试");
                    Thread.Sleep(120);
                    agent.TogglePause();
                    IsTrue(agent.IsPaused);
                    Thread.Sleep(120);
                    agent.TogglePause();
                    running.GetAwaiter().GetResult();
                    Equal(Phase.Done, last);
                }
                finally
                {
                    if (agent != null) agent.Dispose();
                    listener.Stop(); if (server.IsAlive) server.Join(1500);
                }
            });
            Test("Realtime session records request latency", delegate
            {
                var listener = new TcpListener(IPAddress.Loopback, 0); listener.Start();
                int port = ((IPEndPoint)listener.LocalEndpoint).Port;
                var server = new Thread(new ThreadStart(delegate
                {
                    using (TcpClient client = listener.AcceptTcpClient())
                    using (NetworkStream stream = client.GetStream())
                    {
                        ReadRequest(stream);
                        Thread.Sleep(120);
                        WriteResponse(stream, 200, "{\"choices\":[{\"message\":{\"content\":\"{\\\"action\\\":\\\"done\\\"}\"}}]}");
                    }
                }));
                server.Start();
                try
                {
                    var settings = new AppSettings { BaseUrl = "http://127.0.0.1:" + port, Model = "test" };
                    var session = new RealtimeSession(new ModelClient(settings));
                    var statuses = new List<string>();
                    session.StatusChanged += delegate(string status) { statuses.Add(status); };
                    Plan plan = session.DecideAsync("延迟测试", new List<string>(), 0, "", "", "", CancellationToken.None).GetAwaiter().GetResult();
                    Equal("done", plan.Action);
                    IsTrue(session.Latency.Requests == 1);
                    IsTrue(session.Latency.LastRequestMs >= 80);
                    IsTrue(session.Latency.LastFirstByteMs >= 80);
                    IsTrue(statuses.Contains("连接中")); IsTrue(statuses.Contains("分析中")); IsTrue(statuses.Contains("空闲"));
                }
                finally { listener.Stop(); if (server.IsAlive) server.Join(1000); }
            });
            Test("Realtime session reconnects after transient failure", delegate
            {
                var listener = new TcpListener(IPAddress.Loopback, 0); listener.Start();
                int port = ((IPEndPoint)listener.LocalEndpoint).Port;
                var requests = new List<string>();
                var server = new Thread(new ThreadStart(delegate
                {
                    for (int attempt = 0; attempt < 2; attempt++)
                    {
                        using (TcpClient client = listener.AcceptTcpClient())
                        using (NetworkStream stream = client.GetStream())
                        {
                            requests.Add(Encoding.UTF8.GetString(ReadRequest(stream)));
                            if (attempt == 0) WriteResponse(stream, 503, "busy");
                            else WriteResponse(stream, 200, "{\"choices\":[{\"message\":{\"content\":\"{\\\"action\\\":\\\"done\\\"}\"}}]}");
                        }
                    }
                }));
                server.Start();
                try
                {
                    var settings = new AppSettings { BaseUrl = "http://127.0.0.1:" + port, Model = "test" };
                    var session = new RealtimeSession(new ModelClient(settings));
                    var frames = new List<string> { "data:image/png;base64,AAAA", "data:image/png;base64,BBBB" };
                    Equal("done", session.DecideAsync("重连测试", frames, 0, "", "", "", CancellationToken.None).GetAwaiter().GetResult().Action);
                    Equal(1, session.Latency.Reconnects);
                    Equal(1L, session.Latency.Requests);
                    IsTrue(requests.Count == 2);
                    Equal(2, CountOccurrences(requests[0], "\"type\":\"image_url\""));
                    Equal(1, CountOccurrences(requests[1], "\"type\":\"image_url\""));
                }
                finally { listener.Stop(); if (server.IsAlive) server.Join(1000); }
            });
            Test("Realtime session interrupts active request", delegate
            {
                var listener = new TcpListener(IPAddress.Loopback, 0); listener.Start();
                int port = ((IPEndPoint)listener.LocalEndpoint).Port;
                var server = new Thread(new ThreadStart(delegate
                {
                    using (TcpClient client = listener.AcceptTcpClient())
                    using (NetworkStream stream = client.GetStream())
                    {
                        ReadRequest(stream);
                        Thread.Sleep(2500);
                    }
                }));
                server.Start();
                try
                {
                    var settings = new AppSettings { BaseUrl = "http://127.0.0.1:" + port, Model = "test" };
                    var session = new RealtimeSession(new ModelClient(settings));
                    Task<Plan> pending = session.DecideAsync("中断测试", new List<string>(), 0, "", "", "", CancellationToken.None);
                    Thread.Sleep(150); session.Interrupt();
                    Throws(delegate { pending.GetAwaiter().GetResult(); });
                    Equal(1, session.Latency.Interrupts);
                }
                finally { listener.Stop(); if (server.IsAlive) server.Join(1000); }
            });
            string deepSeekKey = Environment.GetEnvironmentVariable("DEEPSEEK_API_KEY");
            if (String.IsNullOrWhiteSpace(deepSeekKey))
                Console.WriteLine("SKIP DeepSeek real API integration (set DEEPSEEK_API_KEY to enable)");
            else
                Test("DeepSeek real API integration", delegate
                {
                    var settings = new AppSettings
                    {
                        BaseUrl = Environment.GetEnvironmentVariable("DEEPSEEK_BASE_URL") ?? "https://api.deepseek.com",
                        ApiKey = deepSeekKey,
                        Model = Environment.GetEnvironmentVariable("DEEPSEEK_MODEL") ?? "deepseek-flash",
                        Stream = false
                    };
                    using (var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30)))
                    {
                        var client = new ModelClient(settings);
                        IsTrue(client.PingAsync(timeout.Token).GetAwaiter().GetResult());
                        var image = "data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII=";
                        using (var session = new RealtimeSession(client))
                        {
                            Plan plan = session.DecideAsync("集成测试。只返回 action 为 done 的 JSON。", new List<string> { image }, 0, "", "integration-test", "", timeout.Token).GetAwaiter().GetResult();
                            Equal("done", plan.Action);
                            Equal(1L, session.Latency.Requests);
                            IsTrue(session.Latency.LastRequestMs >= 0);
                        }
                    }
                });
            if (!String.IsNullOrWhiteSpace(deepSeekKey) && String.Equals(Environment.GetEnvironmentVariable("DEEPSEEK_ASR_INTEGRATION"), "1", StringComparison.Ordinal))
                Test("DeepSeek real ASR API integration", delegate
                {
                    var settings = new AppSettings
                    {
                        BaseUrl = Environment.GetEnvironmentVariable("DEEPSEEK_BASE_URL") ?? "https://api.deepseek.com",
                        ApiKey = deepSeekKey
                    };
                    var audio = new List<AudioFrame>();
                    DateTime now = DateTime.UtcNow;
                    for (int i = 0; i < 4; i++) audio.Add(new AudioFrame(new byte[3200], now.AddMilliseconds(i * 100), i + 1));
                    using (var asr = new DeepSeekAsrClient(settings))
                    using (var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30)))
                    {
                        string text = asr.TranscribeAsync(audio, timeout.Token).GetAwaiter().GetResult();
                        IsTrue(text != null);
                    }
                });
            InteractionTests();
            RecoveryTests();
            IndependentTests();
            GlassTests();
            SmartUpgradesTests();
            ProviderTests();
            SpeechTests();
            FlexibilityTests();
            WorkflowSkillTests();
            PartialVoiceTests();
            AnnotationTests();
            PointerTests();
            ClosureTests();
            EvolutionTests();
            Console.WriteLine("通过 {0} 项，失败 {1} 项。", passed, failed);
            Environment.ExitCode = failed == 0 ? 0 : 1;
        }

        static void Test(string name, Action body)
        {
            try { body(); passed++; Console.WriteLine("PASS " + name); }
            catch (Exception error) { failed++; string at = error.StackTrace == null ? "" : error.StackTrace.Split('\n')[0].Trim(); Console.WriteLine("FAIL " + name + " :: " + error.Message + "  " + at); }
        }
        static void Equal<T>(T expected, T actual)
        {
            if (!Object.Equals(expected, actual)) throw new Exception("expected " + expected + ", got " + actual);
        }
        static void IsTrue(bool value) { if (!value) throw new Exception("expected true"); }
        static void IsFalse(bool value) { if (value) throw new Exception("expected false"); }
        static void Throws(Action body)
        {
            try { body(); } catch (Exception) { return; }
            throw new Exception("expected exception");
        }

        static byte[] ReadRequest(NetworkStream stream)
        {
            int contentLength = 0, previous = -1, current;
            var header = new StringBuilder();
            while ((current = stream.ReadByte()) >= 0)
            {
                header.Append((char)current);
                if (previous == 13 && current == 10 && header.ToString().EndsWith("\r\n\r\n", StringComparison.Ordinal)) break;
                previous = current;
            }
            foreach (string line in header.ToString().Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
                if (line.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase)) Int32.TryParse(line.Substring(15).Trim(), out contentLength);
            var body = new List<byte>();
            for (int i = 0; i < contentLength; i++)
            {
                int value = stream.ReadByte();
                if (value < 0) break;
                body.Add((byte)value);
            }
            return body.ToArray();
        }

        static void WriteResponse(NetworkStream stream, int status, string payload)
        {
            string reason = status == 200 ? "OK" : "Service Unavailable";
            string response = "HTTP/1.1 " + status + " " + reason + "\r\nContent-Type: application/json\r\nContent-Length: " + Encoding.UTF8.GetByteCount(payload) + "\r\nConnection: close\r\n\r\n" + payload;
            byte[] output = Encoding.UTF8.GetBytes(response); stream.Write(output, 0, output.Length);
        }

        static int CountOccurrences(string value, string token)
        {
            int count = 0, at = 0;
            while (value != null && token != null && token.Length > 0)
            {
                int found = value.IndexOf(token, at, StringComparison.Ordinal);
                if (found < 0) break;
                count++; at = found + token.Length;
            }
            return count;
        }

        sealed class FakeAudioSource : IAudioFrameSource
        {
            public readonly IList<AudioFrame> Frames = new List<AudioFrame>();
            public void AddPhrase(DateTime now)
            {
                for (int i = 0; i < 12; i++)
                    Frames.Add(new AudioFrame(new byte[] { 0, (byte)(i < 7 ? 4 : 0) }, now.AddMilliseconds(Frames.Count * 100), Frames.Count+1));
            }
            public IList<AudioFrame> Snapshot() { return new List<AudioFrame>(Frames); }
        }

        sealed class BlockingTranscriber : IAudioTranscriber
        {
            public bool Cancelled;
            public async Task<string> TranscribeAsync(IList<AudioFrame> frames, CancellationToken token)
            {
                try { await Task.Delay(-1, token); }
                catch (TaskCanceledException) { Cancelled = true; throw; }
                return "";
            }
            public void Dispose() { }
        }

        sealed class RecoveringTranscriber : IAudioTranscriber
        {
            readonly FakeAudioSource source;
            readonly DateTime start;
            public int Attempts;
            public RecoveringTranscriber(FakeAudioSource source, DateTime start) { this.source = source; this.start = start; }
            public Task<string> TranscribeAsync(IList<AudioFrame> frames, CancellationToken token)
            {
                Attempts++;
                if (Attempts <= 2)
                {
                    source.AddPhrase(start);
                    throw new InvalidOperationException("temporary transcription failure");
                }
                return Task.FromResult("恢复");
            }
            public void Dispose() { }
        }
    }
}
