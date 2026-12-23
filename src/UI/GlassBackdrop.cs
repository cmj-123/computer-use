using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace ComputerUse
{
    // Clip the compositor as well as WPF. Otherwise the transparent margins
    // around a layered window can leave a rectangular patch of acrylic.
    internal sealed class GlassBackdrop
    {
        const int AccentPolicyAttribute = 19, Acrylic = 4, Blur = 3;
        [StructLayout(LayoutKind.Sequential)]
        struct Accent { public int State, Flags, Color, Animation; }
        [StructLayout(LayoutKind.Sequential)]
        struct Attribute { public int Id; public IntPtr Data; public UIntPtr Size; }

        [DllImport("user32.dll")] static extern bool SetWindowCompositionAttribute(IntPtr window, ref Attribute attribute);
        [DllImport("user32.dll")] static extern int SetWindowRgn(IntPtr window, IntPtr region, bool redraw);
        [DllImport("gdi32.dll")] static extern IntPtr CreateRoundRectRgn(int x, int y, int right, int bottom, int width, int height);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr region);

        readonly IntPtr handle;
        readonly FrameworkElement surface;
        readonly Window window;
        Rect last;
        public bool Enabled { get; private set; }

        public GlassBackdrop(Window owner, FrameworkElement element)
        {
            window = owner;
            handle = new WindowInteropHelper(owner).Handle;
            surface = element;
            if (SystemParameters.HighContrast || !UpdateRegion()) return;
            try { Enabled = Apply(Acrylic, 0x34191512) || Apply(Blur, 0); }
            catch (EntryPointNotFoundException) { Enabled = false; }
            if (!Enabled) { SetWindowRgn(handle, IntPtr.Zero, true); return; }
            surface.LayoutUpdated += LayoutChanged;
            window.Closed += delegate { surface.LayoutUpdated -= LayoutChanged; };
        }

        void LayoutChanged(object sender, EventArgs args)
        {
            if (Enabled && !UpdateRegion())
            {
                Enabled = false;
                Apply(0, 0);
                SetWindowRgn(handle, IntPtr.Zero, true);
            }
        }

        bool UpdateRegion()
        {
            var source = PresentationSource.FromVisual(window);
            if (source == null || source.CompositionTarget == null || surface.ActualHeight <= 0) return false;
            var transform = source.CompositionTarget.TransformToDevice;
            Point origin = transform.Transform(surface.TranslatePoint(new Point(), window));
            Point end = transform.Transform(surface.TranslatePoint(new Point(surface.ActualWidth, surface.ActualHeight), window));
            var bounds = new Rect(new Point(Math.Round(origin.X), Math.Round(origin.Y)),
                                  new Point(Math.Round(end.X), Math.Round(end.Y)));
            if (bounds == last) return true;
            int diameter = (int)bounds.Height;
            IntPtr region = CreateRoundRectRgn((int)bounds.Left, (int)bounds.Top,
                (int)bounds.Right + 1, (int)bounds.Bottom + 1, diameter, diameter);
            if (region == IntPtr.Zero) return false;
            if (SetWindowRgn(handle, region, true) == 0) { DeleteObject(region); return false; }
            last = bounds; // Windows owns the region on success.
            return true;
        }

        bool Apply(int state, int color)
        {
            var policy = new Accent { State = state, Color = color };
            int size = Marshal.SizeOf(typeof(Accent));
            IntPtr memory = Marshal.AllocHGlobal(size);
            try
            {
                Marshal.StructureToPtr(policy, memory, false);
                var data = new Attribute { Id = AccentPolicyAttribute, Data = memory, Size = new UIntPtr((uint)size) };
                return SetWindowCompositionAttribute(handle, ref data);
            }
            finally { Marshal.FreeHGlobal(memory); }
        }
    }
}
