using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace ComputerUse
{
    internal interface IStreamingSource : IScreenSource
    {
        ScreenObservation Capture(FrameEncoder encoder);
    }

    // One cache per running sampler. Compare all pixels after scaling, not a
    // thumbnail or hash. One changed digit must invalidate the cached image.
    internal sealed class FrameEncoder
    {
        [DllImport("msvcrt.dll",CallingConvention=CallingConvention.Cdecl)]
        static extern int memcmp(IntPtr image, byte[] previous, UIntPtr length);
        byte[] pixels;
        int width,height,quality;
        bool independent;
        public string Data { get; private set; }
        public SceneMap Scene { get; private set; }
        public long Reused { get; private set; }

        internal bool Match(Bitmap image, AppSettings settings)
        {
            if ((long)image.Width * image.Height > 5000000) { Reset(); return false; }
            var rect = new Rectangle(0,0,image.Width,image.Height);
            var locked = image.LockBits(rect,ImageLockMode.ReadOnly,PixelFormat.Format24bppRgb);
            try
            {
                if (locked.Stride <= 0) { Reset(); return false; }
                int length = checked(locked.Stride * image.Height);
                if (Data != null && pixels != null && pixels.Length == length &&
                    image.Width == width && image.Height == height && quality == settings.VisionJpegQuality &&
                    independent == settings.Independent && memcmp(locked.Scan0,pixels,(UIntPtr)length) == 0)
                { Reused++; return true; }
                Data = null; Scene = null;
                if (pixels == null || pixels.Length != length) pixels = new byte[length];
                Marshal.Copy(locked.Scan0,pixels,0,length);
                width = image.Width; height = image.Height;
                quality = settings.VisionJpegQuality;
                independent = settings.Independent;
                return false;
            }
            finally { image.UnlockBits(locked); }
        }

        public void Store(string data, SceneMap scene) { Data = data; Scene = scene; }
        public void Reset() { pixels = null; Scene = null; Data = null; }
    }
}
