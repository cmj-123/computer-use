using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace ComputerUse.Tests
{
    internal static partial class Runner
    {
        static void RecoveryTests()
        {
            Test("An old ASR result cannot replace a newer spoken command", delegate {
                var source = new TestRing();
                var transcriber = new LateResult();
                using (var stream = new ContinuousAsrStream(transcriber,source))
                {
                    string received = "";
                    stream.Transcript += text => received += text;
                    source.Phrase();
                    stream.Start();
                    IsTrue(SpinWait.SpinUntil(() => transcriber.Calls == 1,1200));
                    source.Phrase();
                    IsTrue(SpinWait.SpinUntil(() => received != "",1800));
                    Equal(2,transcriber.Calls);
                    Equal("继续",received);
                }
            });
            Test("Pause signal wakes multiple waiters and cancels independently", delegate {
                var gate = new ExecutionGate();
                gate.Takeover();
                using (var cts = new CancellationTokenSource())
                {
                    var first = gate.WaitAsync(cts.Token);
                    var second = gate.WaitAsync(CancellationToken.None);
                    cts.Cancel();
                    IsTrue(SpinWait.SpinUntil(() => first.IsCanceled,500));
                    IsFalse(second.IsCompleted);
                    gate.TogglePause();
                    IsTrue(second.Wait(500));
                }
            });
            Test("Blank SSE recovers once with latest frame and non-stream JSON", delegate {
                Recovery("data: {\"choices\":[{\"delta\":{\"content\":\"  \"},\"finish_reason\":\"stop\"}]}\n\ndata: [DONE]\n\n", true);
            });
            Test("A prose-only reply is retried without interpreting text as an action",delegate {
                Recovery("data: {\"choices\":[{\"delta\":{\"content\":\"我会点击按钮。\"},\"finish_reason\":\"stop\"}]}\n\ndata: [DONE]\n\n", true);
                var invalid = new ActionReply();
                invalid.Append(@"{""choices"":[{""message"":{""content"":""do this {\""action\"":\""done\""}""}}]}",false);
                Throws(delegate { invalid.Finish(); });
            });
            Test("Truncated answer is never executed, even if it looks complete", delegate {
                Recovery("data: {\"choices\":[{\"delta\":{\"content\":\"{\\\"action\\\":\\\"click\\\",\\\"x\\\":1,\\\"y\\\":1}\"},\"finish_reason\":\"length\"}]}\n\n", true);
            });
            Test("SSE parsing cannot silently splice a broken action", delegate {
                Recovery("data: {\"choices\":[{\"delta\":{\"content\":\"{\\\"action\\\":\\\"\"}}]}\n\ndata: malformed\n\ndata: {\"choices\":[{\"delta\":{\"content\":\"clear\\\"}\"}}]}\n\ndata: [DONE]\n\n", true);
            });
            Test("Interrupted transport never accepts a partial stream", delegate {
                Recovery("data: {\"choices\":[{\"delta\":{\"content\":\"{\\\"action\\\":\\\"clear\\\"}\"}}]}\n\n", true);
            });
            Test("JSON instead of SSE, reasoning is ignored", delegate {
                Recovery(@"{""choices"":[{""message"":{""reasoning_content"":""ignore"",""content"":""{\""action\"":\""done\""}""}}]}", false);
            });
            Test("Interrupted reasoning, duplicate actions and refusal fail closed", delegate {
                var empty = new ActionReply();
                empty.Append(@"{""choices"":[{""delta"":{""reasoning_content"":""{\""action\"":\""done\""}""}}]}",true);
                Throws(delegate { empty.Finish(); });
                Throws(delegate { new ActionReply().Append(@"{""choices"":[{},{}]}",false); });
                Throws(delegate { new ActionReply().Append(@"{""choices"":[{""message"":{""refusal"":""no""}}]}",false); });
                Throws(delegate { new ActionReply().Append(@"{""choices"":[{""finish_reason"":""content_filter""}]}",false); });
            });
            Test("Split SSE content produces a single action",delegate {
                var answer = new ActionReply();
                answer.Append("{\"choices\":[{\"delta\":{\"content\":\"{\\\"action\\\":\"}}]}",true);
                answer.Append("{\"choices\":[{\"delta\":{\"content\":\"\\\"done\\\"}\"},\"finish_reason\":\"stop\"}]}",true);
                answer.Append("{\"choices\":[]}",true);
                Equal("done",answer.Finish().Action);
            });
            Test("500ms comma stays within a long command, no overlapping ASR", delegate {
                var source = new FakeAudioSource();
                var segments = new SpeechSegments();
                int starts = 0;
                segments.Started += delegate { starts++; };
                AddFrames(source,20,false);
                IsTrue(segments.Next(source.Frames) == null);
                AddFrames(source,24,true);
                AddFrames(source,5,false);
                IsTrue(segments.Next(source.Frames) == null);
                AddFrames(source,14,true);
                AddFrames(source,7,false);
                Equal(51,segments.Next(source.Frames).Count);
                IsTrue(segments.Next(source.Frames) == null);
                Equal(1,starts);
                AddFrames(source,3,true);
                AddFrames(source,5,false);
                Equal(8,segments.Next(source.Frames).Count);
                Equal(2,starts);
            });
            Test("Silence, single pop, buffer gap and overlong speech never dispatch fragments",delegate {
                var source = new FakeAudioSource();
                var segments = new SpeechSegments();
                int dropped = 0;
                segments.Dropped += delegate { dropped++; };
                AddFrames(source,1,true);
                AddFrames(source,8,false);
                AddFrames(source,160,true);
                AddFrames(source,8,false);
                IsTrue(segments.Next(source.Frames) == null);
                AddFrames(source,9,true);
                source.Frames.RemoveAt(source.Frames.Count-4);
                IsTrue(segments.Next(source.Frames) == null);
                Equal(2,dropped);
            });
            Test("Slow physical movement accumulates, synthetic motion is ignored", delegate {
                var detector = new MouseTakeoverDetector();
                var now = DateTime.UtcNow;
                for (int i = 0; i < 6; i++)
                {
                    IsFalse(detector.Observe(false,false,i,0,now.AddMilliseconds(i*10)));
                    IsFalse(detector.Observe(true,false,700,700,now.AddMilliseconds(i*10+1)));
                }
                IsTrue(detector.Observe(false,false,6,0,now.AddMilliseconds(60)));
            });
        }

        sealed class TestRing : IAudioFrameSource
        {
            readonly AudioRingBuffer ring = new AudioRingBuffer(32);
            public IList<AudioFrame> Snapshot() { return ring.Snapshot(); }
            public void Phrase()
            {
                for (int i = 0; i < 10; i++) ring.Add(new byte[] { 0,(byte)(i < 4 ? 4 : 0) });
            }
        }

        sealed class LateResult : IAudioTranscriber
        {
            public int Calls;
            public async Task<string> TranscribeAsync(IList<AudioFrame> frames, CancellationToken token)
            {
                if (Interlocked.Increment(ref Calls) > 1) return "继续";
                try { await Task.Delay(2000, token); }
                catch (OperationCanceledException) { }
                return "过期";
            }
            public void Dispose() { }
        }

        static void AddFrames(FakeAudioSource source, int count, bool voiced)
        {
            for (int i = 0; i < count; i++)
                source.Frames.Add(new AudioFrame(new byte[] {0,(byte)(voiced ? 3 : 0)},DateTime.UtcNow,source.Frames.Count+1));
        }

        static void Recovery(string first, bool retry)
        {
            var listener = new TcpListener(IPAddress.Loopback,0);
            listener.Start();
            var requests = new List<string>();
            var server = Task.Run(delegate {
                for (int i = 0; i < (retry ? 2 : 1); i++)
                using (var tcp = listener.AcceptTcpClient())
                using (var stream = tcp.GetStream())
                {
                    requests.Add(Encoding.UTF8.GetString(ReadRequest(stream)));
                    if (i == 0 && retry)
                    {
                        var data = Encoding.UTF8.GetBytes("HTTP/1.1 200 OK\r\nContent-Type: text/event-stream\r\nConnection: close\r\nContent-Length: " +
                            Encoding.UTF8.GetByteCount(first) + "\r\n\r\n" + first);
                        stream.Write(data,0,data.Length);
                    }
                    else WriteResponse(stream,200,i == 0 ? first : "{\"choices\":[{\"message\":{\"content\":\"{\\\"action\\\":\\\"done\\\"}\"}}]}");
                }
            });
            try
            {
                using (var session = new RealtimeSession(new ModelClient(LocalSettings(listener,true))))
                using (var timeout = new CancellationTokenSource(4000))
                {
                    var plan = session.DecideAsync("test",new [] {"older","newest","newest"},0,"","","",timeout.Token).GetAwaiter().GetResult();
                    Equal("done",plan.Action);
                    IsTrue(server.Wait(1000));
                    Equal(2,CountOccurrences(requests[0],"\"type\":\"image_url\""));
                    IsTrue(requests[0].Contains("\"stream\":true"));
                    IsFalse(requests[0].Contains("\"thinking\""));
                    if (retry)
                    {
                        Equal(1,CountOccurrences(requests[1],"\"type\":\"image_url\""));
                        IsTrue(requests[1].Contains("newest") && !requests[1].Contains("older"));
                        IsTrue(requests[1].Contains("\"stream\":false"));
                    }
                }
            }
            finally { listener.Stop(); }
        }
    }
}
