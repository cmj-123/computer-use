using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace ComputerUse
{
    internal sealed class ContinuousAsrStream : IDisposable
    {
        readonly IAudioTranscriber transcriber;
        readonly IAudioFrameSource microphone;
        readonly object gate = new object();
        CancellationTokenSource stop;
        Task worker;

        public event Action<string> Transcript;
        public event Action<string> StatusChanged;
        public bool IsRunning { get { lock (gate) return worker != null && !worker.IsCompleted; } }

        public ContinuousAsrStream(IAudioTranscriber transcriber, IAudioFrameSource microphone)
        {
            this.transcriber = transcriber;
            this.microphone = microphone;
        }

        public void Start()
        {
            lock (gate)
            {
                if (worker != null) return;
                stop = new CancellationTokenSource();
                var token = stop.Token;
                worker = Task.Run(() => LoopAsync(token));
            }
            Status("监听中");
        }

        async Task LoopAsync(CancellationToken token)
        {
            // Observe speech even while the network is busy. A new utterance
            // supersedes an unfinished upload, never an already delivered command.
            var segments = new SpeechSegments();
            CancellationTokenSource upload = null;
            Task<string> request = null;
            IList<AudioFrame> queued = null;
            Action supersede = delegate {
                queued = null;
                if (upload != null) upload.Cancel();
            };
            segments.Started += delegate { supersede(); Status("正在听"); };
            segments.Dropped += delegate { supersede(); Status("错误：语音过长或不连续，请重新说一次"); };
            try
            {
                while (!token.IsCancellationRequested)
                {
                    var frames = segments.Next(microphone == null ? null : microphone.Snapshot());
                    if (frames != null) queued = frames;
                    if (request != null && request.IsCompleted)
                    {
                        string text = "", error = "";
                        try { text = await request; }
                        catch (OperationCanceledException) { error = "识别超时，请再说一次"; }
                        catch (Exception e) { error = e.Message; }
                        token.ThrowIfCancellationRequested();
                        if (!upload.IsCancellationRequested)
                        {
                            var handler = Transcript;
                            if (handler != null && !String.IsNullOrWhiteSpace(text)) handler(text.Trim());
                            Status(error.Length > 0 ? "错误：" + error : "监听中");
                        }
                        upload.Dispose();
                        upload = null;
                        request = null;
                    }
                    if (request == null && queued != null)
                    {
                        token.ThrowIfCancellationRequested();
                        Status("识别中");
                        upload = CancellationTokenSource.CreateLinkedTokenSource(token);
                        request = TranscribeWithRetryAsync(queued, upload.Token);
                        queued = null;
                    }
                    await Task.Delay(40, token);
                }
            }
            catch (OperationCanceledException) { }
            catch (Exception error) { Status("错误：" + error.Message); }
            // C# 5 cannot await in a finally block. Observe the outstanding
            // request before allowing Dispose to release the transcriber.
            if (upload != null)
            {
                upload.Cancel();
                if (request != null)
                {
                    try { await request.ConfigureAwait(false); }
                    catch (Exception) { /* Discard late replies after stop. */ }
                }
                upload.Dispose();
            }
            lock (gate)
            {
                worker = null;
                if (stop != null) { stop.Dispose(); stop = null; }
            }
        }

        async Task<string> TranscribeWithRetryAsync(IList<AudioFrame> frames, CancellationToken token)
        {
            bool retry = false;
            try { return await transcriber.TranscribeAsync(frames, token); }
            catch (TransientModelError) { retry = true; }
            if (retry) await Task.Delay(200, token);
            return await transcriber.TranscribeAsync(frames, token);
        }

        public void Stop()
        {
            CancellationTokenSource source;
            lock (gate) source = stop;
            if (source != null) try { source.Cancel(); } catch (ObjectDisposedException) { }
            if (source != null) Status("已中断");
        }

        public void Dispose()
        {
            Stop();
            Task current;
            lock (gate) current = worker;
            if (current != null && !current.IsCompleted) current.ContinueWith(t => transcriber.Dispose(), TaskScheduler.Default);
            else transcriber.Dispose();
        }

        void Status(string text)
        {
            var handler = StatusChanged;
            if (handler != null) handler(text);
        }
    }
}
