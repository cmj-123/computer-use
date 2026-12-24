using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace ComputerUse
{
    internal sealed class RealtimeLatency
    {
        public long LastRequestMs;
        public long LastFirstByteMs;
        public int Reconnects;
        public int Interrupts;
        public long Requests;
    }

    // A transport-neutral real-time session. It keeps one active model request,
    // cancels it on user takeover, retries transient failures, and exposes
    // latency counters for the UI and tests. DeepSeek currently uses the
    // image-capable Chat Completions transport behind this session.
    internal sealed class RealtimeSession : IDisposable
    {
        readonly ModelClient model;
        readonly object gate = new object();
        CancellationTokenSource active;
        bool connected;
        bool disposed;
        readonly RealtimeLatency latency = new RealtimeLatency();
        public event Action<string> StatusChanged;

        public RealtimeSession(ModelClient model) { this.model = model; this.model.ResponseHeaders += OnResponseHeaders; }
        public RealtimeLatency Latency { get { lock (gate) return new RealtimeLatency { LastRequestMs = latency.LastRequestMs, LastFirstByteMs = latency.LastFirstByteMs, Reconnects = latency.Reconnects, Interrupts = latency.Interrupts, Requests = latency.Requests }; } }
        public bool IsConnected { get { lock (gate) return connected; } }

        public Task<Plan> DecideAsync(string task, IList<string> frames, int audioFrameCount, string ocr, string title, string previous, CancellationToken token)
        {
            var media = new RealtimeMediaWindow(new List<ScreenFrame>(), new List<AudioFrame>(), "", DateTime.UtcNow);
            foreach (string frame in frames ?? new List<string>()) if (!String.IsNullOrEmpty(frame)) media.ScreenDataUrls.Add(frame);
            return DecideAsync(task, media, ocr + "\n本地连续音频帧：" + audioFrameCount, title, previous, token);
        }

        public async Task<Plan> DecideAsync(string task, RealtimeMediaWindow media, string ocr, string title, string previous, CancellationToken token, bool reason=false, string stateContext = null)
        {
            CancellationTokenSource local;
            lock (gate)
            {
                if (active != null) throw new UserError("实时会话已有请求在运行。");
                local = CancellationTokenSource.CreateLinkedTokenSource(token);
                active = local; connected = true; latency.Requests++;
                latency.LastRequestMs = latency.LastFirstByteMs = 0;
            }
            Status("连接中");
            Stopwatch timer = Stopwatch.StartNew();
            bool recover = false;
            try
            {
                for (int attempt = 0; attempt < 2; attempt++)
                {
                    local.Token.ThrowIfCancellationRequested();
                    bool retry = false;
                    try
                    {
                        Status(reason ? "推理中" : "分析中");
                        var images = new List<string>();
                        if (media != null && media.ScreenDataUrls != null)
                        {
                            int first = attempt == 0 ? 0 : Math.Max(0, media.ScreenDataUrls.Count - 1);
                            for (int index = first; index < media.ScreenDataUrls.Count; index++)
                            {
                                string image = media.ScreenDataUrls[index];
                                if (!String.IsNullOrEmpty(image) && (images.Count == 0 || images[images.Count-1] != image)) images.Add(image);
                            }
                        }
                        string mediaText = media == null ? "" : media.DescribeAudio();
                        Plan plan = await model.RequestAsync(task, images, mediaText + "\n" + ocr, title, previous, recover,
                            local.Token,media != null && media.HasPinnedOffice,reason && !recover, stateContext);
                        local.Token.ThrowIfCancellationRequested();
                        lock (gate) latency.LastRequestMs = timer.ElapsedMilliseconds;
                        return plan;
                    }
                    catch (IncompleteReply)
                    {
                        local.Token.ThrowIfCancellationRequested();
                        if (attempt != 0) throw;
                        recover = true;
                        Status("重新分析中");
                    }
                    catch (TransientModelError error)
                    {
                        if (attempt != 0) throw error;
                        Reconnect();
                        Status("重连中");
                        retry = true;
                    }
                    catch (HttpRequestException error)
                    {
                        if (attempt != 0) throw error;
                        Reconnect();
                        Status("重连中");
                        retry = true;
                    }
                    catch (Exception) { local.Token.ThrowIfCancellationRequested(); throw; }
                    if (retry) await Task.Delay(100, local.Token);
                }
                throw new UserError("实时模型会话重试失败。");
            }
            finally
            {
                lock (gate)
                {
                    if (Object.ReferenceEquals(active, local)) active = null;
                    connected = false;
                }
                Status("空闲");
                local.Dispose();
            }
        }

        public void Interrupt()
        {
            CancellationTokenSource current;
            lock (gate)
            {
                latency.Interrupts++;
                current = active;
            }
            if (current != null)
            {
                try { current.Cancel(); } catch (ObjectDisposedException) { return; }
                Status("已中断");
            }
        }

        public void Reconnect()
        {
            lock (gate)
            {
                latency.Reconnects++;
                connected = true;
            }
        }

        public void Dispose()
        {
            Interrupt();
            lock (gate)
            {
                if (disposed) return;
                disposed = true;
                model.ResponseHeaders -= OnResponseHeaders;
            }
            model.Dispose();
        }

        void OnResponseHeaders(long milliseconds)
        {
            lock (gate) latency.LastFirstByteMs = milliseconds;
            Status("已连接");
        }

        void Status(string text)
        {
            var handler = StatusChanged;
            if (handler != null) handler(text);
        }
    }
}
