using System;
using System.Collections.Generic;
using System.Drawing;
using System.Text;
using System.Text.RegularExpressions;
using NativeUia;

namespace ComputerUse
{
    // Geometry belongs only to the observation used for this model decision.
    // A small miss can be corrected locally, never across surfaces or other controls.
    internal sealed class ControlMap
    {
        sealed class Item
        {
            internal IntPtr Window;
            internal Rectangle Box;
            internal string Name;
        }
        readonly List<Item> items=new List<Item>();

        internal void Add(IntPtr window, Rectangle box, string name)
        {
            items.Add(new Item {Window=window,Box=box,Name=name});
        }

        internal Point Adjust(IntPtr window, Point point, string name)
        {
            if(String.IsNullOrWhiteSpace(name)) return point;
            Item found=null;
            foreach(var item in items)
            {
                if(item.Window!=window) continue;
                if(item.Box.Contains(point)) return point;
                if(name!=item.Name) continue;
                if(found!=null) return point;
                found=item;
            }
            if(found==null) return point;
            var box=found.Box;
            int margin=Math.Max(6,Math.Min(28,Math.Min(box.Width,box.Height)/2));
            if(!Rectangle.Inflate(box,margin,margin).Contains(point)) return point;
            var center=new Point(box.Left+box.Width/2,box.Top+box.Height/2);
            foreach(var item in items)
                if(item!=found && item.Window==window && item.Box.Contains(center)) return point;
            return center;
        }

        internal static string SafeLabel(string name)
        {
            if(String.IsNullOrWhiteSpace(name) || name.Length>50 ||
                Regex.IsMatch(name,@"[\p{C}@]|://|www\.|密码|验证码|密钥|令牌|sk-|bearer|token|secret|pass(word|code)|api.?key|\d{6}",RegexOptions.IgnoreCase)) return "";
            return name.Trim();
        }

        // Fetch visible actionable controls in a single UIA call. Do not request
        // ValuePattern, contents of edits, passwords or arbitrary static text.
        internal string Desktop(IUIAutomation2 client,WindowSurface s,Func<Point,string> xy,Action check)
        {
            var root=client.ElementFromHandle(s.Handle);
            if(root==null || root.CurrentProcessId!=s.Pid) return "";
            var condition=client.CreatePropertyCondition(30003,50000);
            foreach(int type in new[]{50004,50002,50013,50019,50005})
                condition=client.CreateOrCondition(condition,client.CreatePropertyCondition(30003,type));
            condition=client.CreateAndCondition(condition,client.CreatePropertyCondition(30022,false));
            var cache=client.CreateCacheRequest();
            foreach(int property in new[]{30001,30002,30003,30010,30019,30022}) cache.AddProperty(property);
            var nodes=root.FindAllBuildCache(TreeScope.TreeScope_Descendants,condition,cache);
            var hint=new StringBuilder();
            bool bounded=nodes.Length<=64;
            for(int i=0;i<Math.Min(64,nodes.Length);i++)
            {
                check();
                var n=nodes.GetElement(i);
                if(n.CachedProcessId!=s.Pid || n.CachedIsOffscreen!=0 || n.CachedIsEnabled==0 || n.CachedIsPassword!=0) continue;
                var raw=n.CachedBoundingRectangle;
                var box=Rectangle.FromLTRB(raw.left,raw.top,raw.right,raw.bottom);
                if(box.Width<5 || box.Height<5 || !s.Bounds.Contains(box)) continue;
                int type=n.CachedControlType;
                string label=type==50004?"":SafeLabel(n.CurrentName);
                if(bounded) Add(s.Handle,box,label);
                if(hint.Length>=850 || (type!=50004 && label.Length==0)) continue;
                hint.Append(type==50004?"输入框（省略target）":type==50002?"复选框":type==50013?"单选框":
                    type==50019?"标签":type==50005?"链接":"按钮").Append(label)
                    .Append(xy(new Point(box.Left+box.Width/2,box.Top+box.Height/2))).Append("；");
            }
            return hint.Length==0?"":"\n"+s.Label+" 控件中心（整图千分比） "+hint;
        }
    }
}
