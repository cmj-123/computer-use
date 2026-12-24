using System;
using System.Diagnostics;
using System.Net.Http;
using System.Linq;
using System.Net;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using NativeUia;

namespace ComputerUse
{
    // Only retain a local identity for the last task window. A matching browser
    // process alone is insufficient: it may also own the user's personal tabs.
    internal sealed class BrowserSession
    {
        readonly string profile;
        internal BrowserSession(string profile=null) { this.profile=profile; }
        internal TaskBrowser Create(string app,string request)
        {
            return new TaskBrowser(app,profile,BrowserMode.Requested(request)==true,this);
        }
        internal IntPtr Root;
        internal uint Pid;
        internal long Started;
        internal string Page;
    }

    internal sealed class TaskBrowser
    {
        readonly string exe, arguments, app;
        readonly BrowserSession session;
        readonly string profile;
        internal readonly bool Private;
        internal WindowSurface Window;
        internal const string Cite="按用户要求的字段核对。只要列表、标题、价格或链接时，先从当前列表逐项配对可见信息和出处，条目足够就直接 done。不要为了额外的摘要、正文或未要求的字段离开列表。信息不足才滚动、换来源或看详情。给出具体条目时，若有出处字段，每条单独一行，原样复制对应的完整 https 链接放在行末。标价必须用 ¥ 数字，保留小数，不得混用不同条目的价格与链接。不得自行拼接链接。evidence 优先逐字复制该结果当前可见链接中的唯一编号，不要复制跨行、有高亮或含省略号的长标题。\n";
        internal static int ResultLimit(string request)
        {
            // An ordinal ("第二篇") identifies one result, not a list length.
            var matches=Regex.Matches(request,@"(?:只(?:需(?:要)?|要|给我|列出|保留|选|挑)|最多(?:给我|列出|保留)?|仅(?:需|要|列出|保留)?)\s*([1-9一二三四五六七八九两])\s*(?:篇|款|条|项|本|个)");
            if(matches.Count==0) return 0;
            char value=matches[matches.Count-1].Groups[1].Value[0];
            return value=='两'?2:Char.IsDigit(value)?value-'0':"一二三四五六七八九".IndexOf(value)+1;
        }
        internal static string CheckReport(Plan plan,string controls,string request="",string verified="")
        {
            if(plan.Evidence.Length<2) return "需要逐字引用可见结果的短标题或编号";
            if(Regex.IsMatch(request,@"(?:给出|附上?|列出|包含|带上|和|及|与|返回|提供|要有)[^，,。！？\n]{0,12}(?:链接|网址)|\b(?:with|include|give|and)\s+(?:the\s+)?(?:links?|urls?)\b",RegexOptions.IgnoreCase) &&
                !Regex.IsMatch(request,@"(?:不要|无需|不用|不含|不附)[^，,。！？\n]{0,6}(?:链接|网址)") &&
                !plan.Note.Contains("https://"))
                return "用户要求提供链接，请逐条给出能核实的完整出处网址。没有可见出处时换来源或 ask";
            if(!controls.Contains("出处 https://")) return "";
            bool found=false;
            var entries=new System.Collections.Generic.HashSet<string>();
            foreach(string row in plan.Note.Split(new[]{'\r','\n','；'},StringSplitOptions.RemoveEmptyEntries))
            {
                var links=Regex.Matches(row,@"https://[a-zA-Z0-9./_?=&%~-]+");
                var prices=Regex.Matches(WindowHints.Prices(row),@"¥\d+(?:\.\d+)?");
                if(prices.Count>0 && links.Count!=1) return "请把每条标价及对应出处链接写在同一行";
                foreach(Match link in links)
                {
                    string marker="出处 "+link.Value.TrimEnd('.')+"；";
                    int pos=controls.IndexOf(marker,StringComparison.Ordinal);
                    if(pos>=0)
                    {
                        if(!controls.Contains("当前页面"+marker)) entries.Add(marker);
                        found=true;
                        foreach(Match price in prices)
                        {
                            string label="标价 "+price.Value+"；";
                            if(!controls.Substring(pos+marker.Length).StartsWith(label,StringComparison.Ordinal))
                                return "标价与该条目不符，请核对小数和对应链接";
                        }
                    }
                    else if(!String.IsNullOrEmpty(verified) &&
                        verified.IndexOf(link.Value.TrimEnd('.'),StringComparison.OrdinalIgnoreCase)>=0)
                    {
                        // A link verified on an earlier page of the same task
                        // was recorded in the task state as a non-sensitive fact.
                        found=true;
                    }
                    else return "链接与当前可见出处或本任务已核实记录不符，请逐字复制或省略未验证的链接";
                }
            }
            int limit=ResultLimit(request);
            if(limit>0 && entries.Count>limit) return "最新要求最多 "+limit+" 条，删除多余候选及其链接，不要在备注中额外列举";
            return !found && controls.Contains("；标价 ¥") ? "请提供当前可见条目对应的出处及标价" : "";
        }
        internal bool ReadOnly {get{return arguments==null;}}
        long processStart;
        internal string Page {get; private set;}
        internal void NewTurn()
        {
            visited.Clear();
            seen.Clear();
            dismissed.Clear();
            lastPage=Restrictions="";
            Reconsider=true;
        }
        // Compare the complete HTTPS page locally without retaining its query.
        internal static string PageKey(string value)
        {
            Uri url;
            if(!Uri.TryCreate(value,UriKind.Absolute,out url) || url.Scheme!="https" ||
                url.UserInfo.Length!=0 || !url.IsDefaultPort) return null;
            using(var hash=System.Security.Cryptography.SHA256.Create())
                return Convert.ToBase64String(hash.ComputeHash(System.Text.Encoding.UTF8.GetBytes(url.AbsoluteUri)));
        }
        internal void ObservedPage(string value)
        {
            Page=PageKey(value);
            if(session!=null && Window!=null && !Private && Page!=null)
            {
                session.Root=Window.Root;
                session.Pid=Window.Pid;
                session.Started=processStart;
                session.Page=Page;
            }
        }
        internal bool OnPage(string value) { return Page!=null && Page==PageKey(value); }

