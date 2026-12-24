using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace ComputerUse
{
    internal sealed class WindowChoice : UserError
    {
        internal WindowChoice(string group) : base("有多个"+(group==""?"同名":group)+"窗口。请说标题里的几个字，或用“当前窗口”。") {}
    }

    internal static class AppRouter
    {
        internal static string Kind(string cls,string title)
        {
            if (cls=="CabinetWClass") return "文件夹";
            if (Regex.IsMatch(title,@"^(微信|WeChat|Weixin)$",RegexOptions.IgnoreCase)) return "微信";
            if (cls=="Notepad") return "记事本";
            if (cls=="ApplicationFrameWindow" && Regex.IsMatch(title,"^(计算器|Calculator)$",RegexOptions.IgnoreCase)) return "计算器";
            if (cls=="MSPaintApp" || cls=="Microsoft.Paint") return "画图";
            if (cls=="XLMAIN") return "Excel";
            if (cls=="OpusApp") return "Word";
            if (cls=="MozillaWindowClass" || (cls.StartsWith("Chrome_WidgetWin") &&
                Regex.IsMatch(title,@"Microsoft Edge|Google Chrome|Chromium|Brave|浏览器",RegexOptions.IgnoreCase))) return "浏览器";
            return "";
        }

        static string Suffix(string task,string title)
        {
            var parts=title.Split(new [] {" - "," — "," – "," | "},StringSplitOptions.None);
            if(parts.Length<2) return "";
            string app=parts.Last().Trim();
            if(app.Length<2 || app.Length>48) return "";
            int at=task.IndexOf(app,StringComparison.OrdinalIgnoreCase);
            return at>=0 && Regex.IsMatch(task.Substring(0,at),@"(?:在|用|到|从|看看|查看|打开|切换到|使用|\bin|\buse)\s*$",RegexOptions.IgnoreCase) ? app : "";
        }

        internal static int Rank(string task,string cls,string title)
        {
            if (String.IsNullOrWhiteSpace(title)) return -1;
            string kind=Kind(cls,title);
            string name=kind=="文件夹" ? Regex.Replace(title,@"\s+[-—–]\s+(文件资源管理器|File Explorer)$","",RegexOptions.IgnoreCase).TrimEnd('\\').Split('\\').Last() :
                title.Split(new [] {" - "," — "," – "},StringSplitOptions.None)[0].Trim();
            if(kind=="浏览器") name=Regex.Replace(name,@"\s+(?:和另外\s*\d+\s*个页面|and\s+\d+\s+(?:more|other)\s+(?:pages?|tabs?))$","",RegexOptions.IgnoreCase);
            if(kind=="微信" && task.Replace("企业微信","").IndexOf("微信",StringComparison.Ordinal)<0 && !Regex.IsMatch(task,"WeChat|Weixin",RegexOptions.IgnoreCase)) return -1;
            string brand="";
            if(kind=="浏览器")
            {
                brand=cls=="MozillaWindowClass"?"Firefox":Regex.IsMatch(title,"Microsoft Edge",RegexOptions.IgnoreCase)?"Edge":
                    Regex.IsMatch(title,"Google Chrome",RegexOptions.IgnoreCase)?"Chrome":"";
                if(brand!="" && Regex.IsMatch(task,@"\b(Edge|Chrome|Firefox)\b",RegexOptions.IgnoreCase|RegexOptions.ECMAScript) &&
                    !Regex.IsMatch(task,@"\b"+brand+@"\b",RegexOptions.IgnoreCase|RegexOptions.ECMAScript)) return -1;
            }
            if(title.Length>=2 && task.IndexOf(title,StringComparison.OrdinalIgnoreCase)>=0)
                return task.IndexOf(title,StringComparison.OrdinalIgnoreCase);
            if(kind=="Excel" || kind=="Word" || kind=="记事本")
                name=Regex.Replace(name.TrimStart('*','●',' '),@"\.(xlsx?|xlsm|docx?|txt|md|csv)$","",RegexOptions.IgnoreCase);
            int i=name.Length>=2 ? task.IndexOf(name,StringComparison.OrdinalIgnoreCase) : -1;
            if (i>=0) return i;
            if (kind=="浏览器")
            {
                if(brand!="")
                {
                    var explicitApp=Regex.Match(task,@"\b"+brand+@"\b",RegexOptions.IgnoreCase|RegexOptions.ECMAScript);
                    if(explicitApp.Success) return 100000+explicitApp.Index;
                }
                if(Regex.IsMatch(task,@"\b(Edge|Chrome|Firefox)\b",RegexOptions.IgnoreCase|RegexOptions.ECMAScript)) return -1;
            }
            if(kind=="微信")
            {
                var wechat=Regex.Match(task,@"(?<!企业)微信|\bWeChat\b|\bWeixin\b",RegexOptions.IgnoreCase);
                return wechat.Success ? 100000+wechat.Index : -1;
            }
            string alias=kind=="文件夹" ? "文件资源管理器|资源管理器|文件夹|Explorer" :
                kind=="浏览器" ? "浏览器|网页" : kind=="记事本"?"记事本|Notepad":kind=="画图"?"画图|Paint":kind=="计算器"?"计算器|Calculator":kind;
            if (alias=="")
            {
                var app=Suffix(task,title);
                return app=="" ? -1 : 100000+task.IndexOf(app,StringComparison.OrdinalIgnoreCase);
            }
            var match=Regex.Match(task,alias,RegexOptions.IgnoreCase);
            return match.Success ? 100000+match.Index : -1;
        }

        static string QualifiedTitle(WindowSurface w)
        {
            if(!w.Kind.StartsWith("Chrome_WidgetWin")) return w.Title;
            try
            {
                using(var p=System.Diagnostics.Process.GetProcessById((int)w.Pid))
                {
                    if(p.ProcessName=="msedge") return w.Title+" - Microsoft Edge";
                    if(p.ProcessName=="chrome") return w.Title+" - Google Chrome";
                }
            }
            catch(ArgumentException) {}
            catch(InvalidOperationException) {}
            catch(System.ComponentModel.Win32Exception) {}
            return w.Title;
        }

        internal static WindowSurface[] Discover(string task, WindowSurface[] bound, IEnumerable<WindowSurface> visible)
        {
            var result=bound.ToList();
            var mode=BrowserMode.Requested(task);
            var candidates=visible.Where(w=>!bound.Any(b=>b.Root==w.Root) && w.Title.Length>=3 && BrowserMode.Accept(w,mode,false))
                .Where(w=>{ int score=Rank(task,w.Kind,w.Title); return score>=0 && score<100000; }).ToArray();
            foreach(var w in candidates)
            {
                if(result.Count>=4) break;
                if(candidates.Count(c=>c.Title==w.Title)>1 || bound.Any(b=>b.Title==w.Title || Covers(task,b.Title,w.Title))) continue;
                var pane=WindowSurface.DocumentPane(w.Root);
                result.Add(pane==IntPtr.Zero?w:new WindowSurface(pane));
            }
            return result.ToArray();
        }

        internal static bool Covers(string task,string longer,string shorter)
        {
            if(longer.Length<=shorter.Length || shorter.Length<2 ||
                longer.IndexOf(shorter,StringComparison.OrdinalIgnoreCase)<0) return false;
            int pos=task.IndexOf(longer,StringComparison.OrdinalIgnoreCase);
            return pos>=0 && task.Remove(pos,longer.Length).IndexOf(shorter,StringComparison.OrdinalIgnoreCase)<0;
        }

        internal static bool RefersToCurrent(string task)
        {
            return Regex.IsMatch(task,@"(?:当前|这个|本|正在看[的]?|眼前[的]?|前台[的]?)\s*(?:窗口|应用|网页|页面|标签|文档|表格|文件夹|浏览器)|这一页|这个页面|^(?:请|帮我|请帮我)?(?:在这里|这里的|点击|单击|向上滚动|向下滚动)|\b(?:current|this|active) (?:window|page|tab|document)\b",RegexOptions.IgnoreCase);
        }

        // A reply can identify a window by a distinctive part of its title.
        // Only compare already matched candidates. Never scan arbitrary control values.
        internal static int Choose(string task, string[] titles, int origin, bool generic)
        {
            int at=task.LastIndexOf("\n用户补充 ",StringComparison.Ordinal);
            string cue=at<0 ? "" : task.Substring(at+6).Trim().TrimEnd('。','！','.');
            if(at<0)
            {
                var named=Regex.Match(task,@"[《“「""]([^》”」""]{2,48})[》”」""]\s*(?:的)?(?:页面|窗口|工作簿|文档|标签页|文件夹)");
                if(named.Success) cue=named.Groups[1].Value;
            }
            if(cue.Length>=2 && !RefersToCurrent(cue))
            {
                var matches=Enumerable.Range(0,titles.Length).Where(i=>titles[i].IndexOf(cue,StringComparison.OrdinalIgnoreCase)>=0).ToArray();
                return matches.Length==1 ? matches[0] : -1;
            }
            if(origin<0 || origin>=titles.Length) return -1;
            if(RefersToCurrent(at<0?task:cue) && Regex.IsMatch(at<0?task:cue,@"当前|这里|这个|这一页|正在看|眼前|前台|\b(current|this|active)\b",RegexOptions.IgnoreCase)) return origin;
            if(!generic || titles.Count(t=>t==titles[origin])!=1 ||
                Regex.IsMatch(task,@"另一个|另外|其他|其它|后台|所有|分别|全部|两个|对比|比较|发送|付款|删除|提交|覆盖|重命名|移动|转账|密码|登录|上传|发布|[《“「""]|(?:其他|别的)窗口")) return -1;
            return origin;
        }

        internal static WindowSurface[] Select(string task, IEnumerable<WindowSurface> windows, WindowSurface origin=null)
        {
            var mode=BrowserMode.Requested(task);
            bool useCurrent=RefersToCurrent(task);
            var available=windows.Where(w=>BrowserMode.Accept(w,mode,useCurrent && origin!=null && origin.Root==w.Root && origin.Pid==w.Pid)).ToArray();
            var current=origin==null ? null : available.FirstOrDefault(w=>w.Root==origin.Root && w.Pid==origin.Pid &&
                w.Kind==origin.Kind && w.Title==origin.Title && !WindowSurface.IsIconic(w.Root));
            var matches=available.Select(w=>new {Window=w,Title=QualifiedTitle(w)})
                .Select(x=>new { x.Window, Kind=Kind(x.Window.Kind,x.Title), Score=Rank(task,x.Window.Kind,x.Title) })
                .Select(x=>new {x.Window, Group=x.Kind!="" ? x.Kind : Suffix(task,x.Window.Title), x.Score})
                .Where(x=>x.Score>=0).OrderBy(x=>x.Score).ToList();
            matches=matches.Where(m=>!matches.Any(other=>Covers(task,other.Window.Title,m.Window.Title))).ToList();
            var result=new List<WindowSurface>();
            if(matches.Count==0 && current!=null && RefersToCurrent(task))
                return new[]{Pane(current)};
            foreach (var group in matches.GroupBy(x=>x.Score))
            {
                var item=group.First();
                if (item.Group!="" && item.Score>=100000 && matches.Any(x=>x.Score<100000 &&
                    x.Group==item.Group)) continue;
                var tied=group.Select(x=>x.Window).ToArray();
                if(item.Score>=100000 && tied.Any(w=>!WindowSurface.IsIconic(w.Root)))
                    tied=tied.Where(w=>!WindowSurface.IsIconic(w.Root)).ToArray();
                bool folderPair=item.Score>=100000 && tied.Length==2 && item.Window.Kind=="CabinetWClass" &&
                    ExplorerTarget.CopyRequested(task) && matches.All(x=>x.Score!=item.Score || x.Window.Kind=="CabinetWClass");
                if (tied.Length>1 && !folderPair)
                {
                    int index=Choose(task,tied.Select(w=>w.Title).ToArray(),Array.IndexOf(tied,current),item.Score>=100000);
                    if(index<0) throw new WindowChoice(item.Group);
                    tied=new[]{tied[index]};
                }
                if (result.Count+tied.Length>4) throw new UserError("一次最多操作四个窗口");
                result.AddRange(tied.Select(Pane));
            }
            return result.ToArray();
        }

        internal static WindowSurface Pane(WindowSurface w)
        {
            IntPtr pane=WindowSurface.DocumentPane(w.Root);
            return pane==IntPtr.Zero?w:new WindowSurface(pane);
        }

        internal static WindowSurface[] Resolve(string task, WindowSurface origin, IEnumerable<WindowSurface> launched)
        {
            var visible=WindowSurface.Visible(Win32.VirtualScreen,true,true);
            var selected=Select(task,visible,origin).ToList();
            foreach(var w in launched)
            {
                var kind=Kind(w.Kind,QualifiedTitle(w));
                if(selected.Any(s=>s.Root==w.Root || (kind!="" && kind==Kind(s.Kind,QualifiedTitle(s))))) continue;
                selected.Add(Pane(w));
            }
            if(selected.Count>4) throw new UserError("一次最多操作四个窗口");
            return selected.ToArray();
        }
    }
}
