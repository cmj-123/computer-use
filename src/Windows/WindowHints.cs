using System;
using System.Drawing;
using System.Text;
using System.Text.RegularExpressions;
using NativeUia;

namespace ComputerUse
{
    internal static class WindowHints
    {
        internal static Rectangle Box(IUIAutomationElement e)
        {
            var r=e.CurrentBoundingRectangle;
            return Rectangle.FromLTRB(r.left,r.top,r.right,r.bottom);
        }

        internal static IUIAutomationElement Content(IUIAutomation2 client,WindowSurface s)
        {
            bool files=s.Kind=="CabinetWClass";
            if (!files && !s.Kind.StartsWith("Chrome_WidgetWin") && s.Kind!="MozillaWindowClass") return null;
            var root=client.ElementFromHandle(s.Root);
            var nodes=root.FindAll(TreeScope.TreeScope_Descendants,client.CreatePropertyCondition(30003,files?50008:50030));
            IUIAutomationElement best=null; long largest=0;
            for(int i=0;i<nodes.Length;i++)
            {
                var n=nodes.GetElement(i);
                if(n.CurrentProcessId!=s.Pid || n.CurrentIsOffscreen!=0 || n.CurrentIsEnabled==0) continue;
                var r=Rectangle.Intersect(Box(n),s.Bounds);
                long area=(long)r.Width*r.Height;
                if(area>largest) { largest=area; best=n; }
            }
            return best;
        }

        internal static IUIAutomationElement Dialog(IUIAutomation2 client,WindowSurface s,IUIAutomationElement doc)
        {
            if(doc==null || !BrowserTabs.Browser(s)) return null;
            var windows=doc.FindAll(TreeScope.TreeScope_Descendants,client.CreatePropertyCondition(30003,50032));
            IUIAutomationElement modal=null;
            for(int i=0;i<windows.Length;i++)
            {
                var item=windows.GetElement(i);
                if(item.CurrentIsOffscreen!=0 || item.CurrentProcessId!=s.Pid || !Box(doc).Contains(Box(item))) continue;
                if(modal!=null) return null;
                modal=item;
            }
            return modal;
        }

        internal static bool SameWindows(ScreenFrame a,ScreenFrame b)
        {
            if(a.Surfaces==null || b.Surfaces==null || a.Surfaces.Length!=b.Surfaces.Length) return false;
            for(int i=0;i<a.Surfaces.Length;i++)
            {
                var x=a.Surfaces[i]; var y=b.Surfaces[i];
                if(x.Handle!=y.Handle || x.Pid!=y.Pid || x.Bounds!=y.Bounds || x.Title!=y.Title || x.Image!=y.Image) return false;
            }
            return true;
        }

