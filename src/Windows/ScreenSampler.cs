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
        public readonly IntPtr Foreground;
        public readonly IntPtr Focus;
        public WindowSurface[] Surfaces { get; internal set; }
        public SceneMap Scene { get; internal set; }

        public bool ChangedSince(ScreenFrame other)
        {
            if (other == null || Area != other.Area) return true;
            return Scene == null || other.Scene == null ? DataUrl != other.DataUrl : Scene.Changed(other.Scene);
        }

        public ScreenFrame(string dataUrl, string foregroundTitle, Rectangle area, DateTime capturedAt)
            : this(dataUrl, foregroundTitle, area, capturedAt, 0) { }

        public ScreenFrame(string dataUrl, string foregroundTitle, Rectangle area, DateTime capturedAt, long sequence, IntPtr foreground = default(IntPtr))
        {
            DataUrl = dataUrl;
            ForegroundTitle = foregroundTitle;
            Area = area;
            CapturedAt = capturedAt;
            Sequence = sequence;
            Foreground = foreground;
            Focus = foreground == IntPtr.Zero ? IntPtr.Zero : ControlHints.Focus(foreground);
        }
    }

    internal sealed class ScreenSampler : IDisposable
    {
        readonly AppSettings settings;
        readonly IScreenSource view;
        readonly ExecutionGate execution;
        readonly object gate = new object();
        readonly List<ScreenFrame> frames = new List<ScreenFrame>();
        readonly AutoResetEvent demand = new AutoResetEvent(false);
        bool unavailable;
        long sequence;
        CancellationTokenSource stop;
        Task worker;

        public ScreenSampler(AppSettings settings, IScreenSource view = null, ExecutionGate execution = null)
        {
            this.settings = settings;
            this.view = view ?? new DesktopSource(settings);
            this.execution = execution;
        }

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

        internal bool Unavailable { get { lock (gate) return unavailable; } }
        internal ScreenFrame Latest { get { lock (gate) return frames.Count == 0 ? null : frames[frames.Count-1]; } }

        public async Task<IList<ScreenFrame>> FreshAsync(DateTime after, DateTime sessionStart, CancellationToken token)
        {
            var timer = System.Diagnostics.Stopwatch.StartNew();
            bool requested = false;
            while (true)
            {
                token.ThrowIfCancellationRequested();
                if (execution != null && execution.IsPaused) throw new OperationCanceledException();
                lock (gate)
                {
                    if (unavailable) throw new FrameUnavailable();
                    if (frames.Count > 0 && frames[frames.Count - 1].CapturedAt > after)
                        return frames.FindAll(frame => frame.CapturedAt > sessionStart);
                    if (!requested && sequence > 0) { demand.Set(); requested = true; }
                }
                if (timer.ElapsedMilliseconds > 5000)
                {
                    if (view is IIsolatedSource) throw new FrameUnavailable();
                    if (view.Area.IsEmpty) throw new UserError("采集区域不可用。");
                    throw new UserError("无法获取新的屏幕画面。");
                }
                await Task.Delay(12, token);
            }
        }

        void Loop(CancellationToken token)
        {
            var source = view as IStreamingSource;
            var encoder = new FrameEncoder();
            var signals = new WaitHandle[] { token.WaitHandle, demand };
            while (!token.IsCancellationRequested)
            {
                try
                {
                    if (execution != null) execution.WaitBlocking(token);
                    token.ThrowIfCancellationRequested();
                    var start = DateTime.UtcNow;
                    using (ScreenObservation shot = source == null ? view.Capture() : source.Capture(encoder))
                    {
                        var frame = new ScreenFrame(shot.DataUrl, shot.ForegroundTitle, shot.Area, start, ++sequence, shot.Foreground);
                        frame.Surfaces = shot.Surfaces;
                        frame.Scene = shot.Scene;
                        lock (gate)
                        {
                            unavailable = false;
                            if (frames.Count > 0 && frames[frames.Count-1].Area != shot.Area) frames.Clear();
                            frames.Add(frame);
                            while (frames.Count > 2) frames.RemoveAt(0);
                        }
                    }
                }
                catch (OperationCanceledException) { return; }
                catch (FrameUnavailable) { encoder.Reset(); lock (gate) { frames.Clear(); unavailable = true; } }
                catch (Exception) { encoder.Reset(); if (view is IIsolatedSource) lock (gate) { frames.Clear(); unavailable = true; } }
                if (WaitHandle.WaitAny(signals,Unavailable ? 350 : Math.Max(80,settings.CaptureIntervalMs)) == 0) return;
            }
        }

        public void Dispose()
        {
            var source = stop;
            stop = null;
            if (source != null) source.Cancel();
            // A slow window provider may still be rendering. Do not block
            // the input dispatcher (especially Esc) waiting for PrintWindow.
            if (worker != null)
                worker.ContinueWith(delegate(Task ignored) { demand.Dispose(); source.Dispose(); }, TaskScheduler.Default);
            else if (source != null) { demand.Dispose(); source.Dispose(); }
            worker = null;
        }
    }
}
