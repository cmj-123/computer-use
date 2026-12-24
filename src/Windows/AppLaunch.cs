using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace ComputerUse
{
    internal static class AppLaunch
    {
        const string Verb=@"(?:打开|启动|运行|调出|唤起|切换到|切到|launch\s+|start\s+|open\s+)";
        const string Prefix=@"^\s*(?:(?:请|麻烦|帮我|给我|帮忙|现在|先|能不能|可以|please\s+)\s*)*(?:把\s*)?";
        const string Known=@"(?:企业微信|微信|WeChat|Weixin|Edge|Chrome|谷歌浏览器|微软浏览器|记事本|Notepad|画图|Paint|文件资源管理器|资源管理器|Explorer|计算器|Calculator)";
        const string Tail=@"(?:应用程序|客户端|应用|软件)?\s*(?:一下|吧|好吗|谢谢)?[。！.!？?\s]*$";
        const RegexOptions Ignore=RegexOptions.IgnoreCase;
        internal static string Canonical(string app)
        {
            switch(app.ToLowerInvariant())
            {
                case "wechat": case "weixin": return "微信";
                case "谷歌浏览器": return "chrome";
                case "微软浏览器": return "edge";
                case "calculator": return "计算器";
                default: return app.ToLowerInvariant();
            }
        }

        internal static string[] Requested(string task)
        {
            // A follow-up may contain an assistant question. Never parse it as authorization.
            if(String.IsNullOrWhiteSpace(task) || task.Contains("\n助手提问")) return new string[0];
            return Regex.Matches(task,@"(?:^|[，,。；;]\s*|然后|并且|并|再|接着)\s*(?:请|帮我|给我|麻烦|现在|先|再|please\s+)*\s*"+Verb+@"\s*(?:一下)?\s*(?:Microsoft\s+)?("+Known+@")(?![a-z0-9_.:\\/]|支付|公众号|小程序|读书|网页版)",Ignore)
                .Cast<Match>().Where(m=>!Regex.IsMatch(task.Substring(0,m.Index),@"(?:不要|不必|禁止|无需|不需要|别|不)\s*$")).Select(m=>Canonical(m.Groups[1].Value)).Distinct().ToArray();
        }

        internal static string Single(string task)
        {
            const string name=@"(?<app>[\p{L}\p{N}][\p{L}\p{N} +_-]{0,49}?)";
            var m=Regex.Match(task??"",Prefix+@"(?:"+Verb+@"\s*(?:一下)?\s*(?:Microsoft\s+)?[“「""]?"+name+@"[”」""]?|"+name+@"\s*(?:打开|启动|调出来))\s*"+Tail,Ignore);
            if(!m.Success) return null;
            string raw=m.Groups["app"].Value.Trim();
            if(Regex.IsMatch(raw,@"^(?:(?:这|那|第[一二三四五六七八九十两\d]+|最后一)[篇个项款条本份张]|上一个|下一个|当前|刚才|选中|这个|那个|右键|菜单|链接|按钮|输入框|标签页)|找一下|搜一下|查一下|的(?:详情|主页|属性|菜单)$")) return null;
            if(Regex.IsMatch(task,@"^(?:请)?(?:不要|不|禁止|无需|别|do not |don't )",Ignore)) return null;
            if(Regex.IsMatch(raw,@"不要|不必|禁止|无需|别|然后|并|之后|再|查找|发送|输入|搜索|查看|帮我|给我|登录|文件夹|网页|网址|网站|文档|设置|聊天|扫一扫|并且|和|^不$|\b(?:and|then)\b",Ignore)) return null;
            return Canonical(raw);
        }

        static string ExpandList(string task)
        {
            // Only expand coordinated names inside an explicit launch clause.
            return Regex.Replace(task??"",Prefix+Verb+@"\s*"+Known+@"(?:\s*(?:和|、|以及|\band\b)\s*"+Known+@")+(?=\s*(?:[，,。；;！!]|$))",
                m=>Regex.Replace(m.Value,@"\s*(?:和|、|以及|\band\b)\s*","，打开 ",Ignore),Ignore);
        }

        internal static bool OnlyLaunches(string task,string[] apps)
        {
            if(apps.Length==0) return false;
            var parts=Regex.Split(ExpandList(task),@"[，,。；;]\s*|然后|并且|接着").Select(x=>Regex.Replace(x.Trim(),@"^(?:再|然后|接着)","")).Where(x=>x!="").ToArray();
            return new HashSet<string>(parts.Select(Single)).SetEquals(apps);
        }

        internal static string Executable(string app)
        {
            if(app=="edge" || app=="chrome")
            {
                string path=app=="edge"?@"Microsoft\Edge\Application\msedge.exe":@"Google\Chrome\Application\chrome.exe";
                foreach(var folder in new[]{Environment.SpecialFolder.ProgramFiles,Environment.SpecialFolder.ProgramFilesX86})
                {
                    string candidate=Path.Combine(Environment.GetFolderPath(folder),path);
                    if(Path.IsPathRooted(candidate) && File.Exists(candidate)) return candidate;
                }
                throw new UserError("未找到已安装的浏览器");
            }
            switch(app)
            {
                case "计算器": return Path.Combine(Environment.SystemDirectory,"calc.exe");
                case "记事本": case "notepad": return Path.Combine(Environment.SystemDirectory,"notepad.exe");
                case "画图": case "paint":
                    var classic=Path.Combine(Environment.SystemDirectory,"mspaint.exe");
                    if(File.Exists(classic)) return classic;
                    return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                        @"Microsoft\WindowsApps\Microsoft.Paint_8wekyb3d8bbwe\mspaint.exe");
                case "文件资源管理器": case "资源管理器": case "explorer":
                    return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"explorer.exe");
                default: throw new UserError("不支持自动启动此应用");
            }
        }

        internal static bool IsApp(WindowSurface w,string app)
        {
            switch(app)
            {
                case "计算器": return w.Kind=="ApplicationFrameWindow" && (w.Title=="计算器" || w.Title=="Calculator") || ProcessMatches(w,"CalculatorApp",null);
                case "微信": return Regex.IsMatch(w.Title,@"^(微信|WeChat|Weixin)$",Ignore) &&
                    (ProcessMatches(w,"Weixin",null) || ProcessMatches(w,"WeChat",null));
                case "记事本": case "notepad": return w.Kind=="Notepad";
                case "画图": case "paint": return w.Kind=="MSPaintApp" || w.Kind=="Microsoft.Paint";
                case "文件资源管理器": case "资源管理器": case "explorer": return w.Kind=="CabinetWClass";
                case "edge": case "chrome":
                    if(!w.Kind.StartsWith("Chrome_WidgetWin")) return false;
                    try { using(var p=Process.GetProcessById((int)w.Pid)) return p.ProcessName==(app=="edge"?"msedge":"chrome"); }
                    catch(ArgumentException) {return false;}
                    catch(InvalidOperationException) {return false;}
                    catch(System.ComponentModel.Win32Exception) {return false;}
                default: return false;
            }
        }

        static bool ProcessMatches(WindowSurface w,string name,string path)
        {
            try
            {
                using(var p=Process.GetProcessById((int)w.Pid))
                    return String.Equals(p.ProcessName,name,StringComparison.OrdinalIgnoreCase) &&
                        (path==null || String.Equals(p.MainModule.FileName,path,StringComparison.OrdinalIgnoreCase));
            }
            catch(ArgumentException) {return false;}
            catch(InvalidOperationException) {return false;}
            catch(System.ComponentModel.Win32Exception) {return false;}
        }

        [DllImport("user32.dll")] static extern bool ShowWindowAsync(IntPtr hwnd,int cmd);
        [StructLayout(LayoutKind.Sequential)]
        struct LastInput { internal uint Size,Time; }
        [DllImport("user32.dll")] static extern bool GetLastInputInfo(ref LastInput info);
        static uint InputTime()
        {
            var info=new LastInput {Size=8};
            return GetLastInputInfo(ref info)?info.Time:0;
        }
        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr hwnd,IntPtr after,int x,int y,int cx,int cy,uint flags);

        internal sealed class Result
        {
            internal string Completed;
            internal readonly List<WindowSurface> Windows=new List<WindowSurface>();
        }

        internal static bool RestoreBound(WindowSurface w)
        {
            return w!=null && WindowSurface.Owner(w.Root)==w.Pid && WindowSurface.IsIconic(w.Root)
                && Win32.WindowTitle(w.Root)==w.Title && ShowWindowAsync(w.Root,4);
        }

        internal static string[] RequestedApps(string task)
        {
            task=ExpandList(task);
            var names=Requested(task).ToList();
            if(String.IsNullOrWhiteSpace(task) || task.Contains("\n助手提问")) return names.ToArray();
            foreach(string part in Regex.Split(task,@"[，,。；;]\s*|然后|并且|接着"))
            {
                string app=Single(Regex.Replace(part.Trim(),@"^再",""));
                if(app==null || names.Contains(app) || Regex.IsMatch(app,@"^(?:它|这个|那个|页面|菜单|按钮|文件|目录|窗口|浏览器|表格|对话框|链接)$")) continue;
                if(names.Any(n=>app.StartsWith(n,StringComparison.OrdinalIgnoreCase))) continue;
                names.Add(app);
            }
            return names.Distinct().OrderBy(n=>{int pos=task.IndexOf(n,StringComparison.OrdinalIgnoreCase);return pos<0 ? int.MaxValue : pos;}).ToArray();
        }

        static bool HasProcess(string name)
        {
            var all=Process.GetProcessesByName(name);
            foreach(var item in all) item.Dispose();
            return all.Length>0;
        }

        static async Task<WindowSurface> AwaitWindow(Func<bool,WindowSurface> find,int ms,CancellationToken token)
        {
            var timer=Stopwatch.StartNew();
            do
            {
                token.ThrowIfCancellationRequested();
                var window=find(false);
                if(window!=null && (window.Matches() || window.ActiveDialog()!=null)) return window;
                await Task.Delay(100,token);
            } while(timer.ElapsedMilliseconds<ms);
            return null;
        }

        // A host can bind an installed application to a private workspace.
        // No arguments or executable paths are accepted from model output.
        internal sealed class Workspace
        {
            internal string App {get;set;}
            internal string Arguments {get;set;}
            internal Func<WindowSurface,bool> Accept {get;set;}
        }

        internal static async Task<WindowSurface> LocalWindow(string app,CancellationToken token,Action<string> status,Workspace workspace,bool allowWeb,bool privateBrowser=false)
        {
            if(status!=null) status("查找应用 · "+app);
            bool known=Regex.IsMatch(app,"^"+Known+"$",Ignore) && app!="企业微信";
            string exe=null;
            bool scoped=workspace!=null && workspace.App==app;
            bool browser=app=="edge" || app=="chrome";
            if(!known)
            {
                exe=await Task.Run(()=>InstalledApps.Find(app,token) ?? InstalledApps.Registered(app) ?? InstalledApps.Find(app,token,true),token);
            }
            uint activated=0;
            Func<WindowSurface,bool> match=w=>(activated!=0 ? w.Pid==activated || (app=="计算器" && IsApp(w,app)) : known?IsApp(w,app):ProcessMatches(w,exe==null?app:Path.GetFileNameWithoutExtension(exe),exe)) &&
                (!scoped || workspace.Accept(w)) && (!browser || (BrowserMode.MainWindow(w,app) && BrowserMode.WindowMode(w)==privateBrowser));
            Func<bool,WindowSurface> find=min=>WindowSurface.Visible(Win32.VirtualScreen,true,min)
                .Where(match).OrderBy(w=>WindowSurface.IsIconic(w.Root)).ThenByDescending(w=>(long)w.Bounds.Width*w.Bounds.Height).FirstOrDefault();
            token.ThrowIfCancellationRequested();
            var window=find(true);
            if(window!=null && WindowSurface.IsIconic(window.Root))
            {
                if(status!=null) status("恢复窗口 · "+app);
                RestoreBound(window);
                window=await AwaitWindow(find,1400,token);
            }
            if(window==null && !scoped && (app=="微信" ? HasProcess("Weixin") || HasProcess("WeChat") :
                !known && HasProcess(exe==null?app:Path.GetFileNameWithoutExtension(exe))))
            {
                if(status!=null) status("查找托盘 · "+app);
                using(var probe=CancellationTokenSource.CreateLinkedTokenSource(token))
                {
                    var invoke=Task.Run(()=>TrayActivation.TryInvoke(app,probe.Token),probe.Token);
                    if(await Task.WhenAny(invoke,Task.Delay(3000,token))==invoke && await invoke)
                        window=await AwaitWindow(find,1800,token);
                    probe.Cancel();
                }
                token.ThrowIfCancellationRequested();
            }
            if(window==null && !scoped && ((!known && exe==null) || app=="计算器"))
            {
                if(status!=null) status("查找商店应用 · "+app);
                activated=await Task.Run(()=>PackagedApps.TryActivate(app,token),token);
                if(activated!=0)
                {
                    if(status!=null) status("核对商店应用窗口 · "+app);
                    window=await AwaitWindow(find,9500,token);
                    if(window==null) throw new UserError("商店应用未显示可验证的窗口 · "+app);
                }
            }
            if(window==null)
            {
                if(known && app!="微信")
                {
                    try { exe=Executable(app); } catch(UserError) { exe=null; }
                }
                var attempted=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                bool launched=false;
                for(int route=0;route<4 && window==null;route++)
                {
                    if(!known && exe==null && route==0) break; // all three local sources already checked
                    if(route!=0)
                    {
                        int path=route;
                        exe=await Task.Run(()=>path==1?InstalledApps.Find(app,token):
                            path==2?InstalledApps.Registered(app):InstalledApps.Find(app,token,true),token);
                    }
                    token.ThrowIfCancellationRequested();
                    if(!File.Exists(exe) || !attempted.Add(exe)) continue;
                    window=find(false);
                    if(window!=null) break;
                    if(status!=null) status((route==0?"启动应用 · ":"尝试其他入口 · ")+app);
                    try
                    {
                        using(var child=Process.Start(new ProcessStartInfo(exe) {UseShellExecute=false,
                            Arguments=scoped?workspace.Arguments:browser?TaskBrowser.Arguments(app,privateBrowser):"",WorkingDirectory=Path.GetDirectoryName(exe),WindowStyle=ProcessWindowStyle.Normal}))
                        {
                            launched=true;
                            window=await AwaitWindow(find,3000,token);
                            if(window==null && (child==null || !child.HasExited || child.ExitCode==0))
                            {
                                if(status!=null) status("核对应用窗口 · "+app);
                                window=await AwaitWindow(find,7000,token);
                                break; // Never create a second copy of a slow-starting application.
                            }
                        }
                    }
                    catch(System.ComponentModel.Win32Exception) {continue;}
                }
                if(window==null && (launched || attempted.Count>0 || scoped || !allowWeb))
                    throw new UserError((launched?"未检测到可用窗口，请检查登录弹窗 · ":"未找到可用入口，请核对应用全名 · ")+app);
            }
            return window;
        }

        internal static async Task<Result> EnsureAsync(string task,CancellationToken token,Action<string> status=null,Workspace workspace=null,ModelClient model=null)
        {
            var result=new Result();
            string original=task;
            bool privateBrowser=BrowserMode.Requested(original)==true;
            if(model!=null) task=OpenIntent.Normalize(task);
            string first=Regex.Split(task,@"[，,。；;]\s*|然后|并且|接着")[0];
            string web=model==null || OpenIntent.LocalOnly(original)?null:OpenIntent.WebName(first);
            string single=Single(task);
            var apps=RequestedApps(task);
            bool launchOnly=OnlyLaunches(task,apps);
            if(single!=null && (apps.Length==0 || (apps.Length==1 && apps[0]==single))) apps=new[]{single};
            else single=null;
            if(web!=null)
            {
                single=OpenIntent.WebName(task)==web?web:null;
                launchOnly=false;
                apps=new[]{web}.Concat(RequestedApps(task.Substring(first.Length)).Where(n=>n!=web)).ToArray();
            }
            launchOnly=single!=null || launchOnly;
            if(apps.Length>4) throw new UserError("一次最多打开四个应用");
            var opened=new List<string>();
            foreach(string app in apps)
            {
                token.ThrowIfCancellationRequested();
                var initial=Win32.GetForegroundWindow();
                var initialPid=WindowSurface.Owner(initial);
                uint input=InputTime();
                var policy=OpenIntent.Decide(model,original,app,launchOnly,token);
                WindowSurface window=null;
                if(web!=app)
                {
                    window=await LocalWindow(app,token,status,workspace,model!=null && !OpenIntent.LocalOnly(original),privateBrowser);
                }
                if(!policy.IsCompleted && status!=null) status("判断打开方式 · "+app);
                var intent=await policy;
                token.ThrowIfCancellationRequested();
                string label=app;
                if(window==null)
                {
                    var url=intent.Destination(app,web==app);
                    if(url==null && launchOnly && apps.Length==1 && !String.IsNullOrWhiteSpace(model.Config.ApiKey)) throw new MissingApp(app);
                    if(url==null) throw new UserError("本地没有找到「"+app+"」，请提供应用全名，或说“用浏览器打开”加公开服务名。");
                    bool search=url.Query.Length>0;
                    if(status!=null) status((web!=app?"本地未找到，":"")+(search?"搜索官网 · ":"打开网页 · ")+app);
                    if(privateBrowser)
                    {
                        var browser=new BrowserSession().Create("edge",original);
                        await browser.Navigate(url.AbsoluteUri,token,token.ThrowIfCancellationRequested);
                        window=browser.Window;
                    }
                    else window=await WebLaunch.Open(url,intent.Foreground,token);
                    token.ThrowIfCancellationRequested();
                    if(window==null) throw new UserError("已请求浏览器打开「"+app+"」，未核实页面，请检查浏览器。");
                    label=app+(search?"（官网搜索结果）":"（网页版）");
                    if(search && !launchOnly) throw new UserError("已打开官网搜索结果，尚未确认目标网站。请提供准确网站名。");
                }
                if(!window.Matches() && window.ActiveDialog()==null) throw new UserError("窗口已变化，请重试 · "+app);
                result.Windows.Add(window);
                var current=Win32.GetForegroundWindow();
                if(intent.Foreground && (model==null || current==initial || current==window.Root || Win32.OwnWindow(current)))
                {
                    if(model!=null && Win32.GetForegroundWindow()!=window.Root)
                    {
                        Win32.SetForegroundWindow(window.Root);
                        await Task.Delay(70,token);
                    }
                    if(Win32.GetForegroundWindow()!=window.Root && !SetWindowPos(window.Root,IntPtr.Zero,0,0,0,0,0x4013))
                        throw new UserError("窗口已变化，请重试 · "+app);
                    if(model!=null && Win32.GetForegroundWindow()!=window.Root) label+="（未获焦点）";
                }
                else if(intent.Foreground) label+="（已保留当前焦点）";
                else if(model!=null && initial!=window.Root && current==window.Root && initialPid!=0 &&
                    input!=0 && InputTime()==input && WindowSurface.Owner(initial)==initialPid && !WindowSurface.IsIconic(initial))
                {
                    // Some launchers activate themselves. Restore only the original
                    // window and only if the user has not interacted since launch.
                    Win32.SetForegroundWindow(initial);
                    if(Win32.GetForegroundWindow()==window.Root) label+="（应用已置前）";
                }
                if(!window.Matches() && window.ActiveDialog()==null) throw new UserError("窗口已变化，请重试 · "+app);
                opened.Add(label);
                if(launchOnly) result.Completed="已打开 · "+String.Join("、",opened);
            }
            return result;
        }
    }
}
