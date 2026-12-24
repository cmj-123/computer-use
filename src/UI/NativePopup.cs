using System;
using System.Drawing;
using System.Runtime.InteropServices;

namespace ComputerUse
{
    // A native menu bar in a transparent-to-input host. TrackPopupMenuEx
    // can activate #32768 even with MNS_MODELESS on Windows 11.
    internal sealed class NativePopup : IDisposable
    {
        [DllImport("user32.dll")] static extern IntPtr CreateMenu();
        [DllImport("user32.dll")] static extern bool DestroyMenu(IntPtr h);
        [DllImport("user32.dll")] static extern int GetMenuItemCount(IntPtr h);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern bool AppendMenu(IntPtr h,uint flags,UIntPtr id,string name);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern IntPtr CreateWindowEx(uint ex,string cls,string title,uint style,int x,int y,int w,int h,IntPtr owner,IntPtr menu,IntPtr instance,IntPtr data);
        [DllImport("user32.dll")] static extern bool DestroyWindow(IntPtr h);
        [DllImport("user32.dll")] static extern bool SetMenu(IntPtr h,IntPtr menu);
        [DllImport("user32.dll")] static extern bool SetLayeredWindowAttributes(IntPtr h,uint key,byte alpha,uint flags);
        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h,IntPtr after,int x,int y,int w,int height,uint flags);
        [DllImport("user32.dll")] static extern bool GetMenuItemRect(IntPtr owner,IntPtr menu,uint index,out Win32.RECT rect);
        [DllImport("user32.dll")] static extern bool HiliteMenuItem(IntPtr owner,IntPtr menu,uint id,uint flags);
        readonly IntPtr owner;
        IntPtr host;
        internal NativePopup(IntPtr owner) {this.owner=owner;}

        internal bool Show(Point point,ShellTransfer.CommandMenu prepared)
        {
            Dispose();
            IntPtr menu=prepared==null?CreateMenu():prepared.Detach();
            if(menu==IntPtr.Zero) return false;
            var area=System.Windows.Forms.Screen.FromPoint(point).WorkingArea;
            try
            {
                if(prepared==null && !AppendMenu(menu,0,(UIntPtr)1,"粘贴 Ctrl+V")) return false;
                if(GetMenuItemCount(menu)!=1) return false;
                host=CreateWindowEx(0x080800a0,"STATIC","",0x80000000,point.X,point.Y,480,96,owner,IntPtr.Zero,IntPtr.Zero,IntPtr.Zero);
                if(host==IntPtr.Zero || !SetLayeredWindowAttributes(host,0,255,2) || !SetMenu(host,menu)) return false;
            }
            finally
            {
                if(host==IntPtr.Zero) DestroyMenu(menu);
                else if(GetMenu(host)!=menu) { Dispose(); DestroyMenu(menu); }
            }
            // DestroyWindow now owns the menu handle.
            Win32.ExcludeOverlay(host);
            Win32.RECT r;
            if(GetMenuItemRect(host,menu,0,out r) && r.Right>r.Left && r.Bottom>r.Top)
            {
                int w=r.Right-r.Left+2,h=r.Bottom-r.Top+1;
                int x=Math.Max(area.Left,Math.Min(point.X+18,area.Right-w));
                int y=Math.Max(area.Top,Math.Min(point.Y+20,area.Bottom-h));
                if(SetWindowPos(host,new IntPtr(-1),x,y,w,h,0x50) && GetMenuItemRect(host,menu,0,out r)
                    && r.Left>=x && r.Right<=x+w && r.Top>=y && r.Bottom<=y+h)
                {
                    HiliteMenuItem(host,menu,0,0x480);
                    return true;
                }
            }
            Dispose(); return false;
        }
        [DllImport("user32.dll")] static extern IntPtr GetMenu(IntPtr h);
        public void Dispose()
        {
            if(host!=IntPtr.Zero) DestroyWindow(host);
            host=IntPtr.Zero;
        }
    }
}