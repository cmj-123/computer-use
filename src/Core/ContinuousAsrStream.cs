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
        long lastSequence;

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
                worker = LoopAsync(stop.Token);
            }
            Status("监听中");
        }

        async Task LoopAsync(CancellationToken token)
        {
            int consecutiveErrors = 0;
            try
            {
                while (!token.IsCancellationRequested)
                {
                    IList<AudioFrame> frames = microphone == null ? null : microphone.Snapshot();
                    if (frames != null && frames.Count >= 4)
                    {
                        long newest = frames[frames.Count - 1].Sequence;
                        if (newest - lastSequence >= 8)
                        {
                            lastSequence = newest;
                            Status("识别中");
                            string text = "";
                            Exception failure = null;
                            try
                            {
                                text = await TranscribeWithRetryAsync(frames, token);
                                consecutiveErrors = 0;
                            }
                            catch (OperationCanceledException) { throw; }
                            catch (Exception error) { failure = error; }

                            if (failure != null)
                            {
                                consecutiveErrors++;
                                Status(consecutiveErrors >= 3 ? "错误：" + failure.Message : "重试中");
                                int delay = consecutiveErrors >= 3 ? 1000 : 300;
                                await Task.Delay(delay, token);
                                continue;
                            }

                            if (!String.IsNullOrWhiteSpace(text))
                            {
                                var handler = Transcript;
                                if (handler != null) handler(text.Trim());
                            }
                            Status("监听中");
                        }
                    }
                    await Task.Delay(250, token);
                }
            }
            catch (OperationCanceledException) { Status("已中断"); }
            catch (Exception error) { Status("错误：" + error.Message); }
            finally
            {
                lock (gate)
                {
                    worker = null;
                    if (stop != null) { stop.Dispose(); stop = null; }
                }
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
            if (source != null) source.Cancel();
            Status("已中断");
        }

        public void Dispose()
        {
            Stop();
            Task current;
            lock (gate) current = worker;
            if (current != null && !current.IsCompleted) try { current.Wait(700); } catch { }
            transcriber.Dispose();
        }

        void Status(string text)
        {
            var handler = StatusChanged;
            if (handler != null) handler(text);
        }
    }
}