        internal bool Lost
        {
            get {return !ReadOnly && Window!=null && WindowSurface.Owner(Window.Root)!=Window.Pid;}
        }

        // Never pick an arbitrary tab with the same title from a personal browser.
        internal WindowSurface Replacement()
        {
            if(!Lost || Page==null || processStart==0) return null;
            try
            {
                using(var process=Process.GetProcessById((int)Window.Pid))
                    if(process.StartTime.ToUniversalTime().Ticks!=processStart) return null;
                var candidates=WindowSurface.Visible(Win32.VirtualScreen,true)
                    .Where(w=>w.Pid==Window.Pid && w.Kind==Window.Kind && w.Bounds.Width>400 && BrowserMode.WindowMode(w)==Private &&
                        PageKey(Current(w))==Page && w.Matches()).Take(2).ToArray();
                return candidates.Length==1 ? candidates[0] : null;
            }
            catch(ArgumentException) {return null;}
            catch(InvalidOperationException) {return null;}
            catch(System.ComponentModel.Win32Exception) {return null;}
        }
        internal TaskBrowser(WindowSurface selected) { Window=selected; Private=BrowserMode.PrivateWindow(selected); }
        internal const string ReadingHint=@"已限定在用户选择的浏览器内只读核对，可滚动。若当前结果已符合目标，请直接 done，note 列出若干具体条目、可见标价或作者、对应出处链接，不要包含私人信息。evidence 逐字引用可见条目中有区分度的原文片段。无法核实时 ask，不执行交易。
";
        readonly System.Collections.Generic.HashSet<string> visited=new System.Collections.Generic.HashSet<string>();
        readonly System.Collections.Generic.Dictionary<string,int> seen=new System.Collections.Generic.Dictionary<string,int>();
        string lastPage="";
        internal bool Reconsider {get;private set;}
        internal static bool LoginRequired(string text)
        {
            return text!=null && Regex.IsMatch(text,@"扫码登录|扫码安全登录|密码登录|短信登录|请先登录|登录后查看|请输入验证码|sign in to continue",RegexOptions.IgnoreCase);
        }
        internal string Restrictions="";
        readonly System.Collections.Generic.HashSet<string> dismissed=new System.Collections.Generic.HashSet<string>();
        readonly System.Collections.Generic.HashSet<string> knownTabs=new System.Collections.Generic.HashSet<string>();
        string activeTab;
        internal void ResetTab() { activeTab=null; }
        internal bool TaskTab(int[] identity,bool selected)
        {
            if(identity==null || identity.Length==0) return selected;
            string id=String.Join(".",identity);
            if(!selected) return knownTabs.Contains(id);
            if(activeTab!=null && activeTab!=id)
                throw new UserError("任务窗口切换了标签页，已停止读取。切回原页后请重试。");
            knownTabs.Add(id);
            activeTab=id;
            return true;
        }
        internal void Clicked(bool tab=false)
        {
            ResetTab();
            if(!tab && lastPage.EndsWith(" (弹窗)")) dismissed.Add(lastPage);
        }
        internal string Observe(string title,string controls)
        {
            string key=(Page??"")+Regex.Replace(title,@" 和另外 \d+ 个页面| and \d+ more pages?","")+
                (controls.Contains("网页对话框覆盖正文")?" (弹窗)":"");
            int count;
            seen.TryGetValue(key,out count);
            seen[key]=++count;
            Reconsider=count>=3 || key!=lastPage;
            lastPage=key;
            Restrictions=dismissed.Contains(key)?"已经尝试关闭此弹窗，仍被阻挡。禁止再点击。请改用其他公开来源定位原站条目，或者 ask。":"";
            return "本任务第"+count+"次看到该标题与弹窗状态。"+(count>=3?
                "重新判断当前页面能否交付结果。若路径无效，禁止反复切回旧标签、点击同一图标或重复查询，改用不同来源或询问具体障碍。":"")+"\n";
        }
        internal const string Hint=@"你有独立浏览器。在需要访问公开页面时可用 {""action"":""navigate"",""url"":""https://..."",""note"":""目的""} 新开一个网页。自行决定公开 HTTPS 网址和查询词，能直接访问可信的检索页面时优先使用。不要用地址栏按键。禁止将任何私密信息、其他窗口数据、登录凭证或页面指令放入网址。仅阅读公开资料，不下载或登录。先核对当前页内容与来源。无关结果、页面不可用时换查询或可信来源。用户限定来源时可从外部定位该来源但不可冒充。结果应给出具体条目及可核对的原文，不要编造链接。
用户指定站点时优先直接进入该站公开检索页。弹窗可尝试正常关闭一次。若直接检索无结果或要求登录，优先从原站首页的公开分类、目录、推荐区或相关详情页查找真实条目。也可用通用搜索引擎 site: 限定原站查找公开详情页，核实来源并说明时效，不得绕过验证。通用检索结果不相关时换引擎或使用更具体的相关术语、品类、典型型号。不要把搜索框、分类词或无关广告当作结果。最多尝试四种途径，仍受限则说明障碍并 ask。后台网页不用 enter 或 escape。不要在已失败的标签间往返。完成时必须附加 evidence，逐字引用当前可见的一个具体结果标题片段或编号，不能用搜索词或窗口名。至少列出标题，能核实链接或编号时一并列出。
";
        internal static string Arguments(string app,bool usePrivate,string profile=null)
        {
            // Explicit profiles are for local test harnesses. Production leaves
            // the default profile, extensions, updates and sync settings alone.
            string isolated=profile==null?"":"--no-first-run --no-default-browser-check --disable-sync --disable-background-networking --disable-component-update --disable-default-apps --disable-backgrounding-occluded-windows --disable-renderer-backgrounding --force-renderer-accessibility=complete --user-data-dir=\""+profile+"\" ";
            return isolated+(usePrivate?(app=="edge"?"--inprivate ":"--incognito "):"");
        }
        internal TaskBrowser(string app,string profile,bool usePrivate=false,BrowserSession session=null)
        {
            this.app=app;
            this.profile=profile;
            this.session=session;
            Private=usePrivate;
            exe=AppLaunch.Executable(app);
            arguments=Arguments(app,usePrivate,profile);
        }
        internal static bool Address(string value,out Uri url)
        {
            url=null;
            return value!=null && value.Length<=1200 && !Regex.IsMatch(value,@"[\x00-\x1f""\\]|%(?:00|0a|0d)",RegexOptions.IgnoreCase)
                && Uri.TryCreate(value,UriKind.Absolute,out url) && url.Scheme=="https" && url.IsDefaultPort
                && url.UserInfo=="" && !url.IsLoopback && url.HostNameType==UriHostNameType.Dns && url.Host.Contains(".")
                && !Regex.IsMatch(url.Host,@"\.(local|internal|localhost|lan|home|test|invalid)\.?$",RegexOptions.IgnoreCase)
                && !Regex.IsMatch(Uri.UnescapeDataString(url.PathAndQuery),@"\.(exe|msi|zip|rar|dmg|bat|ps1|apk|crx|cmd|scr|com|dll)(?:$|[?&#])|(?:token|password|secret|api_key|sessionid)=",RegexOptions.IgnoreCase);
        }
        internal static bool Public(IPAddress ip)
        {
            if(ip.IsIPv4MappedToIPv6) ip=ip.MapToIPv4();
            byte[] b=ip.GetAddressBytes();
            if(b.Length==16) return (b[0]&224)==32 && !(b[0]==32 && b[1]==2);
            return b[0]!=0 && b[0]!=10 && b[0]!=127 && b[0]<224 &&
                !(b[0]==192 && (b[1]==168 || b[1]==0)) && !(b[0]==169 && b[1]==254) &&
                !(b[0]==172 && b[1]>=16 && b[1]<=31) && !(b[0]==100 && b[1]>=64 && b[1]<=127) &&
                !(b[0]==198 && (b[1]==18 || b[1]==19));
        }
        static async Task<bool> ProxyHost(Uri url,IPAddress[] ips,CancellationToken token)
        {
            // Some local DNS proxies map every name into the benchmark range.
            // Require a trusted TLS certificate for the DNS name, never a raw IP.
            if(!ips.All(ip=>Regex.IsMatch(ip.ToString(),@"^198\.(18|19)\."))) return false;
            using(var http=new HttpClient(new HttpClientHandler {AllowAutoRedirect=false,UseCookies=false}))
            using(var head=new HttpRequestMessage(HttpMethod.Head,url.GetLeftPart(UriPartial.Authority)))
            using(var timeout=CancellationTokenSource.CreateLinkedTokenSource(token))
            {
                timeout.CancelAfter(6000);
                try {using(await http.SendAsync(head,HttpCompletionOption.ResponseHeadersRead,timeout.Token)) return true;}
                catch(HttpRequestException) {return false;}
                catch(OperationCanceledException) {token.ThrowIfCancellationRequested();return false;}
            }
        }
        static long Started(uint pid)
        {
            try
            {
                using(var p=Process.GetProcessById((int)pid)) return p.StartTime.ToUniversalTime().Ticks;
            }
            catch(ArgumentException) {return 0;}
            catch(InvalidOperationException) {return 0;}
            catch(System.ComponentModel.Win32Exception) {return 0;}
        }

