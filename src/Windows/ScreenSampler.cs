using System;
using System.Collections.Generic;
using System.Drawing;
using System.Threading;
using System.Threading.Tasks;

namespace ComputerUse
{
    internal sealed class ScreenFrame
    {
        public readonly string DataUrl;
        public readonly string ForegroundTitle;
        public readonly Rectangle Area;
        public readonly DateTime CapturedAt;
        public readonly long Sequence;

        public ScreenFrame(string dataUrl, string foregroundTitle, Rectangle area, DateTime capturedAt)
            : this(dataUrl, foregroundTitle, area, capturedAt, 0) { }

        public ScreenFrame(string dataUrl, string foregroundTitle, Rectangle area, DateTime capturedAt, long sequence)
        {
            DataUrl = dataUrl;
            ForegroundTitle = foregroundTitle;
            Area = area;
            CapturedAt = capturedAt;
            Sequence = sequence;
        }
    }

    internal sealed class ScreenSampler : IDisposable
    {
        readonly AppSettings settings;
        readonly object gate = new object();
        readonly List<ScreenFrame> frames = new List<ScreenFrame>();
        long sequence;
        CancellationTokenSource stop;
        Task worker;

        public ScreenSampler(AppSettings settings) { this.settings = settings; }

        public void Start()
        {
            if (worker != null) return;
            var source = new CancellationTokenSource();
            stop = source;
            worker = Task.Run(delegate { Loop(source.Token); });
        }

        public IList<ScreenFrame> Snapshot()
        {
            lock (gate) return new List<ScreenFrame>(frames);
        }

        void Loop(CancellationToken token)
        {
            while (!token.IsCancellationRequested)
            {
                try
                {
                    using (ScreenObservation shot = Screen.Capture(settings))
                    {
                        var frame = new ScreenFrame(shot.DataUrl, shot.ForegroundTitle, shot.Area, DateTime.UtcNow, ++sequence);
                        lock (gate)
                        {
                            frames.Add(frame);
                            while (frames.Count > 2) frames.RemoveAt(0);
                        }
                    }
                }
                catch { }
                try { Task.Delay(Math.Max(80, settings.CaptureIntervalMs), token).Wait(); }
                catch { return; }
            }
        }

        public void Dispose()
        {
            var source = stop;
            stop = null;
            if (source != null) source.Cancel();
            if (worker != null && !worker.IsCompleted)
            {
                try { worker.Wait(500); } catch { }
            }
            worker = null;
            if (source != null) source.Dispose();
        }
    }
}
