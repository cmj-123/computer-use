using System;
using System.Drawing;
using System.Runtime.InteropServices;
using NativeUia;

namespace ComputerUse
{
    // One instance per task. The only destinations for keystrokes are targets
    // explicitly bound by a click in this task. No global input fallback.
    internal sealed class IndependentInput
    {
        internal sealed class Destination
        {
            internal WindowSurface Surface;
            internal IntPtr Hwnd;
            internal Point Point;
            internal Point End;
            internal string Class;
            internal OfficeTarget WriteTarget;
            internal WindowSurface Drop;
            internal bool Covered
            {
                get { return Surface.Isolated && WindowSurface.GetAncestor(Win32.TargetWindow(Point),2) != Surface.Root; }
            }

            internal void Check()
            {
                if (!Surface.Matches() || !WindowSurface.IsWindowEnabled(Hwnd) ||
                    WindowSurface.Owner(Hwnd) != Surface.Pid || WindowSurface.Class(Hwnd) != Class ||
                    WindowSurface.GetAncestor(Hwnd,2) != Surface.Root || Surface.Hit(Point) != Hwnd)
                    throw new TargetChanged("目标已变化，正在重新观察");
            }
        }

        readonly bool allowCopy;
        readonly string task;
        internal IndependentInput(bool allowCopy=false,string task="") { this.allowCopy=allowCopy; this.task=task??""; }
        internal static bool ExplicitDrop(string request,string title)
        {
            if(String.IsNullOrWhiteSpace(title) || String.IsNullOrWhiteSpace(request)) return false;
            int at=request.IndexOf(title,StringComparison.OrdinalIgnoreCase);
            if(at<0) return false;
            string instruction=request.Remove(at,title.Length);
            const string verb=@"(?:拖放|拖动|拖到|拖入|拖进|拖拽|\bdrag\b|\bdrop\b)";
            return System.Text.RegularExpressions.Regex.IsMatch(instruction,verb,System.Text.RegularExpressions.RegexOptions.IgnoreCase)
                && !System.Text.RegularExpressions.Regex.IsMatch(instruction,@"(?:不要|(?<!分)别|禁止|无需|不|do not|don't)\s*"+verb,System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        }
        Destination focus;
        ControlTarget control;
        OfficeTarget office;
        IUIAutomation2 client;
        string clipboard;
        ExplorerTarget menu, copied;
        string caption="";
        public string Label { get { return caption!="" ? caption : office != null ? office.Label : control != null ? "输入框" : ""; } }
        internal string MenuFile { get { return menu!=null && !menu.IsFolder ? menu.Name : null; } }
        internal bool FileMenu { get {return menu!=null;} }
        public bool Bound { get { return focus != null; } }

        public void Reset()
        {
            focus = null;
            control = null;
            office = null;
            menu=null; caption="";
        }

        public string Hint
        {
            get
            {
                if (menu!=null)
                {
                    if(menu.IsFolder && copied==null) return "尚未复制任何文件，不能粘贴。请先 right_click 源文件。";
                    return "独立文件菜单已打开，不出现在截图中。"+menu.Name+" "+Label+
                        "。尚未执行该菜单项。核对目标后用 "+(menu.IsFolder?
                        @"{""action"":""key"",""key"":""ctrl+v""} 粘贴 "+copied.Name:
                        @"{""action"":""key"",""key"":""ctrl+c""} 复制")+"，禁止 click 菜单或文件列表。";
                }
                if(copied!=null && !Bound) return "任务内已复制 "+copied.Name+"，若尚未粘贴，请先 right_click 目标空白处，再 key ctrl+v。";
                return Bound ? "独立输入位置已定位到 " + Label + (office != null ? office.PositionHint : "") + "。请核对位置，正确即可直接 type，不必重复点击。"
                    : "独立输入位置尚未定位，请先 click 目标控件再 type。";
            }
        }

        public Destination Resolve(ScreenFrame frame, Plan plan, ControlMap controls=null)
        {
            if (!plan.HasPoint)
            {
                if (!Bound) throw new TargetChanged("先点击目标控件，再输入");
                if (frame.Surfaces != null)
                    foreach (var next in frame.Surfaces)
                        if (next.Handle == focus.Surface.Handle && next.Pid == focus.Surface.Pid &&
                            next.Root == focus.Surface.Root && next.Bounds == focus.Surface.Bounds &&
                            next.Kind == focus.Surface.Kind && next.Title == focus.Surface.Title)
                        {
                            var current = new Destination { Surface = next, Hwnd = focus.Hwnd, Point = focus.Point, Class = focus.Class };
                            current.Check();
                            return current;
                        }
                throw new TargetChanged("输入窗口已变化，请重新定位");
            }

            var image = Coords.PointIn(frame.Area, plan.X, plan.Y);
            if (frame.Surfaces != null)
                foreach (var surface in frame.Surfaces)
                {
                    if (!surface.Image.Contains(image)) continue;
                    // In a desktop frame the first rectangle is topmost. Never
                    // click through a closed window to whatever is behind it.
                    Point p = surface.Physical(image);
                    if (!surface.Matches()) break;
                    if (surface.Isolated && plan.Action == "click" && plan.Target != null && plan.Cell == null && plan.Anchor == null)
                    {
                        Point? snapped = ControlLookup.LocateByName(ref client, surface, plan.Target);
                        if (snapped.HasValue) p = snapped.Value;
                        else if (controls != null) p = controls.Adjust(surface.Handle, p, plan.Target);
                    }
                    if (plan.Action == "fill" && (!surface.Isolated || surface.Kind != (plan.Cell == null ? "_WwG" : "EXCEL7") ||
                        WindowSurface.DocumentPane(surface.Root) != surface.Handle))
                        throw new TargetChanged("直接填写仅支持固定的 Excel 空格或 Word 正文末尾");
                    if (plan.Cell != null)
                        p = OfficeTarget.Locate(WindowSurface.DocumentPane(surface.Root),p,plan.Cell);
                    if (plan.Anchor == "end")
                        p = OfficeTarget.DocumentEnd(WindowSurface.DocumentPane(surface.Root),p);
                    IntPtr hwnd = surface.Hit(p);
                    if (hwnd == IntPtr.Zero || Win32.OwnWindow(hwnd)) break;
                    var target = new Destination { Surface = surface, Point = p, Hwnd = hwnd, Class = WindowSurface.Class(hwnd) };
                    if (plan.Action == "drag")
                    {
                        Point end = Coords.PointIn(frame.Area,plan.X2,plan.Y2);
                        if (!surface.Image.Contains(end))
                        {
                            var drop=Array.Find(frame.Surfaces,s=>s.Image.Contains(end));
                            if (drop==null || !drop.Isolated || !surface.Isolated ||
                                surface.Kind!="CabinetWClass" || plan.FileName==null || !drop.Matches())
                                throw new TargetChanged("无法跨窗口拖动");
                            if(drop.Kind!="CabinetWClass" && !ExplicitDrop(task,drop.Title))
                                throw new TargetChanged("请指明拖放接收窗口的标题");
                            target.Drop=drop;
                            target.End=drop.Physical(end);
                        }
                        else target.End = surface.Physical(end);
                    }
                    target.Check();
                    if (plan.Action == "fill")
                    {
                        // Bind the exact target *before* fetching the verification
                        // frame. A later document switch also invalidates Insert.
                        try { target.WriteTarget = new OfficeTarget(surface.Handle,p,plan.Anchor); }
                        catch (COMException) { throw new TargetChanged("Office 正在忙，请重新定位"); }
                        catch (Microsoft.CSharp.RuntimeBinder.RuntimeBinderException)
                        { throw new TargetChanged("请定位到可编辑的 Office 区域"); }
                        if (plan.Cell != null && target.WriteTarget.Label != "Excel " + plan.Cell)
                            throw new TargetChanged("目标单元格已变化");
                    }
                    return target;
                }
            throw new TargetChanged("目标当前不可用，正在重新观察");
        }

        public void Execute(Destination target, Plan plan, Action interrupt,ShellTransfer.CommandMenu prepared=null)
        {
            Action check = delegate { interrupt(); target.Check(); interrupt(); };
            try
            {
                check();
                if (plan.Action == "move") return;
                if (!allowCopy && (plan.FileName!=null || menu!=null)) throw new TargetChanged("任务未要求复制文件");
                if (!plan.HasPoint)
                {
                    if (focus == null || target.Hwnd != focus.Hwnd) throw new TargetChanged("请重新定位");
                    if (menu!=null)
                    {
                        if (plan.Key=="ctrl+c" && !menu.IsFolder) { menu.Check(); copied=menu; caption="已复制文件"; }
                        else if (plan.Key=="ctrl+v" && menu.IsFolder && copied!=null)
                        { copied.CopyTo(menu,check); copied=null; caption="已粘贴文件"; }
                        else throw new TargetChanged("请选择可用菜单项");
                        menu=null; focus=null;
                    }
                    else if (office != null) office.Apply(plan,ref clipboard,check);
                    else if (control != null) { control.Apply(plan,ref clipboard,check,client,target.Surface); caption=""; }
                    else throw new TargetChanged("请点击要输入的位置");
                    return;
                }
                Reset();
                if (target.Drop!=null)
                {
                    var source=new ExplorerTarget(target.Surface,plan.FileName,target.Point);
                    if(target.Drop.Kind!="CabinetWClass")
                    {
                        source.DropTo(target.Drop,target.End,check);
                        caption="已投递 · 待核对";
                        return;
                    }
                    var dest=new ExplorerTarget(target.Drop,null,target.End);
                    source.CopyTo(dest,check);
                    caption="已拖放副本";
                    return;
                }
                if (plan.Action=="right_click")
                {
                    if (target.Surface.Kind=="CabinetWClass")
                    {
                        menu=new ExplorerTarget(target.Surface,plan.FileName,target.Point,allowCopy && copied==null);
                        if(!menu.IsFolder) menu.InspectMenu(check,prepared);
                        caption=menu.IsFolder?"菜单 · 粘贴":"系统菜单 · 复制";
                    }
                    else
                    {
                        control=ControlTarget.Click(ref client,target.Surface,target.Hwnd,target.Point,check,true);
                        caption="全选 复制 粘贴";
                    }
                    focus=target;
                    return;
                }
                if (plan.FileName!=null) throw new TargetChanged("拖放需要两个文件夹窗口");
                if (plan.Action == "fill")
                {
                    if (target.WriteTarget == null || !target.Surface.Isolated)
                        throw new TargetChanged("没有定位到固定文档");
                    target.WriteTarget.Insert(plan.Text,check);
                    office = target.WriteTarget;
                    focus = target;
                    return;
                }
                if (plan.Action == "scroll")
                {
                    if (WindowSurface.DocumentPane(target.Surface.Root) == IntPtr.Zero &&
                        ControlMotion.Execute(ref client,target.Surface,target.Point,target.Point,plan.Delta,check)) return;
                    check();
                    int packed = (target.Point.Y << 16) | (target.Point.X & 65535);
                    ControlTarget.Message(target.Hwnd,0x20a,(-120*plan.Delta)<<16,packed);
                    return;
                }
                if (plan.Action == "drag")
                {
                    if (ControlMotion.Execute(ref client,target.Surface,target.Point,target.End,0,check)) return;
                    throw new TargetChanged("此处不支持独立拖动，请使用可访问的滑块");
                }
                if (plan.Action != "click" && plan.Action != "double_click")
                    throw new TargetChanged("无法后台右击，请使用可见的按钮");
                if(BrowserTabs.Browser(target.Surface))
                {
                    if(client==null) client=ControlTarget.CreateClient();
                    if(BrowserTabs.Select(client,target.Surface,target.Point,check,plan.Target)) { caption="已选标签页"; return; }
                }
                IntPtr pane = WindowSurface.DocumentPane(target.Surface.Root);
                if (pane != IntPtr.Zero && WindowSurface.Rect(pane).Contains(target.Point))
                {
                    if (plan.Target != null) throw new TargetChanged("文档内请使用单元格地址或正文锚点");
                    office = new OfficeTarget(pane,target.Point,plan.Anchor);
                    if (plan.Cell != null && office.Label != "Excel " + plan.Cell)
                        throw new TargetChanged("工作表已变化，请重新确认格子位置");
                }
                else if (plan.Cell != null || plan.Anchor != null) throw new TargetChanged("无法定位文档区域");
                else
                    control = ControlTarget.Click(ref client,target.Surface,target.Hwnd,target.Point,check,false,plan.Target);
                if (office != null || control != null) focus = target;
            }
            catch (System.IO.IOException) { throw new TargetChanged("文件正在使用或目标已存在，未覆盖"); }
            catch (UnauthorizedAccessException) { throw new TargetChanged("应用拒绝了这次后台操作，先检查是否已经生效"); }
            catch (COMException) { throw new TargetChanged("应用忙或控件不可用，请先检查画面"); }
            catch (Microsoft.CSharp.RuntimeBinder.RuntimeBinderException)
            { throw new TargetChanged("请定位到可编辑的文档区域"); }
        }
    }
}
