using System;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using NativeUia;

namespace ComputerUse
{
    // A logical insertion point, independent of the system focus and clipboard.
    // Keep the user's existing selection intact except for the instant of a
    // native edit. Re-read before committing, never replace a changed field.
    internal sealed class ControlTarget
    {
        const int Invoke = 10000, Value = 10002, SelectionItem = 10010, Toggle = 10015;
        const int Edit = 50004, CheckBox = 50002, Radio = 50013, TabItem = 50019;
        const int WmGetText = 13, WmGetTextLength = 14, EmGetSel = 0xb0, EmSetSel = 0xb1, EmReplaceSel = 0xc2;
        const int MaxField = 32767;
        readonly IntPtr edit;
        readonly IUIAutomationElement element;
        readonly IUIAutomationValuePattern value;
        readonly int[] runtime;
        readonly Point point;
        readonly int process;
        string expected;
        int start, end;

        [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr hwnd, int index);
        [DllImport("user32.dll", EntryPoint="SendMessageTimeoutW", CharSet=CharSet.Unicode)]
        static extern IntPtr Send(IntPtr hwnd, int msg, IntPtr w, IntPtr l, int flags, int timeout, out IntPtr result);
        [DllImport("user32.dll", EntryPoint="SendMessageTimeoutW", CharSet=CharSet.Unicode)]
        static extern IntPtr Read(IntPtr hwnd, int msg, IntPtr w, StringBuilder text, int flags, int timeout, out IntPtr result);
        [DllImport("user32.dll", EntryPoint="SendMessageTimeoutW", CharSet=CharSet.Unicode)]
        static extern IntPtr Write(IntPtr hwnd, int msg, IntPtr w, string text, int flags, int timeout, out IntPtr result);

        internal static long Message(IntPtr hwnd, int id, int w, int l)
        {
            IntPtr result;
            if (Send(hwnd,id,(IntPtr)w,(IntPtr)l,0x22,500,out result) == IntPtr.Zero)
                throw new TargetChanged("控件未响应，请检查画面");
            return result.ToInt64();
        }

        static bool IsEdit(string kind)
        {
            kind = kind.ToLowerInvariant();
            return kind == "edit" || kind.StartsWith("richedit") || kind.StartsWith("windowsforms10.edit.") ||
                   kind.StartsWith("windowsforms10.richedit");
        }

        static void CheckEdit(IntPtr hwnd)
        {
            if (!IsEdit(WindowSurface.Class(hwnd)) || (GetWindowLong(hwnd,-16) & (0x20 | 0x800)) != 0 ||
                Message(hwnd,0xd2,0,0) != 0) throw new TargetChanged("无法写入受保护或只读输入框");
        }

        static string ReadField(IntPtr hwnd)
        {
            CheckEdit(hwnd);
            long length = Message(hwnd,WmGetTextLength,0,0);
            if (length < 0 || length > MaxField) throw new TargetChanged("当前文本过长，请选择较短的输入区");
            var text = new StringBuilder((int)length+1);
            IntPtr result;
            if (Read(hwnd,WmGetText,(IntPtr)text.Capacity,text,0x22,500,out result) == IntPtr.Zero ||
                result.ToInt64() != text.Length) throw new TargetChanged("无法核对输入框");
            return text.ToString();
        }

        ControlTarget(IntPtr native, Point point)
        {
            edit = native;
            expected = ReadField(edit);
            start = end = expected.Length;
            // EM_CHARFROMPOS in a classic EDIT takes packed client coordinates.
            // RichEdit uses a different pointer-based message, never send that
            // across processes. Its virtual caret starts at the end.
            if (expected.Length != 0 && WindowSurface.Class(edit).IndexOf("rich",StringComparison.OrdinalIgnoreCase) < 0 &&
                WindowSurface.ScreenToClient(edit,ref point))
            {
                long pos = Message(edit,0xd7,0,(point.Y << 16) | (point.X & 65535));
                start = end = Math.Min((int)(pos & 65535),expected.Length);
            }
        }

        ControlTarget(IUIAutomationElement field, Point hit)
        {
            element = field;
            point = hit;
            process = field.CurrentProcessId;
            runtime = field.GetRuntimeId();
            value = field.GetCurrentPattern(Value) as IUIAutomationValuePattern;
            if (value == null || value.CurrentIsReadOnly != 0 || runtime == null)
                throw new TargetChanged("输入区不支持后台写入");
            expected = value.CurrentValue ?? "";
            if (expected.Length > MaxField) throw new TargetChanged("输入区过长");
            start = end = expected.Length;
        }