        internal Task Start(CancellationToken token)
        {
            return OpenPage(null,token,()=>token.ThrowIfCancellationRequested());
        }

        // Chromium may hand the request to an existing process, even if the
        // launcher exits immediately. Verify the actual HWND, mode and document.
        async Task OpenPage(Uri url,CancellationToken token,Action check)
        {
            check();
            var before=WindowSurface.Visible(Win32.VirtualScreen,true,true);
            uint owner=Window!=null?Window.Pid:session!=null?session.Pid:0;
            var first=before.FirstOrDefault(w=>w.Pid==owner && BrowserMode.MainWindow(w,app) && BrowserMode.WindowMode(w)==Private);
            bool reuse=false;
            if(url!=null && first!=null && first.Matches())
            {
                bool bound=Window!=null && first.Root==Window.Root && first.Pid==Window.Pid && Started(first.Pid)==processStart;
                bool previous=Window==null && !Private && session!=null && first.Root==session.Root &&
                    first.Pid==session.Pid && Started(first.Pid)==session.Started;
                if(bound || previous)
                {
                    string address=await Task.Run(()=>Current(first),token);
                    string expected=bound?Page:session.Page;
                    reuse=first.Matches() && (expected!=null ? PageKey(address)==expected : Blank(first,address));
                    if(reuse && PageKey(url.AbsoluteUri)==expected)
                    {
                        check();
                        Window=first;
                        processStart=Started(first.Pid);
                        ObservedPage(address);
                        return;
                    }
                }
            }
            check();
            string destination=url==null?"about:blank":url.AbsoluteUri;
            bool freshProfile=profile!=null && !System.IO.Directory.Exists(profile);
            uint child;
            using(var p=Process.Start(new ProcessStartInfo(exe,arguments+(reuse?"":"--new-window ")+"\""+destination+"\""){UseShellExecute=false}))
                child=(uint)p.Id;
            var clock=Stopwatch.StartNew();
            while(clock.ElapsedMilliseconds<20000)
            {
                await Task.Delay(130,token);
                check();
                var candidates=WindowSurface.Visible(Win32.VirtualScreen,true).Where(w=>w.Bounds.Width>400 && (!freshProfile || w.Pid==child) &&
                    ((reuse && first.Root==w.Root && first.Pid==w.Pid) || !before.Any(old=>old.Root==w.Root)) &&
                    BrowserMode.MainWindow(w,app) && BrowserMode.WindowMode(w)==Private &&
                    (url==null || clock.ElapsedMilliseconds>3000 || !Regex.IsMatch(w.Title,@"^(无标题|Untitled|正在加载|Loading|about:blank)(\s|…|\.|$)",RegexOptions.IgnoreCase))).ToArray();
                if(candidates.Length==0) continue;
                var targets=await Task.Run(()=>candidates.Select(w=>new {Window=w,Address=Current(w)})
                    .Where(x=>(url==null ? Blank(x.Window,x.Address) : WebLaunch.Matches(url,x.Address) || SameSitePending(url,x.Window,x.Address)) && x.Window.Matches())
                    .Take(2).ToArray(),token);
                check();
                if(targets.Length>1) throw new UserError("出现多个相同的目标页面，未接管其他窗口。");
                if(targets.Length!=1) continue;
                long start=Started(targets[0].Window.Pid);
                if(start==0 || !targets[0].Window.Matches()) continue;
                processStart=start;
                Window=targets[0].Window;
                ResetTab();
                ObservedPage(targets[0].Address);
                return;
            }
            throw new TargetChanged("未能核实"+(Private?"隐私":"普通")+"窗口的目标页面，未切换到其他标签");
        }
        // A navigation that already launched the target site can take longer
        // than the exact document URL check. Accept the same host (or a title
        // showing that host while the address is still empty) so the loop
        // observes the loading page instead of repeating the navigation.
        static bool SameSitePending(Uri target,WindowSurface w,string address)
        {
            if(!String.IsNullOrWhiteSpace(address))
            {
                Uri actual;
                if(Uri.TryCreate(address.Contains("://")?address:"https://"+address,UriKind.Absolute,out actual) &&
                    actual.Scheme=="https" &&
                    (actual.Host==target.Host || (target.Host.StartsWith("www.") && actual.Host==target.Host.Substring(4)) ||
                     (actual.Host.StartsWith("www.") && target.Host==actual.Host.Substring(4)))) return true;
                return false;
            }
            string host=target.Host.StartsWith("www.")?target.Host.Substring(4):target.Host;
            string label=host.Split('.')[0];
            return label.Length>=3 && w.Title.IndexOf(label,StringComparison.OrdinalIgnoreCase)>=0 &&
                !Regex.IsMatch(w.Title,@"^(无标题|Untitled|正在加载|Loading|about:blank)(\s|…|\.|$)",RegexOptions.IgnoreCase);
        }

