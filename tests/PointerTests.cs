using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using Drawing = System.Drawing;
using Pixel = System.Drawing.Point;

namespace ComputerUse.Tests
{
    internal static partial class Runner
    {
        static void PointerTests()
        {
            Test("Black mouse launch point, curved path and duration are bounded", delegate
            {
                var home = new Drawing.Rectangle(800, 10, 680, 208);
                // Below the island: leaves from the lower edge near the target side.
                var below = VirtualPointer.LaunchPoint(home, new Pixel(1000, 900));
                Equal(home.Bottom + 10, below.Y);
                IsTrue(below.X >= home.Left && below.X <= home.Right);
                IsFalse(home.Contains(below));
                // To the right: leaves from the right edge.
                var right = VirtualPointer.LaunchPoint(home, new Pixel(2400, 100));
                Equal(home.Right + 10, right.X);
                IsTrue(right.Y >= home.Top && right.Y <= home.Bottom);
                // Target hidden behind the island: slips out under it.
                var hidden = VirtualPointer.LaunchPoint(home, new Pixel(1000, 100));
                Equal(home.Bottom + 10, hidden.Y);
                IsFalse(home.Contains(hidden));
                // A target right next to the island still starts away from it.
                var near = new Pixel(home.Left + 60, home.Bottom + 6);
                var aside = VirtualPointer.LaunchPoint(home, near);
                IsTrue(Math.Abs(aside.X - near.X) + Math.Abs(aside.Y - near.Y) >= 14);

                var from = new Pixel(1100, 230);
                var target = new Pixel(1600, 950);
                Equal(from, VirtualPointer.PathPoint(from, target, 0, true));
                Equal(target, VirtualPointer.PathPoint(from, target, 1, true));
                double length = Math.Sqrt(Math.Pow(target.X - from.X, 2) + Math.Pow(target.Y - from.Y, 2));
                var mid = VirtualPointer.PathPoint(from, target, 0.5, true);
                double off = Math.Abs((target.X - from.X) * (mid.Y - from.Y) - (target.Y - from.Y) * (mid.X - from.X)) / length;
                IsTrue(off > 5 && off < 90);
                var hop = VirtualPointer.PathPoint(from, target, 0.5, false);
                double hopOff = Math.Abs((target.X - from.X) * (hop.Y - from.Y) - (target.Y - from.Y) * (hop.X - from.X)) / length;
                IsTrue(hopOff > 1 && hopOff < 30);

                Equal(0.0, VirtualPointer.Ease(0));
                Equal(0.5, VirtualPointer.Ease(0.5));
                Equal(1.0, VirtualPointer.Ease(1));
                Equal(220.0, VirtualPointer.MoveDuration(0));
                IsTrue(VirtualPointer.MoveDuration(1000) > VirtualPointer.MoveDuration(200));
                Equal(720.0, VirtualPointer.MoveDuration(5000));
            });

            Test("Black mouse runs out from the island and glides along its trail", delegate
            {
                IsTrue(SystemParameters.ClientAreaAnimation);
                var work = System.Windows.Forms.Screen.PrimaryScreen.WorkingArea;
                int cw = Math.Max(160, work.Width / 5), ch = Math.Max(72, work.Height / 9);
                var home = new Drawing.Rectangle(work.Left + (work.Width - cw) / 2, work.Top + 10, cw, ch);
                var pointer = new VirtualPointer { Home = delegate { return home; } };
                try
                {
                    var target = new Pixel(work.Left + work.Width / 2 + Math.Min(work.Width / 4, 420),
                        work.Top + Math.Min(work.Height - 100, Math.Max(360, work.Height / 2)));
                    var samples = new List<Pixel>();
                    var visit = VisitPumped(pointer, target, true, false, samples, null);
                    visit.GetAwaiter().GetResult();
                    Equal(target, pointer.Position);
                    Equal(1, pointer.Visits);
                    Equal(1, pointer.Presses);
                    IsTrue(pointer.IsVisible);
                    IsFalse(pointer.Holding);
                    Equal("", pointer.Caption);
                    IsTrue(samples.Count >= 4);
                    // First sample sits right next to the island, last one is the target.
                    IsTrue(samples[0].X >= home.Left - 24 && samples[0].X <= home.Right + 24 &&
                        samples[0].Y >= home.Top - 24 && samples[0].Y <= home.Bottom + 24);
                    Equal(target, samples[samples.Count - 1]);
                    int middle = 0;
                    double total = Math.Sqrt(Math.Pow(target.X - samples[0].X, 2) + Math.Pow(target.Y - samples[0].Y, 2));
                    double jump = 0;
                    for (int i = 1; i < samples.Count; i++)
                    {
                        if (i < samples.Count - 1 && samples[i] != samples[0] && samples[i] != target) middle++;
                        double step = Math.Sqrt(Math.Pow(samples[i].X - samples[i - 1].X, 2) + Math.Pow(samples[i].Y - samples[i - 1].Y, 2));
                        if (step > jump) jump = step;
                    }
                    IsTrue(middle >= 2);
                    // No single frame jumps most of the way: it glides instead of teleporting.
                    IsTrue(jump < total * 0.6);
                    IsTrue(pointer.TrailPoints >= 3);
                    IsTrue(pointer.TrailVisible);
                    for (int wait = 0; wait < 20 && pointer.TrailVisible; wait++) PumpFor(100);
                    IsFalse(pointer.TrailVisible);

                    // A later hop starts from where the mouse currently rests.
                    var second = new Pixel(target.X - Math.Min(260, work.Width / 5), target.Y - Math.Min(120, work.Height / 8));
                    var hops = new List<Pixel>();
                    var hop = VisitPumped(pointer, second, false, false, hops, null);
                    hop.GetAwaiter().GetResult();
                    Equal(second, pointer.Position);
                    Equal(2, pointer.Visits);
                    Equal(1, pointer.Presses);
                    IsTrue(hops.Count >= 3);
                    IsTrue(Math.Abs(hops[0].X - target.X) + Math.Abs(hops[0].Y - target.Y) < 80);
                }
                finally { pointer.Close(); }
            });

            Test("Drag holds the black mouse down from start to end point", delegate
            {
                IsTrue(SystemParameters.ClientAreaAnimation);
                var work = System.Windows.Forms.Screen.PrimaryScreen.WorkingArea;
                int cw = Math.Max(160, work.Width / 5), ch = Math.Max(72, work.Height / 9);
                var home = new Drawing.Rectangle(work.Left + (work.Width - cw) / 2, work.Top + 10, cw, ch);
                var pointer = new VirtualPointer { Home = delegate { return home; } };
                try
                {
                    var start = new Pixel(work.Left + work.Width / 2 + 150, work.Top + work.Height / 2);
                    var end = new Pixel(start.X + 240, start.Y + 110);
                    var samples = new List<Pixel>();
                    var first = VisitPumped(pointer, start, true, true, samples, null);
                    first.GetAwaiter().GetResult();
                    IsTrue(pointer.Holding);
                    IsTrue(pointer.IsVisible);
                    Equal(start, pointer.Position);
                    Equal(1, pointer.Presses);
                    var second = VisitPumped(pointer, end, false, true, samples, null);
                    second.GetAwaiter().GetResult();
                    IsTrue(pointer.Holding);
                    Equal(end, pointer.Position);
                    Equal(1, pointer.Presses);
                    Equal(2, pointer.Visits);
                    int middle = 0;
                    for (int i = 1; i < samples.Count - 1; i++)
                        if (samples[i] != start && samples[i] != end) middle++;
                    IsTrue(middle >= 3);
                    pointer.Describe("已拖放副本");
                    Equal("已拖放副本", pointer.Caption);
                    pointer.Release();
                    IsFalse(pointer.Holding);
                    pointer.Dismiss();
                    IsFalse(pointer.IsVisible);
                    Equal("", pointer.Caption);
                    IsFalse(pointer.TrailVisible);
                }
                finally { pointer.Close(); }
            });

            Test("Dismiss interrupts the glide midway and the next visit restarts from the island", delegate
            {
                IsTrue(SystemParameters.ClientAreaAnimation);
                var work = System.Windows.Forms.Screen.PrimaryScreen.WorkingArea;
                int cw = Math.Max(160, work.Width / 5), ch = Math.Max(72, work.Height / 9);
                var home = new Drawing.Rectangle(work.Left + (work.Width - cw) / 2, work.Top + 10, cw, ch);
                var pointer = new VirtualPointer { Home = delegate { return home; } };
                try
                {
                    var target = new Pixel(work.Left + work.Width / 2 + Math.Min(work.Width / 4, 420),
                        work.Top + Math.Min(work.Height - 100, Math.Max(360, work.Height / 2)));
                    var samples = new List<Pixel>();
                    int dismissed = 0;
                    Func<bool> stop = delegate
                    {
                        if (samples.Count >= 3 && dismissed == 0) { dismissed = 1; pointer.Dismiss(); return true; }
                        return false;
                    };
                    var visit = VisitPumped(pointer, target, true, false, samples, stop);
                    bool cancelled = false;
                    try { visit.GetAwaiter().GetResult(); }
                    catch (OperationCanceledException) { cancelled = true; }
                    IsTrue(cancelled);
                    Equal(1, dismissed);
                    IsFalse(pointer.IsVisible);
                    IsFalse(pointer.TrailVisible);
                    Equal(0, pointer.Visits);
                    Equal(0, pointer.Presses);
                    IsTrue(pointer.Position != target);
                    double moved = Math.Sqrt(Math.Pow(pointer.Position.X - samples[0].X, 2) + Math.Pow(pointer.Position.Y - samples[0].Y, 2));
                    double total = Math.Sqrt(Math.Pow(target.X - samples[0].X, 2) + Math.Pow(target.Y - samples[0].Y, 2));
                    IsTrue(moved < total * 0.5);

                    // After a takeover/pause dismissed it, a new visit runs out from the island again.
                    var again = new List<Pixel>();
                    var next = VisitPumped(pointer, target, false, false, again, null);
                    next.GetAwaiter().GetResult();
                    Equal(target, pointer.Position);
                    Equal(1, pointer.Visits);
                    IsTrue(again[0].X >= home.Left - 24 && again[0].X <= home.Right + 24 &&
                        again[0].Y >= home.Top - 24 && again[0].Y <= home.Bottom + 24);
                }
                finally { pointer.Close(); }
            });

            Test("Black mouse stays click-through and never moves the system cursor", delegate
            {
                IsTrue(SystemParameters.ClientAreaAnimation);
                var work = System.Windows.Forms.Screen.PrimaryScreen.WorkingArea;
                var home = new Drawing.Rectangle(work.Left + (work.Width - 680) / 2, work.Top + 10, 680, 208);
                var pointer = new VirtualPointer { Home = delegate { return home; } };
                try
                {
                    var target = new Pixel(work.Left + work.Width / 2 + 140, work.Top + Math.Min(work.Height - 100, 320));
                    var samples = new List<Pixel>();
                    var visit = VisitPumped(pointer, target, true, false, samples, null);
                    visit.GetAwaiter().GetResult();
                    Equal(target, pointer.Position);
                    IsTrue(pointer.Topmost);
                    IsFalse(pointer.IsHitTestVisible);
                    IsFalse(pointer.ShowActivated);
                    IsFalse(pointer.ShowInTaskbar);
                    var handle = new WindowInteropHelper(pointer).Handle;
                    IsTrue(handle != IntPtr.Zero);
                    int style = GetWindowLong(handle, -20);
                    IsTrue((style & 0x80000) != 0);   // WS_EX_LAYERED
                    IsTrue((style & 0x20) != 0);      // WS_EX_TRANSPARENT: mouse passes through
                    IsTrue((style & 0x8000000) != 0); // WS_EX_NOACTIVATE
                    IsTrue((style & 0x80) != 0);      // WS_EX_TOOLWINDOW
                }
                finally { pointer.Close(); }
            });
        }

