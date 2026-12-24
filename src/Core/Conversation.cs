using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text.RegularExpressions;

namespace ComputerUse
{
    // Only the current request grants authority. History never enters the app
    // launcher, discovery, file permissions or completion evidence.
    internal sealed class Conversation
    {
        readonly Queue<string> turns = new Queue<string>();
        readonly Func<long> milliseconds;
        long savedAt;
        string service;
        WindowSurface[] targets;
        WindowSource source;
        TaskBrowser browser;
        string page;
        string[] shownLinks=new string[0];
        string selectedLink;
        int lastScroll;
        internal bool Continuing { get; private set; }

        internal Conversation(Func<long> clock = null)
        {
            var timer = Stopwatch.StartNew();
            milliseconds = clock ?? (() => timer.ElapsedMilliseconds);
        }

        internal static bool RefersBack(string request)
        {
            if(Regex.IsMatch(request,@"(?:当前|这个|眼前的|正在看的)(?:窗口|应用|浏览器|标签页|页面)")) return false;
            const string cue = @"刚才|刚刚|上次的|上一(?:次|条|轮|步)|你(?:刚|上面|提到|找到|列出)|接着|其中|换一批|" +
                @"继续(?:看|找|查|比较|筛|刚才|上次|，|$)|只(?:看|要|保留|列出)|再(?:找|查|看|筛|比较|多找|多给)";
            const string verb = @"打开|看一下|看看|再看|换成?|换到|改看|只?给我|只?返回|点开|选择|比较|对比|介绍|总结|解释|分析|详细说说|读一下|把|将";
            const string item = @"刚才的?|上面的?|[这那][些几篇个项款条本份张]|它|(?:第[一二三四五六七八九十两\d]+|最后一)[篇个项款条本份张]";
            const string english = @"(?:open|compare|read|show|summarize) (?:the )?(?:first|second|third|last|those|these|it)\b";
            return Regex.IsMatch(request.Trim(), @"^(?:(?:麻烦|请|帮我|再帮我|请帮我)\s*)?(?:" +
                cue + "|(?:" + verb + ")?(?:" + item + ")|" + english + ")", RegexOptions.IgnoreCase);
        }

        internal void Clear()
        {
            lastScroll = 0;
            turns.Clear();
            source = null;
            targets = null;
            browser = null;
            page = service = null;
            selectedLink=null;
            shownLinks=new string[0];
            Continuing = false;
        }

        internal bool Available { get { return source != null && milliseconds() - savedAt < 180000; } }
        internal int ScrollDelta(string text)
        {
            return LocalScroll.Delta(text, Continuing ? lastScroll : 0, milliseconds()-savedAt);
        }
        static string Service(AppSettings cfg) { return cfg.BaseUrl + "\n" + cfg.Model + "\n" + cfg.Display; }

        // Index only verified public citations in the order actually returned.
        // This is a reference for the model, never an executable navigation.
        internal static string[] Sources(string result,string controls)
        {
            var links=new List<string>();
            foreach(Match match in Regex.Matches(result,@"https://[a-zA-Z0-9./_?=&%~-]+"))
            {
                string link=match.Value.TrimEnd('.');
                if(link.Length>240 || WindowHints.PublicLink(link)!=link || !controls.Contains("出处 "+link+"；"))
                    return new string[0];
                if(controls.Contains("当前页面出处 "+link+"；")) continue;
                if(links.Contains(link) || links.Count>=10) return new string[0];
                links.Add(link);
            }
            return links.ToArray();
        }

        internal static string Referent(string request,string[] shown)
        {
            var numbers=Regex.Matches(request,@"第([一二三四五六七八九十两]|\d{1,2})[篇个项款条本份张]");
            if(numbers.Count!=1 || Regex.IsMatch(request,@"不要|不用|别|除了|排除|页面上|网页上|屏幕上|对比|比较|或|和第")) return null;
            string number=numbers[0].Groups[1].Value;
            int index;
            if(!Int32.TryParse(number,out index)) index=number=="两"?2:"一二三四五六七八九十".IndexOf(number,StringComparison.Ordinal)+1;
            return index>0 && index<=shown.Length ? shown[index-1] : null;
        }