        internal static IUIAutomation2 CreateClient()
        {
            var client = (IUIAutomation2)new CUIAutomation8();
            client.AutoSetFocus = 0;
            client.ConnectionTimeout = 700;
            client.TransactionTimeout = 750;
            if (client.AutoSetFocus != 0) throw new TargetChanged("控件不支持独立操作");
            return client;
        }

        internal static void VerifyName(string expectedName, string actual, int requiredLimit = 0)
        {
            string name = (actual ?? "").Replace('\n',' ').Replace('\r',' ').Trim();
            if (expectedName == null)
            {
                if (name.Length > 0 && name.Length <= requiredLimit)
                    throw new TargetChanged("未提供具名控件的 target，未点击。请按画面提供完整名称和中心坐标");
                return;
            }
            if (String.Equals(expectedName, name, StringComparison.Ordinal)) return;
            string expected = NormalizeName(expectedName), received = NormalizeName(name);
            if (expected.Length > 0 && String.Equals(expected, received, StringComparison.Ordinal)) return;
            throw new TargetChanged("落点控件名称与目标不符，未点击，请核对名称和中心坐标");
        }

        // Treat spacing, full-width ASCII and a trailing shortcut suffix such
        // as "保存(S)" as the same caption. Real differences ("保存" vs
        // "保存并发送") still fail verification.
        internal static string NormalizeName(string value)
        {
            if (value == null) return "";
            var full = new StringBuilder(value.Length);
            foreach (char original in value)
            {
                char c = original;
                if (c == '\n' || c == '\r' || c == '\t') c = ' ';
                else if (c >= '\uFF01' && c <= '\uFF5E') c = (char)(c - 0xFEE0);
                full.Append(c);
            }
            string text = full.ToString().Trim();
            for (int pass = 0; pass < 3; pass++)
            {
                text = text.TrimEnd();
                if (!(text.EndsWith(")", StringComparison.Ordinal) || text.EndsWith("）", StringComparison.Ordinal))) break;
                char close = text[text.Length - 1] == ')' ? ')' : '）';
                char open = close == ')' ? '(' : '（';
                int depth = 0, start = -1;
                for (int i = text.Length - 1; i >= 0; i--)
                {
                    if (text[i] == close) depth++;
                    else if (text[i] == open)
                    {
                        depth--;
                        if (depth == 0) { start = i; break; }
                    }
                }
                if (start <= 0 || text.Length - start - 1 > 8) break;
                text = text.Substring(0, start).TrimEnd();
            }
            var compact = new StringBuilder(text.Length);
            foreach (char c in text)
                if (!Char.IsWhiteSpace(c)) compact.Append(Char.ToLowerInvariant(c));
            return compact.ToString().TrimEnd('：', ':', '.', '。', '·', '-', '—');
        }

        internal static ControlTarget Click(ref IUIAutomation2 client, WindowSurface surface, IntPtr hwnd, Point point, Action check,bool editOnly=false,string target=null)
        {
            string cls = WindowSurface.Class(hwnd);
            if (IsEdit(cls))
            {
                CheckEdit(hwnd);
                if (target != null)
                {
                    if (client == null) client = CreateClient();
                    VerifyName(target,client.ElementFromHandle(hwnd).CurrentName);
                }
                return new ControlTarget(hwnd,point);
            }
            if (cls.Equals("Button",StringComparison.OrdinalIgnoreCase) ||
                cls.StartsWith("WindowsForms10.BUTTON.",StringComparison.OrdinalIgnoreCase))
            {
                if (editOnly) throw new TargetChanged("此处没有编辑菜单");
                if (client == null) client = CreateClient();
                VerifyName(target,client.ElementFromHandle(hwnd).CurrentName,50);
                check();
                Message(hwnd,0xf5,0,0);
                return null;
            }
            if (client == null) client = CreateClient();
            foreach (var node in ControlPath.At(client,surface,point,4,check))
            {
                if (node.CurrentProcessId != surface.Pid || node.CurrentIsEnabled == 0 || node.CurrentIsPassword != 0 ||
                    node.CurrentIsOffscreen != 0) break;
                var rect = node.CurrentBoundingRectangle;
                if (!Rectangle.FromLTRB(rect.left,rect.top,rect.right,rect.bottom).Contains(point)) break;
                int type = node.CurrentControlType;
                if (type == Edit) { VerifyName(target,node.CurrentName); return new ControlTarget(node,point); }
                if (editOnly) continue;
                IUIAutomationInvokePattern invoke = null;
                IUIAutomationSelectionItemPattern select = null;
                IUIAutomationTogglePattern toggle = null;
                if (type == CheckBox) toggle = node.GetCurrentPattern(Toggle) as IUIAutomationTogglePattern;
                if (type == Radio || type == TabItem || type == 50007 || type == 50024)
                    select = node.GetCurrentPattern(SelectionItem) as IUIAutomationSelectionItemPattern;
                if (toggle == null && select == null) invoke = node.GetCurrentPattern(Invoke) as IUIAutomationInvokePattern;
                if (invoke == null && select == null && toggle == null) continue;
                ControlPath.Confirm(client,surface,point,node,check);
                VerifyName(target,node.CurrentName,type==50000 || type==50005 ? 50 : 0);
                check();
                if (toggle != null) toggle.Toggle();
                else if (select != null) select.Select();
                else invoke.Invoke();
                return null;
            }
            throw new TargetChanged("该位置不支持后台点击，请定位到可交互的控件");
        }