        [StructLayout(LayoutKind.Sequential)]
        struct LASTINPUTINFO { public uint cbSize; public uint dwTime; }

        [DllImport("user32.dll")]
        static extern bool GetLastInputInfo(ref LASTINPUTINFO info);

        // Milliseconds since the last real keyboard/mouse input in this
        // session. Interactive tests only assert focus/cursor stability while
        // the user is not operating the desktop themselves.
        static uint IdleMilliseconds()
        {
            var info = new LASTINPUTINFO { cbSize = (uint)Marshal.SizeOf(typeof(LASTINPUTINFO)) };
            if (!GetLastInputInfo(ref info)) return 0;
            return unchecked((uint)Environment.TickCount) - info.dwTime;
        }

        // Runs a Visit on a live dispatcher frame so its awaits resume on the
        // UI thread, sampling the visible mouse position while it travels.
        static Task VisitPumped(VirtualPointer pointer, Pixel target, bool press, bool held, List<Pixel> samples, Func<bool> stop)
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            SynchronizationContext previous = SynchronizationContext.Current;
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(dispatcher));
            Task visit = null;
            var frame = new DispatcherFrame();
            var starter = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1) };
            starter.Tick += delegate
            {
                starter.Stop();
                visit = pointer.Visit(target, press, delegate { }, held);
                var watch = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(11) };
                watch.Tick += delegate
                {
                    if (pointer.IsVisible)
                    {
                        if (samples != null && (samples.Count == 0 || samples[samples.Count - 1] != pointer.Position))
                            samples.Add(pointer.Position);
                        if (stop != null && stop()) stop = null;
                    }
                    if (visit.IsCompleted) { watch.Stop(); frame.Continue = false; }
                };
                watch.Start();
            };
            starter.Start();
            try { Dispatcher.PushFrame(frame); }
            finally { SynchronizationContext.SetSynchronizationContext(previous); }
            return visit;
        }
    }
}
