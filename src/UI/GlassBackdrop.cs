using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Point = System.Windows.Point;
using Rectangle = System.Drawing.Rectangle;

namespace ComputerUse
{
    // Keep the only native window per-pixel transparent. A second acrylic HWND
    // can lag a drag or show a rectangular fringe on fractional scale factors.
    internal sealed class GlassBackdrop
    {
        const int Columns = 64, Rows = 10;
        readonly DispatcherTimer timer = new DispatcherTimer(DispatcherPriority.Background);
        readonly VoiceIsland ui;
        readonly Window owner;
        readonly Action freeze;
        bool sampling, closed;
        byte[] previous;
        int failures;
        DateTime moved;

        public GlassBackdrop(Window window, VoiceIsland island, Action frozenPreview = null)
        {
            freeze = frozenPreview;
            owner = window;
            ui = island;
            timer.Tick += delegate { Sample(); };
            owner.LocationChanged += delegate {
                moved = DateTime.UtcNow;
                if (timer.Interval.TotalMilliseconds > 45) timer.Interval = TimeSpan.FromMilliseconds(42);
            };
            owner.Closed += delegate { closed = true; timer.Stop(); };
            timer.Interval = TimeSpan.FromMilliseconds(150);
            timer.Start();
            Sample();
        }

        async void Sample()
        {
            if (closed || sampling || !owner.IsVisible || owner.WindowState == WindowState.Minimized) return;
            sampling = true;
            try
            {
                var bar = ui.Body;
                var p = bar.PointToScreen(new Point());
                var q = bar.PointToScreen(new Point(bar.ActualWidth, bar.ActualHeight));
                var area = new Rectangle((int)p.X, (int)p.Y, (int)(q.X - p.X), (int)(q.Y - p.Y));
                byte[] pixels = await Task.Run(delegate {
                    using (var capture = Win32.Capture(area)) return Frost(capture);
                });
                if (closed) return;
                failures = 0;
                bool changed = previous == null;
                for (int i = 0; !changed && i < pixels.Length; i++)
                    changed = Math.Abs(previous[i] - pixels[i]) > 2;
                if (changed)
                {
                    previous = pixels;
                    ui.SetGlass(Texture(pixels));
                }
                if (freeze != null) { timer.Stop(); freeze(); return; }
                int delay = (DateTime.UtcNow - moved).TotalMilliseconds < 200 ? 42 : changed ? 115 : 275;
                timer.Interval = TimeSpan.FromMilliseconds(delay);
            }
            catch (Exception)
            {
                if (!closed) ui.SetGlass(null);
                previous = null;
                timer.Interval = TimeSpan.FromSeconds(1);
                if (++failures >= 3) { timer.Stop(); if (!closed && freeze != null) freeze(); }
            }
            finally { sampling = false; }
        }

        internal static ImageSource Texture(byte[] data)
        {
            var frame = BitmapSource.Create(Columns, Rows, 96, 96, PixelFormats.Bgr24, null, data, Columns * 3);
            frame.Freeze();
            return frame;
        }

        internal static byte[] Frost(Bitmap source)
        {
            var a = new byte[Columns * Rows * 3];
            using (var reduced = new Bitmap(Columns, Rows, System.Drawing.Imaging.PixelFormat.Format24bppRgb))
            {
                using (var g = Graphics.FromImage(reduced))
                using (var attributes = new ImageAttributes())
                {
                    attributes.SetWrapMode(WrapMode.TileFlipXY);
                    g.InterpolationMode = InterpolationMode.HighQualityBilinear;
                    g.DrawImage(source, new Rectangle(0, 0, Columns, Rows), 0, 0, source.Width, source.Height, GraphicsUnit.Pixel, attributes);
                }
                var bits = reduced.LockBits(new Rectangle(0, 0, Columns, Rows), ImageLockMode.ReadOnly, reduced.PixelFormat);
                try { Marshal.Copy(bits.Scan0, a, 0, a.Length); }
                finally { reduced.UnlockBits(bits); }
            }
            // Two separable box passes approximate a 10 DIP Gaussian. Clamp to
            // the edge so high-contrast windows never create a dark seam.
            var b = new byte[a.Length];
            for (int pass = 0; pass < 2; pass++)
            {
                for (int i = 0; i < a.Length; i++)
                {
                    int sum = 0, x = (i / 3) % Columns;
                    for (int k = -2; k <= 2; k++) sum += a[i + Math.Max(-x, Math.Min(Columns - 1 - x, k)) * 3];
                    b[i] = (byte)(sum / 5);
                }
                for (int i = 0; i < a.Length; i++)
                {
                    int sum = 0, y = i / (Columns * 3);
                    for (int k = -2; k <= 2; k++) sum += b[i + Math.Max(-y, Math.Min(Rows - 1 - y, k)) * Columns * 3];
                    a[i] = (byte)(sum / 5);
                }
            }
            return a;
        }
    }
}