        internal static string Prices(string name)
        {
            return Regex.Replace(name,@"[￥¥]\s*(\d+(?:,\d{3})*)(?:\s*[.．]\s*(\d{1,2})(?!\d))?",
                m=>"¥"+m.Groups[1].Value.Replace(",","")+(m.Groups[2].Success?"."+m.Groups[2].Value:""));
        }
        internal static string PublicLink(string value)
        {
            Uri url;
            if(!TaskBrowser.Address(value,out url) || url.AbsolutePath.Length>95 ||
                !System.Text.RegularExpressions.Regex.IsMatch(url.AbsolutePath,@"^/[\w./-]*$")) return "";
            string id=System.Text.RegularExpressions.Regex.Match(url.Query,@"[?&]id=(\d{1,20})(?:&|$)").Groups[1].Value;
            if(url.Query.Length>0 && id=="") return "";
            return url.GetLeftPart(UriPartial.Path)+(id==""?"":"?id="+id);
        }
        internal static string Describe(ScreenFrame frame,Action check,out bool complete,bool reading=false,TaskBrowser browser=null,ControlMap controls=null)
        {
            complete=true;
            if(frame.Surfaces==null) return "";
            var text=new StringBuilder();
            IUIAutomation2 client=null;
            foreach(var s in frame.Surfaces)
            {
                if(!s.Isolated || s.Kind=="EXCEL7" || s.Kind=="_WwG") continue;
                bool regular=s.Kind!="CabinetWClass" && !BrowserTabs.Browser(s);
                if(regular && controls==null) continue;
                check();
                try
                {
                    if(!s.Matches()) { complete=false; continue; }
                    if(client==null) client=ControlTarget.CreateClient();
                    Func<Point,string> xy=p=>" x="+Coords.Scale(p.X-s.Bounds.X+s.Image.Left,frame.Area.Width)+" y="+Coords.Scale(p.Y-s.Bounds.Y+s.Image.Top,frame.Area.Height);
                    if(regular)
                    {
                        string desktop=controls.Desktop(client,s,xy,check);
                        if(s.Matches()) text.Append(desktop); else complete=false;
                        continue;
                    }
                    var root=Content(client,s);
                    if(root==null) { complete=false; continue; }
                    var box=Rectangle.Intersect(Box(root),s.Bounds);
                    var taskBrowser=browser!=null && browser.Window.Root==s.Root?browser:null;
                    string tabs=BrowserTabs.Browser(s)?BrowserTabs.Hints(client,s,box,xy,taskBrowser):"";
                    string currentLink="";
                    if(taskBrowser!=null)
                    {
                        string url=TaskBrowser.DocumentAddress(root);
                        browser.ObservedPage(url);
                        currentLink=PublicLink(url);
                    }
                    bool files=s.Kind=="CabinetWClass";
                    var hint=new StringBuilder("\n"+s.Label+" 控件中心（整图千分比）：");
                    hint.Append(tabs);
                    var modal=Dialog(client,s,root);
                    if(modal==null && currentLink.Length>0) hint.Append("当前页面出处 ").Append(currentLink).Append("；");
                    if(modal!=null)
                    {
                        root=modal;
                        box=Box(modal);
                        hint.Append("网页对话框覆盖正文，仅核对弹窗。");
                        var icons=modal.FindAll(TreeScope.TreeScope_Descendants,client.CreatePropertyCondition(30003,50026));
                        for(int k=0;k<Math.Min(icons.Length,24);k++)
                        {
                            var icon=icons.GetElement(k);
                            var r=Box(icon);
                            if(icon.CurrentIsOffscreen==0 && icon.CurrentIsEnabled!=0 && icon.CurrentProcessId==s.Pid &&
                                r.Width>=8 && r.Width<=140 && r.Height>=8 && r.Height<=140 && box.Contains(r) &&
                                icon.GetCurrentPattern(10000)!=null)
                                hint.Append("可点击图标（按截图判断用途，无名称省略target）").Append(xy(new Point(r.Left+r.Width/2,r.Top+r.Height/2))).Append("；");
                        }
                    }
                    var blank=new Point(box.Left+box.Width*3/4,box.Top+box.Height*4/5);
                    bool empty=files;
                    IUIAutomationCacheRequest cache=null;
                    if(reading && !files)
                    {
                        // Fetch geometry and flags with the enumeration instead
                        // of crossing the browser process for each property.
                        cache=client.CreateCacheRequest();
                        foreach(int property in new[]{30001,30002,30010,30019,30022})
                            cache.AddProperty(property);
                    }
                    foreach(int kind in files?new[]{50007}:new[]{50004,50000,50005,50020})
                    {
                        int start=hint.Length;
                        var condition=client.CreatePropertyCondition(30003,kind);
                        // Bound work by visible nodes, not by a prefix of the
                        // document. Deep scrolls can have thousands above them.
                        if(reading && !files)
                            condition=client.CreateAndCondition(condition,client.CreatePropertyCondition(30022,false));
                        var items=cache==null?root.FindAll(TreeScope.TreeScope_Descendants,condition):
                            root.FindAllBuildCache(TreeScope.TreeScope_Descendants,condition,cache);
                        if(items.Length>48) empty=false;
                        for(int i=0;i<Math.Min(reading && !files ? 96 : 48,items.Length);i++)
                        {
                            check();
                            var n=items.GetElement(i);
                            if(cache!=null ?
                                n.CachedProcessId!=s.Pid || n.CachedIsOffscreen!=0 || n.CachedIsEnabled==0 || n.CachedIsPassword!=0 :
                                n.CurrentProcessId!=s.Pid || n.CurrentIsOffscreen!=0 || n.CurrentIsEnabled==0 || n.CurrentIsPassword!=0) continue;
                            var bounds=cache==null?n.CurrentBoundingRectangle:n.CachedBoundingRectangle;
                            var full=Rectangle.FromLTRB(bounds.left,bounds.top,bounds.right,bounds.bottom);
                            var r=Rectangle.Intersect(box,full);
                            if(r.Width<4 || r.Height<4) continue;
                            if(kind==50020 && !box.Contains(full)) continue;
                            if(r.Contains(blank)) empty=false;
                            if(hint.Length-start>(files?950:kind==50005?(reading?3400:1450):kind==50020?(reading?2800:1200):360)) break;
                            string name=(n.CurrentName??"").Replace("\n"," ").Replace("\r"," ");
                            if(reading && kind==50005) name=Prices(name);
                            if(reading && kind==50020 && name.Trim().Length<2) continue;
                            hint.Append(kind==50007?"文件项":kind==50004?"输入框":kind==50000?"按钮":kind==50020?"可见文字":"链接")
                                .Append(name.Substring(0,Math.Min(name.Length,kind==50020?140:50))).Append(xy(new Point(r.Left+r.Width/2,r.Top+r.Height/2))).Append("；");
                            if(reading && kind==50005 && name.Length>5 && modal==null)
                            {
                                var value=n.GetCurrentPattern(10002) as IUIAutomationValuePattern;
                                string link=value==null?"":PublicLink(value.CurrentValue);
                                if(link.Length>0) hint.Append("出处 ").Append(link).Append("；");
                                var price=Regex.Match(name,@"¥\d+(?:\.\d{1,2})?");
                                if(price.Success) hint.Append("标价 ").Append(price.Value).Append("；");
                            }
                        }
                    }
                    if(empty) hint.Append("列表空白区").Append(xy(blank));
                    if(s.Matches()) text.Append(hint); else complete=false;
                }
                catch(System.Runtime.InteropServices.COMException) { complete=false; client=null; }
                catch(UnauthorizedAccessException) { complete=false; client=null; }
                catch(TargetChanged) { complete=false; client=null; }
                catch(InvalidCastException) { complete=false; client=null; }
            }
            return text.ToString();
        }
    }
}
