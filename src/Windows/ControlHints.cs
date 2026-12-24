using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;

namespace ComputerUse
{
    // No control text, clipboard, accessibility values or cross-process messages.
    // Restrict geometry to visible, enabled, unobscured native controls.
    internal static class ControlHints
    {
        [StructLayout(LayoutKind.Sequential)]
        struct GuiInfo
        {
            public int Size, Flags;
            public IntPtr Active, Focus, Capture, Menu, Move, Caret;
            public Win32.RECT CaretBounds;
        }
        delegate bool Visitor(IntPtr hwnd, IntPtr state);
        [DllImport("user32.dll")] static extern bool EnumChildWindows(IntPtr hwnd, Visitor visitor, IntPtr state);
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hwnd, out Win32.RECT bounds);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hwnd);
        [DllImport("user32.dll")] static extern bool IsWindowEnabled(IntPtr hwnd);
        [DllImport("user32.dll")] static extern bool GetGUIThreadInfo(uint thread, ref GuiInfo info);
        [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern int GetClassName(IntPtr hwnd, StringBuilder name, int size);
        [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr hwnd, int index);

        internal static IntPtr Focus(IntPtr foreground)
        {
            var info = new GuiInfo { Size = Marshal.SizeOf(typeof(GuiInfo)) };
            return GetGUIThreadInfo(0,ref info) && info.Active == foreground ? info.Focus : IntPtr.Zero;
        }

        internal static string Describe(IntPtr foreground, Rectangle area, IntPtr focus)
        {
            if (foreground == IntPtr.Zero || Win32.OwnWindow(foreground) || foreground != Win32.GetForegroundWindow()) return "";
            var result = new StringBuilder();
            var name = new StringBuilder(128);
            int visited = 0;
            EnumChildWindows(foreground,delegate(IntPtr hwnd,IntPtr ignored) {
                if (++visited > 160 || result.Length > 600) return false;
                if (!IsWindowVisible(hwnd) || !IsWindowEnabled(hwnd) || GetClassName(hwnd,name,name.Capacity) == 0) return true;
                string cls = name.ToString().ToLowerInvariant();
                if (cls.StartsWith("windowsforms10.")) cls = cls.Split('.')[1];
                string kind;
                if (cls == "edit" || cls.StartsWith("richedit"))
                {
                    if ((GetWindowLong(hwnd,-16) & 0x20) != 0) return true;
                    kind = "输入框";
                }
                else if (cls == "button") kind = "按钮";
                else if (cls == "combobox") kind = "下拉框";
                else return true;
                Win32.RECT r;
                if (!GetWindowRect(hwnd,out r) || r.Right <= r.Left || r.Bottom <= r.Top) return true;
                var p = new Point((r.Left+r.Right)/2,(r.Top+r.Bottom)/2);
                if (!area.Contains(p)) return true;
                try { if (Win32.TargetWindow(p) != hwnd) return true; }
                catch (UserError) { return true; }
                result.Append(kind).Append(hwnd == focus ? "(焦点)" : "").Append(" x=")
                    .Append(Coords.Scale(p.X-area.X,area.Width)).Append(" y=").Append(Coords.Scale(p.Y-area.Y,area.Height)).Append("；");
                return true;
            },IntPtr.Zero);
            if (result.Length == 0 || foreground != Win32.GetForegroundWindow()) return "";
            return "\n可见原生控件中心（千分比，结合截图核对后使用）：" + result;
        }
    }
}
