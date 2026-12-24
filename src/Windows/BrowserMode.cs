using System;
using System.Text.RegularExpressions;
using NativeUia;

namespace ComputerUse
{
    // Only a user's mode instruction can change the launch switches. A page,
    // model response, quoted query or an unrelated mention of privacy cannot.
    internal static class BrowserMode
    {
        const string brand=@"(?:Microsoft\s+Edge|Edge|Chrome|谷歌浏览器|微软浏览器)";
        const string mode=@"(?:(?<private>无痕|隐身|隐私|私密|InPrivate|Incognito|private)|(?<normal>正常|常规|普通|非隐私|非无痕|normal|regular))";
        const string suffix=@"(?:浏览(?:器)?|模式|窗口|标签页|window|mode|browsing|tab)";
        static readonly Regex instruction=new Regex(
            @"(?<lead>^|[，,。；;]\s*|(?:请|帮我|麻烦|给我|先|改成|换成|切换到|换回|切回|改为|改|直接|再|就|还是|然后|并))"+
            @"(?<no>别|不要|禁止|不用|无需|不需要|不要再|别再|不|do not |don't |without )?\s*"+
            @"(?<verb>使用|用|打开|启动|开|新开|新建|在|通过|open |use |in )?\s*(?:一个|新的?|an? |the )?\s*"+
            @"(?:(?<brand>"+brand+@")\s*的?\s*)?"+mode+@"\s*(?:(?<suffix>"+suffix+@")\s*){0,2}(?<brand>"+brand+@")?(?:里|中)?",
            RegexOptions.IgnoreCase);
        static bool Applies(Match m)
        {
            return (m.Groups["suffix"].Success || m.Groups["brand"].Success ||
                Regex.IsMatch(m.Value,"incognito|inprivate|无痕|隐身",RegexOptions.IgnoreCase)) &&
                (m.Groups["no"].Success || m.Groups["verb"].Success || m.Groups["suffix"].Success ||
                    m.Groups["brand"].Success);
        }
        internal static bool? Requested(string task)
        {
            bool? choice=null;
            foreach(Match m in instruction.Matches(task??""))
                if(Applies(m)) choice=m.Groups["private"].Success && !m.Groups["no"].Success;
            return choice;
        }
        internal static string Plain(string task)
        {
            return instruction.Replace(task,m=>{
                if(!Applies(m)) return m.Value;
                if(m.Groups["no"].Success) return "";
                string name=m.Groups["brand"].Success?m.Groups["brand"].Value:"浏览器";
                return m.Groups["lead"].Value+m.Groups["verb"].Value+name;
            }).Trim(' ','，',',','。','；',';');
        }

        internal static bool Compatible(string task,bool priorPrivate)
        {
            var choice=Requested(task);
            return (!choice.HasValue || choice==priorPrivate) &&
                (!priorPrivate || choice==true || OpenIntent.SearchBrowser(task)==null);
        }
        internal static bool PrivateTitle(string title)
        {
            return Regex.IsMatch((title??"").Replace("\u200b",""), @"(?:^|\s[-–—]\s|[\[(（]|\s)(?:InPrivate|Incognito|私密浏览|隐私浏览|无痕模式|无痕窗口|隐身模式|隐身窗口|Private Browsing)(?:\s*[\])）])?(?:\s*[-–—]\s*(?:Microsoft Edge|Google Chrome|Mozilla Firefox))?\s*$",RegexOptions.IgnoreCase);
        }
        internal static bool? WindowMode(WindowSurface w)
        {
            if(!w.Kind.StartsWith("Chrome_WidgetWin") && w.Kind!="MozillaWindowClass") return false;
            if(PrivateTitle(w.Title)) return true;
            if(!w.Title.EndsWith("Google Chrome",StringComparison.OrdinalIgnoreCase) || !AppLaunch.IsApp(w,"chrome")) return false;
            // Chrome's Win32 title is identical in Incognito. Only read the
            // browser frame's accessibility label, never text inside the page.
            try
            {
                var client=ControlTarget.CreateClient();
                var root=client.ElementFromHandle(w.Root);
                if(root==null) return null;
                var frame=root.FindFirst(TreeScope.TreeScope_Children,client.CreatePropertyCondition(30012,"BrowserRootView"));
                if(frame==null || frame.CurrentProcessId!=w.Pid || String.IsNullOrEmpty(frame.CurrentName)) return null;
                return Regex.IsMatch(frame.CurrentName, @"Google Chrome\s*[(（](?:无痕|隐身|無痕|Incognito)[)）]$",RegexOptions.IgnoreCase);
            }
            catch(System.Runtime.InteropServices.COMException) {return null;}
            catch(UnauthorizedAccessException) {return null;}
        }
        internal static bool PrivateWindow(WindowSurface w) { return WindowMode(w)==true; }
        internal static bool MainWindow(WindowSurface w,string app)
        {
            // Translation bubbles and extension popups can have the same
            // owner and window class as the browser, but aren't tab hosts.
            return w.Kind.StartsWith("Chrome_WidgetWin") &&
                w.Title.Replace("\u200b","").EndsWith(app=="chrome"?"Google Chrome":"Microsoft Edge",StringComparison.OrdinalIgnoreCase) &&
                AppLaunch.IsApp(w,app);
        }
        internal static bool Accept(WindowSurface w,bool? mode,bool current)
        {
            if(w.Kind!="MozillaWindowClass" && (!w.Kind.StartsWith("Chrome_WidgetWin") ||
                !Regex.IsMatch(w.Title,@"Microsoft\u200b? Edge|Google Chrome|Chromium|Brave|浏览器",RegexOptions.IgnoreCase))) return true;
            return (current && mode==null) || WindowMode(w)==(mode==true);
        }
    }
}
