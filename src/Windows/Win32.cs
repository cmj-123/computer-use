using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Text;

namespace ComputerUse
{
    internal static class Win32
    {
        [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
        [StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; }
        [StructLayout(LayoutKind.Sequential)] struct INPUT { public uint Type; public InputUnion Data; }
        [StructLayout(LayoutKind.Explicit)] struct InputUnion
        {
            [FieldOffset(0)] public MOUSEINPUT Mouse;
            [FieldOffset(0)] public KEYBDINPUT Keyboard;
        }
        [StructLayout(LayoutKind.Sequential)] struct MOUSEINPUT { public int dx, dy; public uint mouseData, dwFlags, time; public IntPtr dwExtraInfo; }
        [StructLayout(LayoutKind.Sequential)] struct KEYBDINPUT { public ushort wVk, wScan; public uint dwFlags, time; public IntPtr dwExtraInfo; }
        [StructLayout(LayoutKind.Sequential)] struct MSLLHOOKSTRUCT { public POINT pt; public uint mouseData, flags, time; public IntPtr dwExtraInfo; }
        const uint INPUT_MOUSE = 0, INPUT_KEYBOARD = 1, MOUSEEVENTF_MOVE = 1, MOUSEEVENTF_LEFTDOWN = 2,
            MOUSEEVENTF_LEFTUP = 4, MOUSEEVENTF_RIGHTDOWN = 8, MOUSEEVENTF_RIGHTUP = 16,
            MOUSEEVENTF_WHEEL = 0x800, KEYEVENTF_KEYUP = 2, KEYEVENTF_UNICODE = 4;
        const int VK_ESCAPE = 0x1B, WH_KEYBOARD_LL = 13, WH_MOUSE_LL = 14, WM_KEYDOWN = 0x100, WM_SYSKEYDOWN = 0x104;
        const int WM_MOUSEMOVE = 0x200, WM_LBUTTONDOWN = 0x201, WM_RBUTTONDOWN = 0x204, WM_MBUTTONDOWN = 0x207;
        const uint LLMHF_INJECTED = 0x1;
        static readonly HashSet<ushort> heldKeys = new HashSet<ushort>();
        static int heldButtons;
        static readonly object inputGate = new object();
        internal static int HeldInputs { get { lock (inputGate) return heldKeys.Count + (heldButtons != 0 ? 1 : 0); } }

        // Releases any key or mouse button left down by an interrupted action.
        // Normal paths already send their own key-up / mouse-up; this is the
        // cancellation safety net. Nothing is sent when nothing is held.
        internal static void ReleaseAll()
        {
            ushort[] keys; int buttons;
            lock (inputGate)
            {
                keys = new ushort[heldKeys.Count];
                heldKeys.CopyTo(keys);
                heldKeys.Clear();
                buttons = heldButtons;
                heldButtons = 0;
            }
            foreach (ushort vk in keys)
            {
                try { Send(new INPUT { Type = INPUT_KEYBOARD, Data = new InputUnion { Keyboard = new KEYBDINPUT { wVk = vk, dwFlags = KEYEVENTF_KEYUP } } }); }
                catch (Exception) { }
            }
            if ((buttons & 1) != 0) { try { SendMouseRaw(0, 0, 0, MOUSEEVENTF_LEFTUP); } catch (Exception) { } }
            if ((buttons & 2) != 0) { try { SendMouseRaw(0, 0, 0, MOUSEEVENTF_RIGHTUP); } catch (Exception) { } }
        }

        [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr hwnd, out RECT rect);
        [DllImport("user32.dll")] static extern bool ClientToScreen(IntPtr hwnd, ref POINT point);
        [DllImport("user32.dll")] static extern IntPtr GetDesktopWindow();
        [DllImport("user32.dll")] internal static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] internal static extern bool SetForegroundWindow(IntPtr hwnd);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint id);
        [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(POINT point);
        [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr hwnd, int index);
        [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr hwnd, int index, int value);
        [DllImport("user32.dll")] static extern bool SetWindowDisplayAffinity(IntPtr hwnd, uint affinity);
        [DllImport("user32.dll")] static extern IntPtr MonitorFromPoint(POINT point, uint flags);
        static readonly uint ProcessId = (uint)System.Diagnostics.Process.GetCurrentProcess().Id;

        internal static void ExcludeOverlay(IntPtr hwnd)
        {
            SetWindowLong(hwnd, -20, GetWindowLong(hwnd, -20) | 0x20 | 0x8000000 | 0x80);
            SetWindowDisplayAffinity(hwnd, 0x11);
        }

        public static bool OwnWindow(IntPtr hwnd)
        {
            uint id;
            return GetWindowThreadProcessId(hwnd, out id) != 0 && id == ProcessId;
        }

        public static IntPtr TargetWindow(Point point)
        {
            var p = new POINT { X = point.X, Y = point.Y };
            if (MonitorFromPoint(p, 0) == IntPtr.Zero) throw new UserError("目标位于显示器之间的空白区域。");
            return WindowFromPoint(p);
        }

        public static bool OnDisplay(IntPtr hwnd, string display)
        {
            return String.IsNullOrEmpty(display) || System.Windows.Forms.Screen.FromHandle(hwnd).DeviceName == display;
        }
        [DllImport("user32.dll")] static extern bool GetCursorPos(out POINT point);
        [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr hwnd, uint flags);
        [DllImport("user32.dll", SetLastError = true)] static extern uint SendInput(uint nInputs, INPUT[] inputs, int size);
        [DllImport("user32.dll")] static extern IntPtr SetWindowsHookEx(int idHook, LowLevelKeyboardProc callback, IntPtr module, uint threadId);
        [DllImport("user32.dll")] static extern IntPtr SetWindowsHookEx(int idHook, LowLevelMouseProc callback, IntPtr module, uint threadId);
        [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(IntPtr hook);
        [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr wParam, IntPtr lParam);
        [DllImport("kernel32.dll")] static extern IntPtr GetModuleHandle(string name);
        delegate IntPtr LowLevelKeyboardProc(int code, IntPtr wParam, IntPtr lParam);
        delegate IntPtr LowLevelMouseProc(int code, IntPtr wParam, IntPtr lParam);

        static LowLevelKeyboardProc hookProc;
        static IntPtr hook;
        static LowLevelMouseProc mouseHookProc;
        static IntPtr mouseHook;
        static readonly MouseTakeoverDetector mouseDetector = new MouseTakeoverDetector();

        public static event Action EscapePressed;
        public static event Action<bool> UserMouseActivity;
        public static event Action UserKeyActivity;

        public static Rectangle VirtualScreen
        {
            get { return System.Windows.Forms.SystemInformation.VirtualScreen; }
        }

        public static Bitmap Capture(Rectangle area)
        {
            if (area.Width < 1 || area.Height < 1) throw new ArgumentOutOfRangeException();
            var bitmap = new Bitmap(area.Width, area.Height, PixelFormat.Format24bppRgb);
            using (Graphics g = Graphics.FromImage(bitmap)) g.CopyFromScreen(area.Left, area.Top, 0, 0, bitmap.Size, CopyPixelOperation.SourceCopy);
            return bitmap;
        }

        public static void StartEscapeMonitor()
        {
            if (hook != IntPtr.Zero) return;
            hookProc = delegate(int code, IntPtr message, IntPtr data)
            {
                if (code >= 0 && (message == (IntPtr)WM_KEYDOWN || message == (IntPtr)WM_SYSKEYDOWN))
                {
                    KeyboardSignal(Marshal.ReadInt32(data),Marshal.ReadInt32(data,8));
                }
                return CallNextHookEx(hook, code, message, data);
            };
            hook = SetWindowsHookEx(WH_KEYBOARD_LL, hookProc, GetModuleHandle(null), 0);
        }

        internal static bool EscapeMonitorActive { get { return hook != IntPtr.Zero; } }

        internal static void KeyboardSignal(int key, int flags)
        {
            if ((flags & 0x10) != 0) return;
            if (key == VK_ESCAPE)
            {
                var callback = EscapePressed;
                if (callback != null) callback();
            }
            else
            {
                var activity = UserKeyActivity;
                if (activity != null && !OwnWindow(GetForegroundWindow())) activity();
            }
        }

        public static void StopEscapeMonitor()
        {
            if (hook != IntPtr.Zero) { UnhookWindowsHookEx(hook); hook = IntPtr.Zero; }
            hookProc = null;
            StopMouseMonitor();
        }

        public static void StartMouseMonitor()
        {
            if (mouseHook != IntPtr.Zero) return;
            mouseHookProc = delegate(int code, IntPtr message, IntPtr data)
            {
                if (code >= 0)
                {
                    var info = (MSLLHOOKSTRUCT)Marshal.PtrToStructure(data, typeof(MSLLHOOKSTRUCT));
                    bool button = message.ToInt32() == 0x20A || message.ToInt32() == 0x20E || message.ToInt32() == WM_LBUTTONDOWN || message.ToInt32() == WM_RBUTTONDOWN || message.ToInt32() == WM_MBUTTONDOWN;
                    if (mouseDetector.Observe((info.flags & LLMHF_INJECTED) != 0, button, info.pt.X, info.pt.Y, DateTime.UtcNow) && !OwnWindow(WindowFromPoint(info.pt)))
                    {
                        var callback = UserMouseActivity;
                        if (callback != null) callback(button);
                    }
                }
                return CallNextHookEx(mouseHook, code, message, data);
            };
            mouseHook = SetWindowsHookEx(WH_MOUSE_LL, mouseHookProc, GetModuleHandle(null), 0);
        }

        public static void StopMouseMonitor()
        {
            if (mouseHook != IntPtr.Zero) { UnhookWindowsHookEx(mouseHook); mouseHook = IntPtr.Zero; }
            mouseHookProc = null;
        }

        public static void Execute(Plan plan, Rectangle area, Action cancelled)
        {
            if (plan == null) throw new ArgumentNullException("plan");
            if (plan.FileName!=null) throw new UserError("文件复制只支持独立指针。");
            if (plan.Action == "fill") throw new UserError("固定文档操作不使用系统键鼠。");
            if (cancelled != null) cancelled();
            if (plan.Action == "wait") { Sleep(plan.Ms, cancelled); return; }
            if (plan.Action == "watch" || plan.Action == "ask" || plan.Action == "done") return;
            if (plan.IsAnnotation) return;
            if (plan.HasPoint)
            {
                Point start = Coords.PointIn(area, plan.X, plan.Y);
                if (plan.Action == "move") { MoveCursor(start.X, start.Y); if (cancelled != null) cancelled(); }
                else if (plan.Action == "click" || plan.Action == "double_click" || plan.Action == "right_click")
                {
                    MoveCursor(start.X, start.Y);
                    if (cancelled != null) cancelled();
                    MouseClick(plan.Action == "right_click", plan.Action == "double_click", cancelled);
                }
                else if (plan.Action == "scroll")
                {
                    MoveCursor(start.X, start.Y);
                    if (cancelled != null) cancelled();
                    SendMouse(0, 0, plan.Delta * -120, MOUSEEVENTF_WHEEL);
                }
                else if (plan.Action == "drag")
                {
                    Point end = Coords.PointIn(area, plan.X2, plan.Y2);
                    MoveCursor(start.X, start.Y);
                    if (cancelled != null) cancelled();
                    SendMouse(0, 0, 0, MOUSEEVENTF_LEFTDOWN);
                    try
                    {
                        for (int i = 1; i <= 10; i++)
                        {
                            Sleep(12, cancelled);
                            if (cancelled != null) cancelled();
                            MoveCursor(start.X + (end.X - start.X) * i / 10, start.Y + (end.Y - start.Y) * i / 10);
                        }
                    }
                    finally { SendMouse(0, 0, 0, MOUSEEVENTF_LEFTUP); }
                    if (cancelled != null) cancelled();
                }
                return;
            }
            if (plan.Action == "type") { SendText(plan.Text, cancelled); return; }
            if (plan.Action == "key") { SendKey(plan.Key); return; }
            throw new UserError("不支持的动作。");
        }

        static void MoveCursor(int x, int y)
        {
            var area = VirtualScreen;
            int dx = (int)(((x - area.Left + .5) * 65536) / area.Width);
            int dy = (int)(((y - area.Top + .5) * 65536) / area.Height);
            SendMouse(dx, dy, 0, MOUSEEVENTF_MOVE | 0x8000 | 0x4000);
        }

        static void Sleep(int milliseconds, Action cancelled)
        {
            int left = milliseconds;
            while (left > 0)
            {
                if (cancelled != null) cancelled();
                int step = Math.Min(40, left);
                System.Threading.Thread.Sleep(step);
                left -= step;
            }
        }

        static void MouseClick(bool right, bool twice, Action cancelled)
        {
            uint down = right ? MOUSEEVENTF_RIGHTDOWN : MOUSEEVENTF_LEFTDOWN;
            uint up = right ? MOUSEEVENTF_RIGHTUP : MOUSEEVENTF_LEFTUP;
            SendMouse(0, 0, 0, down); SendMouse(0, 0, 0, up);
            if (twice) { Sleep(70, cancelled); if (cancelled != null) cancelled(); SendMouse(0, 0, 0, down); SendMouse(0, 0, 0, up); }
        }

        static void SendMouse(int dx, int dy, int data, uint flags)
        {
            lock (inputGate)
            {
                if ((flags & MOUSEEVENTF_LEFTDOWN) != 0) heldButtons |= 1;
                if ((flags & MOUSEEVENTF_RIGHTDOWN) != 0) heldButtons |= 2;
                if ((flags & MOUSEEVENTF_LEFTUP) != 0) heldButtons &= ~1;
                if ((flags & MOUSEEVENTF_RIGHTUP) != 0) heldButtons &= ~2;
            }
            SendMouseRaw(dx, dy, data, flags);
        }

        static void SendMouseRaw(int dx, int dy, int data, uint flags)
        {
            var item = new INPUT { Type = INPUT_MOUSE, Data = new InputUnion { Mouse = new MOUSEINPUT { dx = dx, dy = dy, mouseData = (uint)data, dwFlags = flags } } };
            Send(item);
        }

        static void SendKey(string key)
        {
            string[] parts = key.Split('+');
            int down = 0;
            try { while (down < parts.Length) { SendVirtual(parts[down], false); down++; } }
            finally { while (down > 0) SendVirtual(parts[--down], true); }
        }

        static void SendVirtual(string key, bool up)
        {
            ushort vk;
            switch (key)
            {
                case "tab": vk = 9; break; case "enter": vk = 13; break; case "escape": vk = 27; break;
                case "space": vk = 32; break; case "backspace": vk = 8; break; case "delete": vk = 46; break;
                case "left": vk = 37; break; case "up": vk = 38; break; case "right": vk = 39; break;
                case "down": vk = 40; break; case "home": vk = 36; break; case "end": vk = 35; break;
                case "pageup": vk = 33; break; case "pagedown": vk = 34; break;
                case "shift": vk = 160; break; case "ctrl": vk = 162; break; case "a": vk = 65; break; case "c": vk = 67; break;
                case "v": vk = 86; break; case "f": vk = 70; break; case "z": vk = 90; break; case "s": vk = 83; break;
                default: throw new UserError("未知按键。");
            }
            var input = new INPUT { Type = INPUT_KEYBOARD, Data = new InputUnion { Keyboard = new KEYBDINPUT { wVk = vk, dwFlags = up ? KEYEVENTF_KEYUP : 0 } } };
            Send(input);
            lock (inputGate) { if (up) heldKeys.Remove(vk); else heldKeys.Add(vk); }
        }

        static void SendText(string text, Action cancelled)
        {
            foreach (char c in text)
            {
                if (cancelled != null) cancelled();
                var down = new INPUT { Type = INPUT_KEYBOARD, Data = new InputUnion { Keyboard = new KEYBDINPUT { wScan = c, dwFlags = KEYEVENTF_UNICODE } } };
                var up = down; up.Data.Keyboard.dwFlags |= KEYEVENTF_KEYUP;
                Send(down); Send(up);
            }
        }

        static void Send(INPUT item)
        {
            var sent = SendInput(1, new[] { item }, Marshal.SizeOf(typeof(INPUT)));
            if (sent != 1) throw new UserError("Windows 拒绝输入注入，请检查权限级别。");
        }

        public static string ForegroundTitle() { return WindowTitle(GetForegroundWindow()); }
        public static string WindowTitle(IntPtr target)
        {
            IntPtr hwnd = GetAncestor(target, 2);
            var sb = new StringBuilder(256);
            GetWindowText(hwnd, sb, sb.Capacity);
            return sb.ToString();
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        static extern int GetWindowText(IntPtr hwnd, StringBuilder text, int max);
    }
}