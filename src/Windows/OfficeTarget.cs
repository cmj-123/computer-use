using System;
using System.Drawing;
using System.Runtime.InteropServices;

namespace ComputerUse
{
    // Office's native object model binds an on-screen point to one worksheet
    // cell / insertion range. Never select, activate, use SendKeys or clipboard.
    internal sealed class OfficeTarget
    {
        [DllImport("oleacc.dll")]
        static extern int AccessibleObjectFromWindow(IntPtr hwnd, uint id, ref Guid iid,
            [MarshalAs(UnmanagedType.IDispatch)] out object window);
        [DllImport("user32.dll")] static extern uint GetDpiForWindow(IntPtr hwnd);

        static object Window(IntPtr pane)
        {
            object obj;
            var iid = new Guid("00020400-0000-0000-C000-000000000046");
            if (AccessibleObjectFromWindow(pane,0xfffffff0,ref iid,out obj) != 0 || obj == null)
                throw new TargetChanged("无法读取 Office 窗口");
            return obj;
        }

        readonly IntPtr pane;
        readonly Point location;
        readonly bool excel;
        readonly bool explicitPoint;
        readonly int row, column;
        readonly string identity;
        int offset, length;
        object expected;
        public readonly string Label;
        public string PositionHint { get { return excel ? "" : offset == length-1 ? "（文档末尾）" : "（正文中间，追加请先 key end）"; } }

        // Keep the original screenshot and the sheet in agreement. A cell
        // reference never authorizes scrolling to or editing a hidden range.
        public static Point Locate(IntPtr hwnd, Point point, string address)
        {
            Rectangle bounds = WindowSurface.Rect(hwnd);
            if (WindowSurface.Class(hwnd) != "EXCEL7" || !bounds.Contains(point) || !Plan.ValidCell(address))
                throw new TargetChanged("请把单元格坐标定位在工作表内");
            try
            {
                dynamic window = Window(hwnd);
                dynamic target = window.ActiveSheet.Range[address];
                double x = (double)target.Left + (double)target.Width/2;
                double y = (double)target.Top + (double)target.Height/2;
                double scale = (double)GetDpiForWindow(hwnd)/72 * Convert.ToDouble(window.Zoom)/100;
                for (int attempt = 0; attempt < 3 && bounds.Contains(point); attempt++)
                {
                    dynamic current = window.RangeFromPoint(point.X,point.Y);
                    if (current == null) break;
                    if ((string)current.Address[false,false] == address) return point;
                    double dx = x - ((double)current.Left + (double)current.Width/2);
                    double dy = y - ((double)current.Top + (double)current.Height/2);
                    if (Math.Abs(dx*scale) > bounds.Width || Math.Abs(dy*scale) > bounds.Height) break;
                    point.Offset((int)Math.Round(dx*scale),(int)Math.Round(dy*scale));
                }
            }
            catch (COMException) { }
            catch (Microsoft.CSharp.RuntimeBinder.RuntimeBinderException) { }
            throw new TargetChanged("未定位到可见单元格 " + address + "，请检查行列");
        }

        internal static Point DocumentEnd(IntPtr hwnd,Point point)
        {
            Rectangle area = WindowSurface.Rect(hwnd);
            if (WindowSurface.Class(hwnd) != "_WwG" || !area.Contains(point))
                throw new TargetChanged("请把追加位置定位到 Word 文档区域");
            try
            {
                dynamic window = Window(hwnd);
                dynamic doc = window.Document;
                int end = (int)doc.Content.End-1;
                int x=0,y=0,width=0,height=0;
                window.GetPoint(ref x,ref y,ref width,ref height,doc.Range(end,end));
                var result = new Point(x,y+height/2);
                if (area.Contains(result)) return result;
            }
            catch (COMException) { }
            catch (Microsoft.CSharp.RuntimeBinder.RuntimeBinderException) { }
            throw new TargetChanged("请先滚动到 Word 文档末尾");
        }