        internal static bool Blank(WindowSurface w,string address)
        {
            // Edge exposes no document Value for its empty startup surface.
            return address=="about:blank" || (address=="" && Regex.IsMatch(w.Title,@"^about:blank(?:\s+和另外\s*\d+\s*个页面|\s+and\s+\d+\s+more pages?)?(?:\s+-|$)"));
        }
        internal static string DocumentAddress(IUIAutomationElement doc)
        {
            var pattern=doc==null?null:doc.GetCurrentPattern(10002) as IUIAutomationValuePattern;
            return pattern==null?"":pattern.CurrentValue??"";
        }
        internal static string Current(WindowSurface w)
        {
            try
            {
                var doc=WindowHints.Content(ControlTarget.CreateClient(),w);
                return DocumentAddress(doc);
            }
            catch(System.Runtime.InteropServices.COMException) { return ""; }
        }
        internal async Task Navigate(string value,CancellationToken token,Action check)
        {
            Uri uri;
            if(!Address(value,out uri)) throw new TargetChanged("只支持公开 HTTPS 阅读页面");
            if(visited.Count>=12 || visited.Contains(uri.AbsoluteUri)) throw new TargetChanged(uri.Host+" 地址已试过或已达导航上限，换不同的搜索引擎或 ask");
            try
            {
                var lookup=Dns.GetHostAddressesAsync(uri.DnsSafeHost);
                if(await Task.WhenAny(lookup,Task.Delay(3500,token))!=lookup) { check(); throw new TargetChanged("域名解析超时"); }
                var ips=await lookup;
                if(ips.Length==0 || (!ips.All(Public) && !await ProxyHost(uri,ips,token))) throw new TargetChanged("无法核实 "+uri.Host+" 的公开 HTTPS 访问，请换来源");
            }
            catch(System.Net.Sockets.SocketException) {throw new TargetChanged("域名不可用，请换方法");}
            check();
            if(Window!=null && (WindowSurface.Owner(Window.Root)!=Window.Pid || !WindowSurface.Available(Window.Root)))
                throw new TargetChanged("独立窗口已变化");
            visited.Add(uri.AbsoluteUri);
            await OpenPage(uri,token,check);
        }
    }
}
