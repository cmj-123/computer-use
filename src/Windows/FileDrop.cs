using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;

namespace ComputerUse
{
    internal static class FileDrop
    {
        [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr hwnd,int index);
        [DllImport("user32.dll")] static extern IntPtr GetParent(IntPtr hwnd);
        [DllImport("user32.dll")] static extern bool PostMessage(IntPtr hwnd,int message,IntPtr w,IntPtr l);
        [DllImport("kernel32.dll")] static extern IntPtr GlobalAlloc(uint flags,UIntPtr bytes);
        [DllImport("kernel32.dll")] static extern IntPtr GlobalLock(IntPtr data);
        [DllImport("kernel32.dll")] static extern bool GlobalUnlock(IntPtr data);
        [DllImport("kernel32.dll")] static extern IntPtr GlobalFree(IntPtr data);

        internal static IntPtr Receiver(WindowSurface s,Point point)
        {
            if(!s.Isolated || !s.Matches() || !s.Bounds.Contains(point)) return IntPtr.Zero;
            for(IntPtr h=s.Hit(point);h!=IntPtr.Zero;h=GetParent(h))
            {
                if(WindowSurface.Owner(h)!=s.Pid || WindowSurface.GetAncestor(h,2)!=s.Root || !WindowSurface.IsWindowEnabled(h)) break;
                if((GetWindowLong(h,-20)&0x10)!=0) return h;
                if(h==s.Root) break;
            }
            return IntPtr.Zero;
        }

        internal static void Send(WindowSurface s,Point point,string path,Action check)
        {
            var receiver=Receiver(s,point);
            var local=point;
            if(receiver==IntPtr.Zero || !WindowSurface.ScreenToClient(receiver,ref local))
                throw new TargetChanged("目标未注册 Windows 文件拖放");
            var bytes=Encoding.Unicode.GetBytes(path+"\0\0");
            var data=GlobalAlloc(0x42,(UIntPtr)(20+bytes.Length));
            if(data==IntPtr.Zero) throw new OutOfMemoryException();
            try
            {
                var ptr=GlobalLock(data);
                if(ptr==IntPtr.Zero) throw new TargetChanged("无法准备文件拖放");
                try
                {
                    Marshal.WriteInt32(ptr,0,20);
                    Marshal.WriteInt32(ptr,4,local.X); Marshal.WriteInt32(ptr,8,local.Y);
                    Marshal.WriteInt32(ptr,16,1);
                    Marshal.Copy(bytes,0,IntPtr.Add(ptr,20),bytes.Length);
                }
                finally { GlobalUnlock(data); }
                check();
                if(Receiver(s,point)!=receiver || !PostMessage(receiver,0x233,data,IntPtr.Zero))
                    throw new TargetChanged("目标未接收文件");
                data=IntPtr.Zero; // receiver owns HDROP and calls DragFinish
            }
            finally { if(data!=IntPtr.Zero) GlobalFree(data); }
        }
    }
}