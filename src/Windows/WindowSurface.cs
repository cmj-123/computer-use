using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Text;

namespace ComputerUse
{
    // Bind image coordinates to the application that produced those pixels,
    // not the application that happens to be active when the reply arrives.
    internal sealed class WindowSurface
    {
        public readonly IntPtr Handle, Root;
        public readonly uint Pid;
        public readonly string Kind;
        public readonly Rectangle Bounds;
        public Rectangle Image { get; private set; }
        public string Label { get; private set; }
        public bool Isolated { get; private set; }
        public readonly string Title;

        delegate bool Visitor(IntPtr hwnd, IntPtr state);
        [DllImport("user32.dll")] static extern bool EnumWindows(Visitor visitor, IntPtr state);
        [DllImport("user32.dll")] static extern bool EnumChildWindows(IntPtr root, Visitor visitor, IntPtr state);
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hwnd, out Win32.RECT rect);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hwnd);
        [DllImport("user32.dll")] internal static extern bool IsIconic(IntPtr hwnd);
        [DllImport("user32.dll")] internal static extern bool IsWindowEnabled(IntPtr hwnd);
        [DllImport("user32.dll")] internal static extern IntPtr GetAncestor(IntPtr hwnd, uint flags);
        [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr hwnd,uint command);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
        [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern int GetClassName(IntPtr hwnd, StringBuilder buffer, int count);
        [DllImport("user32.dll")] static extern bool PrintWindow(IntPtr hwnd, IntPtr dc, uint flags);
        [DllImport("user32.dll")] static extern IntPtr ChildWindowFromPointEx(IntPtr parent, Point point, uint flags);
        [DllImport("user32.dll")] internal static extern bool ScreenToClient(IntPtr hwnd, ref Point point);
        [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr hwnd, out Win32.RECT rect);
        [DllImport("user32.dll")] static extern bool ClientToScreen(IntPtr hwnd, ref Point point);
        [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr hwnd, int attribute, out int value, int size);
        [DllImport("user32.dll")] static extern IntPtr GetWindowDC(IntPtr hwnd);
        [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr hwnd, IntPtr dc);
        [DllImport("gdi32.dll")] static extern bool BitBlt(IntPtr hdcDest, int x, int y, int w, int h, IntPtr hdcSrc, int xSrc, int ySrc, uint rop);
        [DllImport("user32.dll")] static extern bool IsHungAppWindow(IntPtr hwnd);

        public static uint Owner(IntPtr hwnd)
        {
            uint pid;
            return GetWindowThreadProcessId(hwnd,out pid) == 0 ? 0 : pid;
        }

        public static string Class(IntPtr hwnd)
        {
            var name = new StringBuilder(192);
            return GetClassName(hwnd,name,name.Capacity) == 0 ? "" : name.ToString();
        }

        internal static Rectangle Rect(IntPtr hwnd)
        {
            Win32.RECT r;
            return GetWindowRect(hwnd,out r) ? Rectangle.FromLTRB(r.Left,r.Top,r.Right,r.Bottom) : Rectangle.Empty;
        }

        public static IntPtr DocumentPane(IntPtr root)
        {
            string top = Class(root);
            string pane = top == "XLMAIN" ? "EXCEL7" : top == "OpusApp" ? "_WwG" : "";
            IntPtr found = IntPtr.Zero;
            if (pane != "") EnumChildWindows(root,delegate(IntPtr hwnd,IntPtr ignored) {
                if (Class(hwnd) == pane && IsWindowVisible(hwnd)) { found = hwnd; return false; }
                return true;
            }, IntPtr.Zero);
            return found;
        }

        public static bool Available(IntPtr root)
        {
            int cloaked;
            return root != IntPtr.Zero && IsWindowVisible(root) && !IsIconic(root) &&
                !Win32.OwnWindow(root) && (DwmGetWindowAttribute(root,14,out cloaked,4) != 0 || cloaked == 0);
        }

        public static List<WindowSurface> Visible(Rectangle area, bool forMenu,bool includeMinimized=false)
        {
            var list = new List<WindowSurface>();
            EnumWindows(delegate(IntPtr root, IntPtr ignored) {
                bool minimized=includeMinimized && IsIconic(root) && IsWindowVisible(root) && !Win32.OwnWindow(root);
                if (!minimized && (!Available(root) || !area.IntersectsWith(Rect(root)))) return true;
                string kind = Class(root);
                if (kind == "WorkerW" || kind == "Progman" || kind == "Shell_TrayWnd" || kind == "Shell_SecondaryTrayWnd") return true;
                var item = new WindowSurface(root);
                if (!minimized && forMenu && (item.Title.Length == 0 || item.Bounds.Width < 120 || item.Bounds.Height < 80)) return true;
                list.Add(item);
                return list.Count < 128;
            },IntPtr.Zero);
            return list;
        }

        public WindowSurface(IntPtr hwnd)
        {
            Handle = hwnd;
            Root = GetAncestor(hwnd,2);
            Pid = Owner(hwnd);
            Kind = Class(hwnd);
            Bounds = Image = Rect(hwnd);
            Title = Win32.WindowTitle(Root);
            Label = Kind == "EXCEL7" ? "Excel" : Kind == "_WwG" ? "Word" : "应用";
            if (Kind=="CabinetWClass") Label="文件夹 "+System.IO.Path.GetFileName(Title.TrimEnd('\\'));
            else if (Kind.StartsWith("Chrome_WidgetWin") || Kind=="MozillaWindowClass") Label="浏览器";
        }

        public WindowSurface Snapshot(Point imageOrigin)
        {
            if (Pid == 0 || Owner(Handle) != Pid || GetAncestor(Handle,2) != Root || Class(Handle) != Kind ||
                !Available(Root) || !IsWindowVisible(Handle) || IsHungAppWindow(Root)) return null;
            var next = new WindowSurface(Handle);
            next.Image = new Rectangle(imageOrigin,next.Bounds.Size);
            next.Isolated = true;
            next.modalOwner=modalOwner;
            if(modalOwner!=IntPtr.Zero) next.Label=Label;
            return next;
        }

        IntPtr modalOwner;
        // Follow a dialog only while it directly belongs to the disabled owner.
        internal WindowSurface ActiveDialog()
        {
            if(Handle!=Root || IsWindowEnabled(Root) || !Available(Root) || Owner(Root)!=Pid ||
                Class(Root)!=Kind || Kind.StartsWith("Chrome_WidgetWin") || Kind=="MozillaWindowClass") return null;
            IntPtr dialog=GetWindow(Root,6);
            if(dialog==Root || !Available(dialog) || GetWindow(dialog,4)!=Root || Owner(dialog)!=Pid ||
                !IsWindowEnabled(dialog)) return null;
            var modal=new WindowSurface(dialog);
            if(modal.Bounds.Width<100 || modal.Bounds.Height<60 || modal.Root!=dialog ||
                !(modal.Kind=="#32770" || modal.Kind.StartsWith("WindowsForms10.") || modal.Kind.StartsWith("HwndWrapper[")) ||
                System.Text.RegularExpressions.Regex.IsMatch(modal.Title,@"密码|验证|登录|凭据|授权|支付|password|credential|sign in|log in",System.Text.RegularExpressions.RegexOptions.IgnoreCase))
                return null;
            modal.modalOwner=Root;
            modal.Label="应用对话框";
            return modal;
        }

        public bool Matches()
        {
            return (modalOwner==IntPtr.Zero || (Owner(modalOwner)==Pid && !IsWindowEnabled(modalOwner) &&
                GetWindow(Root,4)==modalOwner && GetWindow(modalOwner,6)==Root)) &&
                Owner(Handle) == Pid && Pid != 0 && Available(Root) && GetAncestor(Handle,2) == Root &&
                Class(Handle) == Kind && IsWindowVisible(Handle) && IsWindowEnabled(Root) &&
                Rect(Handle) == Bounds && Win32.WindowTitle(Root) == Title;
        }

        public Point Physical(Point onImage)
        {
            return new Point(Bounds.X + onImage.X - Image.X,Bounds.Y + onImage.Y - Image.Y);
        }

        public IntPtr Hit(Point point)
        {
            if (!Bounds.Contains(point)) return IntPtr.Zero;
            if (!Isolated)
            {
                IntPtr hwnd = Win32.TargetWindow(point);
                return GetAncestor(hwnd,2) == Root ? hwnd : IntPtr.Zero;
            }
            IntPtr current = Handle;
            for (int depth = 0; depth < 24; depth++)
            {
                Point local = point;
                if (!ScreenToClient(current, ref local)) return IntPtr.Zero;
                IntPtr child = ChildWindowFromPointEx(current,local,7);
                if (child == IntPtr.Zero || child == current) break;
                current = child;
            }
            return current;
        }

        static bool Blank(Bitmap image)
        {
            // Reject an all-black or single-colour fallback surface; a blank
            // capture must not be reported as a real observation.
            int step = Math.Max(1, Math.Min(image.Width, image.Height) / 6);
            var first = image.GetPixel(step, step);
            int different = 0;
            for (int y = step; y < image.Height - step && different < 2; y += step)
                for (int x = step; x < image.Width - step && different < 2; x += step)
                    if (image.GetPixel(x, y).ToArgb() != first.ToArgb()) different++;
            return different < 2;
        }

        public Bitmap Capture()
        {
            if (!Matches() || Bounds.Width <= 0 || Bounds.Height <= 0 ||
                (long)Bounds.Width * Bounds.Height > 36000000) throw new FrameUnavailable();
            var bitmap = new Bitmap(Bounds.Width, Bounds.Height, PixelFormat.Format24bppRgb);
            try
            {
                bool full = false;
                using (var g = Graphics.FromImage(bitmap))
                {
                    g.Clear(Color.FromArgb(225, 230, 237));
                    var dc = g.GetHdc();
                    try { full = PrintWindow(Handle, dc, 2); }
                    finally { g.ReleaseHdc(dc); }
                }
                if (full)
                {
                    if (!Matches()) throw new FrameUnavailable();
                    return bitmap;
                }
                // Chromium/DWM can reject PW_RENDERFULLCONTENT for the full
                // window while serving the client area. Compose it back into
                // the full-window bitmap so coordinates stay identical.
                var client = new Win32.RECT();
                var origin = new Point();
                int ox = 0, oy = 0;
                if (GetClientRect(Handle, out client) && ClientToScreen(Handle, ref origin))
                {
                    ox = origin.X - Bounds.Left;
                    oy = origin.Y - Bounds.Top;
                }
                if (client.Right > client.Left && client.Bottom > client.Top)
                {
                    using (var piece = new Bitmap(client.Right, client.Bottom, PixelFormat.Format24bppRgb))
                    using (var g = Graphics.FromImage(piece))
                    {
                        bool ok;
                        var dc = g.GetHdc();
                        try { ok = PrintWindow(Handle, dc, 3); }
                        finally { g.ReleaseHdc(dc); }
                        if (ok)
                        {
                            using (var target = Graphics.FromImage(bitmap)) target.DrawImage(piece, ox, oy);
                            if (!Matches()) throw new FrameUnavailable();
                            return bitmap;
                        }
                    }
                }
                // Some Chromium/DWM states reject all PrintWindow flags while
                // still exposing the window's own GDI surface.
                bool gdi = false;
                var windowDc = GetWindowDC(Handle);
                if (windowDc != IntPtr.Zero)
                {
                    using (var g = Graphics.FromImage(bitmap))
                    {
                        var dc = g.GetHdc();
                        try { gdi = BitBlt(dc, 0, 0, bitmap.Width, bitmap.Height, windowDc, 0, 0, 0x00CC0020); }
                        finally { g.ReleaseHdc(dc); }
                    }
                    ReleaseDC(Handle, windowDc);
                }
                if (gdi && !Blank(bitmap))
                {
                    if (!Matches()) throw new FrameUnavailable();
                    return bitmap;
                }

                // Last resort: only when the target window is exposed at its
                // centre, never capture a covering application as its content.
                var center = new Point(Bounds.Left + Bounds.Width / 2, Bounds.Top + Bounds.Height / 2);
                if (WindowSurface.GetAncestor(Win32.TargetWindow(center), 2) == Root)
                {
                    using (var screen = Win32.Capture(Bounds))
                    using (var target = Graphics.FromImage(bitmap)) target.DrawImageUnscaled(screen, 0, 0);
                    if (!Matches()) throw new FrameUnavailable();
                    return bitmap;
                }
                throw new FrameUnavailable();
            }
            catch { bitmap.Dispose(); throw; }
        }
    }

    internal sealed class FrameUnavailable : Exception { }

    // The isolated source never reads the global desktop, even on failure.
    internal sealed class WindowSource : IStreamingSource, IIsolatedSource
    {
        volatile WindowSurface[] windows;
        internal string DiscoveryTask;
        internal IntPtr TaskRoot;
        Rectangle pageBounds, lastBounds;
        string lastTitle;
        DateTime measured;

        Rectangle TaskPage(WindowSurface surface)
        {
            // Preserve the original input coordinates, but mask the browser's
            // toolbar, profile and bookmark bar before encoding the frame.
            if(lastBounds!=surface.Bounds || lastTitle!=surface.Title || measured<=DateTime.UtcNow)
            {
                var doc=WindowHints.Content(ControlTarget.CreateClient(),surface);
                if(doc==null && !TaskBrowser.Blank(surface,"")) throw new FrameUnavailable();
                pageBounds=doc==null?Rectangle.Empty:Rectangle.Intersect(WindowHints.Box(doc),surface.Bounds);
                lastTitle=surface.Title;
                lastBounds=surface.Bounds;
                measured=DateTime.UtcNow.AddSeconds(1);
            }
            return pageBounds;
        }
        internal Func<WindowSurface,Rectangle> VisibleRegion {get;set;}
        DateTime nextScan;
        internal WindowSurface[] Targets { get { return (WindowSurface[])windows.Clone(); } }
        readonly AppSettings settings;
        public WindowSource(AppSettings settings, params WindowSurface[] selected)
        {
            if (selected == null || selected.Length == 0 || selected.Length > 4) throw new ArgumentException("Select one to four windows");
            this.settings = settings;
            windows = (WindowSurface[])selected.Clone();
        }

        WindowSurface[] Layout(out Rectangle area)
        {
            int width = 0, height = 0;
            var selected=windows;
            var map = new WindowSurface[selected.Length];
            int row=0,left=0;
            for (int i = 0; i < map.Length; i++)
            {
                if(map.Length==4 && i==2) { row=height; left=0; }
                var target=selected[i];
                if(DiscoveryTask!=null && VisibleRegion==null && !WindowSurface.IsWindowEnabled(target.Root))
                    target=target.ActiveDialog()??target;
                var item = target.Snapshot(new Point(left,row));
                if (item == null || item.Bounds.Width <= 0 || item.Bounds.Height <= 0) throw new FrameUnavailable();
                map[i] = item;
                left=checked(left+item.Bounds.Width);
                width=Math.Max(width,left);
                height = Math.Max(height,row+item.Bounds.Height);
            }
            if ((long)width * height > 40000000) throw new FrameUnavailable();
            area = new Rectangle(0,0,width,height);
            return map;
        }

        public Rectangle Area { get { Rectangle area; Layout(out area); return area; } }

        // Retry a transient PrintWindow/DWM failure before declaring the
        // pinned window unavailable (common while a browser page first loads).
        static Bitmap CaptureWindow(WindowSurface surface)
        {
            for (int attempt = 0; attempt < 3; attempt++)
            {
                try { return surface.Capture(); }
                catch (FrameUnavailable)
                {
                    if (attempt == 2 || !surface.Matches()) break;
                    System.Threading.Thread.Sleep(120);
                }
            }
            throw new FrameUnavailable();
        }

        public ScreenObservation Capture()
        {
            return Capture(null);
        }

        public ScreenObservation Capture(FrameEncoder encoder)
        {
            Rectangle area;
            if(DiscoveryTask!=null && windows.Length<4 && DateTime.UtcNow>=nextScan)
            {
                nextScan=DateTime.UtcNow.AddMilliseconds(520);
                windows=AppRouter.Discover(DiscoveryTask,windows,WindowSurface.Visible(Win32.VirtualScreen,true));
            }
            WindowSurface[] map = Layout(out area);
            var bitmap = new Bitmap(area.Width,area.Height,PixelFormat.Format24bppRgb);
            try
            {
                var labels = new StringBuilder();
                using (var g = Graphics.FromImage(bitmap))
                {
                    g.Clear(Color.FromArgb(225,230,237));
                    foreach (var surface in map)
                    {
                        bool taskPage=TaskRoot!=IntPtr.Zero && TaskRoot==surface.Root;
                        using (var piece = CaptureWindow(surface))
                        {
                            if(VisibleRegion==null && !taskPage) g.DrawImageUnscaled(piece,surface.Image.Location);
                            else
                            {
                                var clip=taskPage?TaskPage(surface):Rectangle.Intersect(VisibleRegion(surface),surface.Bounds);
                                if(taskPage && VisibleRegion!=null) clip.Intersect(VisibleRegion(surface));
                                if(taskPage && clip.IsEmpty && TaskBrowser.Blank(surface,"")) continue;
                                if(clip.IsEmpty) throw new FrameUnavailable();
                                clip.Offset(-surface.Bounds.Left,-surface.Bounds.Top);
                                var to=clip;
                                to.Offset(surface.Image.Location);
                                g.DrawImage(piece,to,clip,GraphicsUnit.Pixel);
                            }
                        }
                        if(!taskPage && surface.Kind!="CabinetWClass" && FileDrop.Receiver(surface,new Point(surface.Bounds.Left+surface.Bounds.Width/2,surface.Bounds.Top+surface.Bounds.Height/2))!=IntPtr.Zero)
                            labels.Append("可接收文件 ").Append(surface.Title.Substring(0,Math.Min(surface.Title.Length,40))).Append(" 拖放中心 x2=").Append(Coords.Scale(surface.Image.Left+surface.Image.Width/2,area.Width)).Append(" y2=").Append(Coords.Scale(surface.Image.Top+surface.Image.Height/2,area.Height)).Append(" ");
                        if(taskPage) labels.Append("任务网页 ");
                        else if(surface.Kind!="CabinetWClass" && (BrowserTabs.Browser(surface) || surface.Label=="应用" || surface.Label=="应用对话框"))
                            labels.Append("窗口标题「").Append(surface.Title.Substring(0,Math.Min(60,surface.Title.Length))).Append("」 ");
                        labels.Append(surface.Label).Append(" x=").Append(Coords.Scale(surface.Image.Left,area.Width))
                              .Append("..").Append(Coords.Scale(surface.Image.Right-1,area.Width))
                              .Append(" y=").Append(Coords.Scale(surface.Image.Top,area.Height)).Append("..").Append(Coords.Scale(surface.Image.Bottom-1,area.Height)).Append(" ");
                    }
                }
                var observation = Screen.Encode(settings,bitmap,area,IntPtr.Zero,labels.ToString(),encoder);
                observation.Surfaces = map;
                return observation;
            }
            catch { bitmap.Dispose(); throw; }
        }
    }
}
