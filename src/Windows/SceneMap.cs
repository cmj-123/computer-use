using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace ComputerUse
{
    // A small, uncompressed map of the actual model image. Ignore JPEG noise,
    // blinking carets and unrelated activity away from the proposed click.
    internal sealed class SceneMap
    {
        const int Cols = 480, Rows = 288;
        readonly byte[] rgb = new byte[Rows*Cols*3];

        public SceneMap(Bitmap image)
        {
            using (var small = new Bitmap(Cols,Rows,PixelFormat.Format24bppRgb))
            {
                using (var g = Graphics.FromImage(small))
                    g.DrawImage(image,new Rectangle(0,0,Cols,Rows));
                var data = small.LockBits(new Rectangle(0,0,Cols,Rows),ImageLockMode.ReadOnly,PixelFormat.Format24bppRgb);
                try { Marshal.Copy(data.Scan0,rgb,0,rgb.Length); }
                finally { small.UnlockBits(data); }
            }
        }

        int Diff(SceneMap other, int at)
        {
            return Math.Abs(rgb[at]-other.rgb[at]) + Math.Abs(rgb[at+1]-other.rgb[at+1]) +
                   Math.Abs(rgb[at+2]-other.rgb[at+2]);
        }

        public bool ChangedAt(SceneMap other, int x, int y)
        {
            if (other == null) return false;
            if (Object.ReferenceEquals(this,other)) return false;
            int cx = Coords.Pixel(x,Cols), cy = Coords.Pixel(y,Rows);
            return ChangedIn(other,Math.Max(0,cx-8),Math.Max(0,cy-8),Math.Min(Cols,cx+9),Math.Min(Rows,cy+9));
        }

        public bool Changed(SceneMap other)
        {
            if (other == null) return true;
            return !Object.ReferenceEquals(this,other) && ChangedIn(other,0,0,Cols,Rows);
        }

        bool ChangedIn(SceneMap other,int left,int top,int right,int bottom)
        {
            // A different digit can occupy only a few samples. A blinking
            // insertion bar is usually a narrow, one-direction luminance change.
            int count = 0, min = right, max = -1;
            bool lighter = false, darker = false;
            for (int y=top; y<bottom; y++)
            for (int x=left, i=3*(y*Cols+left); x<right; x++, i+=3)
            {
                if (Diff(other,i) < 54) continue;
                min = Math.Min(min,x); max = Math.Max(max,x);
                int delta = rgb[i]+rgb[i+1]+rgb[i+2]-other.rgb[i]-other.rgb[i+1]-other.rgb[i+2];
                if (delta > 45) lighter = true;
                if (delta < -45) darker = true;
                count++;
                if ((count >= 4 && max-min >= 2) || (count >= 3 && lighter && darker)) return true;
            }
            return false;
        }
    }
}
