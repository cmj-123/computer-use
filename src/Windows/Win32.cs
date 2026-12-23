using System;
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

        [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr hwnd, out RECT rect);
        [DllImport("user32.dll")] static extern bool ClientToScreen(IntPtr hwnd, ref POINT point);
        [DllImport("user32.dll")] static extern IntPtr GetDesktopWindow();
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern bool GetCursorPos(out POINT point);
        [DllImport("user32.dll")] static extern bool SetCursorPos(int x, int y);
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
        static POINT lastAutomationPoint;
        static DateTime lastAutomationAt = DateTime.MinValue;
        static int escapeCount;
        static DateTime lastEscape = DateTime.MinValue;
        public static event Action EscapePressed;
        public static event Action UserMouseActivity;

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
                    int key = Marshal.ReadInt32(data);
                    if (key == VK_ESCAPE)
                    {
                        DateTime now = DateTime.UtcNow;
                        if ((now - lastEscape).TotalMilliseconds > 800) escapeCount = 0;
                        lastEscape = now;
                        escapeCount++;
                        if (escapeCount >= 2)
                        {
                            escapeCount = 0;
                            var callback = EscapePressed;
                            if (callback != null) callback();
                        }
                    }
                }
                return CallNextHookEx(hook, code, message, data);
            };
            hook = SetWindowsHookEx(WH_KEYBOARD_LL, hookProc, GetModuleHandle(null), 0);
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
                    bool button = message.ToInt32() == WM_LBUTTONDOWN || message.ToInt32() == WM_RBUTTONDOWN || message.ToInt32() == WM_MBUTTONDOWN;
                    if (mouseDetector.Observe((info.flags & LLMHF_INJECTED) != 0, button, info.pt.X, info.pt.Y, DateTime.UtcNow))
                    {
                        var callback = UserMouseActivity;
                        if (callback != null) callback();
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
            if (cancelled != null) cancelled();
            if (plan.Action == "wait") { Sleep(plan.Ms, cancelled); return; }
            if (plan.Action == "watch" || plan.Action == "ask" || plan.Action == "done") return;
            if (plan.Action == "mark") return;
            if (plan.HasPoint)
            {
                Point start = Coords.PointIn(area, plan.X, plan.Y);
                if (plan.Action == "move") { MoveCursor(start.X, start.Y); if (cancelled != null) cancelled(); }
                else if (plan.Action == "click" || plan.Action == "double_click" || plan.Action == "right_click")
                {
                    MoveCursor(start.X, start.Y);
                    if (cancelled != null) cancelled();
                    MouseClick(plan.Action == "right_click", plan.Action == "double_click");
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
                    // Finish a drag atomically so a takeover cannot leave the left button held down.
                    Sleep(Math.Max(50, plan.Ms == 0 ? 120 : plan.Ms), null);
                    MoveCursor(end.X, end.Y);
                    SendMouse(0, 0, 0, MOUSEEVENTF_LEFTUP);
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
            lastAutomationPoint = new POINT { X = x, Y = y };
            lastAutomationAt = DateTime.UtcNow;
            SetCursorPos(x, y);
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

        static void MouseClick(bool right, bool twice)
        {
            uint down = right ? MOUSEEVENTF_RIGHTDOWN : MOUSEEVENTF_LEFTDOWN;
            uint up = right ? MOUSEEVENTF_RIGHTUP : MOUSEEVENTF_LEFTUP;
            SendMouse(0, 0, 0, down); SendMouse(0, 0, 0, up);
            if (twice) { System.Threading.Thread.Sleep(70); SendMouse(0, 0, 0, down); SendMouse(0, 0, 0, up); }
        }

        static void SendMouse(int dx, int dy, int data, uint flags)
        {
            var item = new INPUT { Type = INPUT_MOUSE, Data = new InputUnion { Mouse = new MOUSEINPUT { dx = dx, dy = dy, mouseData = (uint)data, dwFlags = flags } } };
            Send(item);
        }

        static void SendKey(string key)
        {
            string[] parts = key.Split('+');
            for (int i = 0; i < parts.Length - 1; i++) SendVirtual(parts[i], false);
            SendVirtual(parts[parts.Length - 1], false);
            SendVirtual(parts[parts.Length - 1], true);
            for (int i = parts.Length - 2; i >= 0; i--) SendVirtual(parts[i], true);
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
                case "ctrl": vk = 162; break; case "a": vk = 65; break; case "c": vk = 67; break;
                case "v": vk = 86; break; case "f": vk = 70; break; case "z": vk = 90; break; case "s": vk = 83; break;
                default: throw new UserError("未知按键。");
            }
            var input = new INPUT { Type = INPUT_KEYBOARD, Data = new InputUnion { Keyboard = new KEYBDINPUT { wVk = vk, dwFlags = up ? KEYEVENTF_KEYUP : 0 } } };
            Send(input);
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

        public static string ForegroundTitle()
        {
            IntPtr hwnd = GetForegroundWindow();
            var sb = new StringBuilder(256);
            GetWindowText(hwnd, sb, sb.Capacity);
            return sb.ToString();
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        static extern int GetWindowText(IntPtr hwnd, StringBuilder text, int max);
    }
}