        void ValidateElement()
        {
            var rect = element.CurrentBoundingRectangle;
            if (element.CurrentIsPassword != 0 || element.CurrentIsEnabled == 0 || element.CurrentIsOffscreen != 0 ||
                element.CurrentProcessId != process || !Rectangle.FromLTRB(rect.left,rect.top,rect.right,rect.bottom).Contains(point) ||
                !runtime.SequenceEqual(element.GetRuntimeId()) || value.CurrentIsReadOnly != 0 ||
                expected != (value.CurrentValue ?? "")) throw new TargetChanged("输入区已变化，请重新定位");
        }

        internal void Apply(Plan plan, ref string clipboard, Action check, IUIAutomation2 client, WindowSurface surface)
        {
            if (edit != IntPtr.Zero)
            {
                if (expected != ReadField(edit)) throw new TargetChanged("输入内容已变化，请重新定位");
            }
            else ValidateElement();

            string insert = plan.Text;
            if (plan.Action == "key")
            {
                switch (plan.Key)
                {
                    case "ctrl+a": start = 0; end = expected.Length; return;
                    case "ctrl+c": clipboard = expected.Substring(start,end-start); return;
                    case "ctrl+v": insert = clipboard; break;
                    case "home": start = end = 0; return;
                    case "end": start = end = expected.Length; return;
                    case "left": start = end = start == end ? Before(expected,start) : start; return;
                    case "right": start = end = start == end ? After(expected,end) : end; return;
                    case "backspace": if (start == end) start = Before(expected,start); insert = ""; break;
                    case "delete": if (start == end) end = After(expected,end); insert = ""; break;
                    case "space": insert = " "; break;
                    case "enter":
                        if (edit == IntPtr.Zero || (GetWindowLong(edit,-16) & 4) == 0)
                            throw new TargetChanged("请直接点击提交按钮");
                        insert = "\r\n"; break;
                    default: throw new TargetChanged("此快捷键需要前台焦点，请改用控件");
                }
            }
            if (insert == null) throw new TargetChanged("独立剪贴板为空");
            string result = expected.Remove(start,end-start).Insert(start,insert);
            if (result.Length > MaxField) throw new TargetChanged("内容超出输入区长度");
            if (edit != IntPtr.Zero)
            {
                long selection = Message(edit,EmGetSel,0,0);
                check();
                Message(edit,EmSetSel,start,end);
                try
                {
                    check();
                    IntPtr status;
                    if (Write(edit,EmReplaceSel,(IntPtr)1,insert,0x22,750,out status) == IntPtr.Zero)
                        throw new TargetChanged("未收到写入反馈，请先核对画面");
                }
                finally
                {
                    if (selection != -1) Message(edit,EmSetSel,(int)(selection & 65535),(int)((selection >> 16) & 65535));
                }
                expected = ReadField(edit);
            }
            else
            {
                ControlPath.Confirm(client,surface,point,element,check);
                ValidateElement();
                check();
                value.SetValue(result);
                expected = value.CurrentValue ?? "";
                // Browser accessibility providers may publish the new value
                // on a later renderer tick. Poll the same element, never retype.
                for (int i=0; i<12 && expected!=result; i++)
                {
                    check();
                    System.Threading.Thread.Sleep(22);
                    expected=value.CurrentValue??"";
                }
            }
            if (expected != result) throw new TargetChanged("应用改变了输入内容，请检查最新画面");
            start = end = start + insert.Length;
        }

        internal static int Before(string text, int at)
        {
            if (at <= 0) return 0;
            return at >= 2 && (Char.IsSurrogatePair(text,at-2) || (text[at-2] == '\r' && text[at-1] == '\n')) ? at-2 : at-1;
        }
        internal static int After(string text, int at)
        {
            if (at >= text.Length) return text.Length;
            return at+1 < text.Length && (Char.IsSurrogatePair(text,at) || (text[at] == '\r' && text[at+1] == '\n')) ? at+2 : at+1;
        }
    }
}
