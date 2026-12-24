using System;
using System.Drawing;
using System.Text;
using System.Threading;
using NativeUia;

namespace ComputerUse
{
    internal static class BrowserTabs
    {
        internal static bool Browser(WindowSurface s)
        {
            return s.Isolated && (s.Kind=="MozillaWindowClass" || s.Kind.StartsWith("Chrome_WidgetWin"));
        }
        static IUIAutomationElementArray All(IUIAutomation2 client,WindowSurface s)
        {
            var root=client.ElementFromHandle(s.Root);
            return root.FindAll(TreeScope.TreeScope_Descendants,client.CreatePropertyCondition(30003,50019));
        }
        static IUIAutomationSelectionItemPattern Tab(IUIAutomationElement item,WindowSurface s,Rectangle document)
        {
            if(item.CurrentProcessId!=s.Pid || item.CurrentIsOffscreen!=0 || item.CurrentIsEnabled==0 ||
                item.CurrentIsPassword!=0) return null;
            var r=WindowHints.Box(item);
            if(r.Width<10 || r.Height<8 || !s.Bounds.IntersectsWith(r) || document.IntersectsWith(r)) return null;
            return item.GetCurrentPattern(10010) as IUIAutomationSelectionItemPattern;
        }
        internal static string Hints(IUIAutomation2 client,WindowSurface s,Rectangle document,Func<Point,string> xy,TaskBrowser task=null)
        {
            var list=All(client,s);
            var text=new StringBuilder();
            for(int i=0;i<Math.Min(20,list.Length) && text.Length<480;i++)
            {
                var item=list.GetElement(i);
                var pattern=Tab(item,s,document);
                if(pattern==null) continue;
                bool selected=pattern.CurrentIsSelected!=0;
                if(task!=null && !task.TaskTab(item.GetRuntimeId(),selected)) continue;
                var r=WindowHints.Box(item);
                string name=(item.CurrentName??"").Replace("\r"," ").Replace("\n"," ");
                text.Append(selected?"当前标签":"可切换标签").Append(name.Substring(0,Math.Min(name.Length,40)))
                    .Append(xy(new Point(r.Left+r.Width/2,r.Top+r.Height/2))).Append("；");
            }
            return text.ToString();
        }
        internal static bool IsTab(IUIAutomation2 client,WindowSurface s,Point point,Rectangle document)
        {
            var items=All(client,s);
            for(int i=0;i<items.Length;i++)
            {
                var node=items.GetElement(i);
                if(WindowHints.Box(node).Contains(point) && Tab(node,s,document)!=null) return true;
            }
            return false;
        }
        internal static bool Select(IUIAutomation2 client,WindowSurface s,Point point,Action check,string target)
        {
            var doc=WindowHints.Content(client,s);
            if(doc==null) return false;
            var box=WindowHints.Box(doc);
            if(box.Contains(point)) return false;
            var items=All(client,s);
            IUIAutomationSelectionItemPattern selected=null;
            for(int i=0;i<items.Length;i++)
            {
                var node=items.GetElement(i);
                if(!WindowHints.Box(node).Contains(point)) continue;
                var pattern=Tab(node,s,box);
                if(pattern==null) continue;
                if(selected!=null) throw new TargetChanged("标签位置重叠");
                ControlTarget.VerifyName(target,node.CurrentName,40);
                selected=pattern;
            }
            if(selected==null) return false;
            check();
            if(selected.CurrentIsSelected!=0) return true;
            selected.Select();
            for(int i=0;i<20;i++)
            {
                if(selected.CurrentIsSelected!=0) return true;
                Thread.Sleep(24);
            }
            throw new TargetChanged("浏览器未确认标签切换，请核对当前页面");
        }
    }
}