        public OfficeTarget(IntPtr hwnd, Point point, string anchor = null)
        {
            pane = hwnd;
            location = point;
            excel = WindowSurface.Class(hwnd) == "EXCEL7";
            explicitPoint = anchor == "point";
            if (excel && anchor != null) throw new TargetChanged("正文锚点仅适用于 Word");
            dynamic window = Window(hwnd);
            dynamic range = window.RangeFromPoint(point.X,point.Y);
            if (range == null) throw new TargetChanged("请定位到文档正文或单元格");
            if (excel)
            {
                dynamic sheet = window.ActiveSheet;
                identity = SheetIdentity(sheet);
                row = (int)range.Row;
                column = (int)range.Column;
                if ((long)range.CountLarge != 1 || (bool)range.MergeCells) throw new TargetChanged("需要单个未合并单元格");
                expected = range.Value2;
                Label = "Excel " + (string)range.Address[false,false];
            }
            else
            {
                dynamic doc = window.Document;
                identity = (string)doc.FullName;
                if ((int)range.StoryType != 1) throw new TargetChanged("请定位到 Word 正文");
                length = (int)doc.Content.End;
                offset = anchor == "end" ? length-1 : Math.Max(0,Math.Min(length-1,(int)range.Start));
                // RangeFromPoint snaps to a nearby character boundary. At a
                // trailing run of spaces keep the separators before the text.
                int remaining = length-1-offset;
                if (!explicitPoint && remaining > 0 && remaining <= 32)
                {
                    string tail = (string)doc.Range(offset,length-1).Text;
                    if (tail != null && tail.Trim(' ','\t','\u3000').Length == 0) offset = length-1;
                }
                expected = Context(doc, offset, length);
                Label = "Word 正文";
            }
        }

        static string Context(dynamic doc, int position, int end)
        {
            return (string)doc.Range(Math.Max(0,position-16),Math.Min(end,position+16)).Text;
        }
        static string SheetIdentity(dynamic sheet)
        {
            return (string)sheet.Parent.FullName + "\n" + (string)sheet.Name;
        }

        public static bool SafeLiteral(string value)
        {
            if (String.IsNullOrWhiteSpace(value)) return false;
            return "=+-@".IndexOf(value.TrimStart()[0]) < 0;
        }

        public void Apply(Plan plan, ref string clipboard, Action check)
        {
            if (plan.Action == "type") { Insert(plan.Text,check); return; }
            if (plan.Key == "ctrl+c" && excel) { clipboard = Convert.ToString(expected); return; }
            if (plan.Key == "ctrl+v" && !String.IsNullOrEmpty(clipboard)) { Insert(clipboard,check); return; }
            if (plan.Key == "enter")
            {
                if (!excel) Insert("\r",check);
                return;
            }
            if (!excel && plan.Key == "space") { Insert(" ",check); return; }
            if (!excel && plan.Key == "end")
            {
                dynamic doc = Window(pane);
                doc = doc.Document;
                if ((string)doc.FullName != identity || (int)doc.Content.End != length)
                    throw new TargetChanged("文档已变化");
                offset = length-1;
                expected = Context(doc,offset,length);
                return;
            }
            throw new TargetChanged("文档中请直接点击目标位置后输入");
        }

        public void Insert(string text, Action check)
        {
            dynamic window = Window(pane);
            if (excel)
            {
                dynamic sheet = window.ActiveSheet;
                if (SheetIdentity(sheet) != identity) throw new TargetChanged("工作表已切换");
                dynamic here = window.RangeFromPoint(location.X,location.Y);
                if (here == null || (int)here.Row != row || (int)here.Column != column)
                    throw new TargetChanged("单元格位置已改变");
                dynamic range = sheet.Cells[row,column];
                if (!Object.Equals(expected,(object)range.Value2) || (bool)range.HasFormula || (bool)range.MergeCells)
                    throw new TargetChanged("目标格已改变或含公式");
                if (expected != null && Convert.ToString(expected).Length != 0)
                    throw new TargetChanged("请使用空白单元格");
                if (!SafeLiteral(text)) throw new TargetChanged("独立模式只写入普通文本或数字");
                check();
                range.Value2 = text.Length > 1 && text[0] == '0' ? "'" + text : text;
                expected = range.Value2;
                if (Convert.ToString(expected) != text)
                    throw new TargetChanged("Excel 已自动转换内容，请先核对单元格");
            }
            else
            {
                dynamic doc = window.Document;
                if (!explicitPoint && offset != length-1)
                    throw new TargetChanged("位于正文中间，追加请用 click 加 anchor=end；如需在中间插入请指定 anchor=point");
                if ((string)doc.FullName != identity || (int)doc.Content.End != length ||
                    !Object.Equals(expected,(object)Context(doc,offset,length)) || (bool)doc.ReadOnly)
                    throw new TargetChanged("Word 文档已变化");
                dynamic range = doc.Range(offset,offset);
                check();
                range.InsertAfter(text);
                if ((string)range.Text != text) throw new TargetChanged("Word 返回内容不一致，请先核对文档");
                offset = (int)range.End;
                length = (int)doc.Content.End;
                expected = Context(doc,offset,length);
            }
        }
    }

    internal sealed class TargetChanged : Exception
    {
        public TargetChanged(string message) : base(message) { }
    }
}