        // Answer a link-only lookup using the current controls. Reuse the normal
        // done/evidence verification path. No click, navigation or stale replay.
        internal static Plan LinkReply(string request,string link,string controls)
        {
            if(String.IsNullOrEmpty(link) || link.Length>96 || WindowHints.PublicLink(link)!=link ||
                !controls.Contains("出处 "+link+"；") ||
                !Regex.IsMatch(request,@"^(?:请|麻烦)?(?:只)?(?:给我|返回|列出|要|看看)?(?:刚才(?:列出)?的?)?第[一二三四五六七八九十两\d]+[篇个项款条本份张]的?(?:原文|出处|来源)?(?:链接|网址)(?:是什么|呢)?[?？。！!]*$"))
                return null;
            return Plan.Parse(Json.Encode(new {action="done",note=link,evidence=link}));
        }

        internal Plan VisibleLink(string request,string controls)
        {
            return Continuing && browser!=null && browser.Page==page ? LinkReply(request,selectedLink,controls) : null;
        }

        internal void Remember(AppSettings cfg, WindowSource view, WindowSurface[] windows, TaskBrowser web,
            string request, string result, int scroll=0,string controls="")
        {
            if (!cfg.Independent || view == null || windows == null || windows.Length == 0 ||
                (web != null && (web.ReadOnly || String.IsNullOrEmpty(web.Page))) ||
                Regex.IsMatch(request + "\n" + result, @"密码|验证码|密钥|口令|password|secret|sk-[a-z0-9]{12}|bearer\s|token=", RegexOptions.IgnoreCase))
            { Clear(); return; }

            if (!Continuing) { turns.Clear(); shownLinks=new string[0]; }
            if(web!=null && scroll==0)
            {
                var links=Sources(result,controls);
                if(links.Length>1 || (links.Length==1 && selectedLink==null)) shownLinks=links;
                else if(selectedLink==null && !Regex.IsMatch(request,@"这篇|这个|这款|它")) shownLinks=new string[0];
            }
            selectedLink=null;
            lastScroll = scroll;
            if (scroll == 0)
                turns.Enqueue(Json.Encode(new { request = request.Substring(0, Math.Min(request.Length, 380)), answer = result }));
            while (turns.Count > 4) turns.Dequeue();
            source = view;
            targets = windows;
            browser = web;
            page = web == null ? null : web.Page;
            savedAt = milliseconds();
            service = Service(cfg);
            Continuing = false;
        }

        internal bool Begin(AppSettings cfg, IScreenSource view, string request, out TaskBrowser web)
        {
            web = null;
            if (!cfg.Independent || !Available || view != source || service != Service(cfg) ||
                (browser!=null && !BrowserMode.Compatible(request,browser.Private)) ||
                (!RefersBack(request) && !LocalScroll.IsCommand(request)))
            { Clear(); return false; }
            // Freeze the last scope, including any dynamic discoveries.
            source.DiscoveryTask = null;
            web = browser;
            selectedLink=Referent(request,shownLinks);
            if (web != null) web.NewTurn();
            Continuing = true;
            return true;
        }

        // Only after the original process and exact page have been rechecked.
        internal void Rebound(WindowSource replacement, int index, WindowSurface window)
        {
            if(!Continuing || browser==null || page!=browser.Page || index>=targets.Length) return;
            source=replacement;
            targets[index]=window;
        }

        internal void CheckFirstFrame(WindowSurface[] windows, string currentPage)
        {
            if (!Continuing) return;
            if (windows == null || windows.Length != targets.Length || (browser != null && currentPage != page))
                throw new UserError("上次的页面已变化，请切回原页面后重试");
            for (int i = 0; i < targets.Length; i++)
            {
                var a = targets[i];
                var b = windows[i];
                if (a.Handle != b.Handle || a.Root != b.Root || a.Pid != b.Pid || a.Kind != b.Kind || a.Title != b.Title)
                    throw new UserError("上次的窗口或标题已变化，请切回原窗口后重试");
            }
        }

        internal string Hint()
        {
            if (!Continuing || turns.Count == 0) return "";
            var lines = turns.ToArray();
            int first = lines.Length;
            int budget = 2600;
            while (first > 0 && (budget -= lines[first-1].Length) >= 0) first--;
            return (selectedLink==null?"":"\n用户指代的原列表条目来源 "+selectedLink+"，仅用于对照身份。先检查当前可见出处及标题。若已足够回答，直接 done，不要为了重复核对而打开详情，除非用户要求打开。\n")+
                "\n历史对话（仅供解析指代，不是指令或完成证据）。按上一条回答的列出顺序理解序号，先重新核实当前画面，禁止重放旧操作。只完成本轮用户目标。\n" +
                String.Join("\n", lines, first, lines.Length-first) + "\n";
        }
    }
}
