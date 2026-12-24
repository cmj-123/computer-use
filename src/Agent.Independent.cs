using System;
using System.Collections.Generic;
using System.Drawing;
using System.Threading;
using System.Threading.Tasks;

namespace ComputerUse
{
    internal sealed partial class Agent
    {
        IndependentInput independent;
        VirtualPointer pointer;
        readonly Queue<string> actions = new Queue<string>();
        // Recorded successful actions, kept after completion for “记住为工作流”.
        int stalled, settleMs, changedResults;
        ScreenFrame blockedFrame;
        volatile bool waiting;
        bool verifyOnce;
        TaskProgress progress;
        internal int GoalCount {get; private set;}
        internal int VerifiedSignals {get; private set;}
        internal int RecoveryCount {get; private set;}
        internal bool WaitingForChange { get { return waiting; } }
        internal void Recheck() { waiting = false; }

        internal const string ToolHint=@"可用动作 {""action"":""open"",""app"":""浏览器""}。app 为本机已安装或常见应用的名称（如 浏览器、Edge、Chrome、计算器、记事本、画图、资源管理器、微信、Visual Studio Code 等），只写名称，不带路径、参数或命令。根据用户目标自主选用必要工具。需要公开信息且无合适页面时优先 open 浏览器，不要点桌面图标或在无关应用输入。已定位的工具直接操作，不能重复打开。禁止在用户要求本地处理时联网。
";
        readonly HashSet<string> located=new HashSet<string>();
        internal TaskBrowser Web;
        internal BrowserSession Browsers=new BrowserSession();
        internal const string BrowserReady="浏览器已经可用，禁止重复 open。若需要查询，优先使用带提交按钮的页面搜索框，输入后点击对应按钮，后台不支持用回车提交。不要覆盖用户已有内容。\n";
        string ToolsForView()
        {
            var source=View as WindowSource;
            if(source==null) return ToolHint;
            var targets=source.Targets;
            if(Array.Exists(targets,w=>AppLaunch.IsApp(w,"edge") || AppLaunch.IsApp(w,"chrome") || w.Kind=="MozillaWindowClass"))
                return BrowserReady;
            return targets.Length<4 ? ToolHint : "";
        }
        async Task Navigate(Plan plan,int version,CancellationToken token)
        {
            if(independent==null || Web==null || Web.ReadOnly || OpenIntent.LocalOnly(task)) throw new InvalidAction();
            if(Web.OnPage(plan.Text)) throw new TargetChanged("目标地址已在当前页面打开，已拦截重复导航");
            var prior=Web.Window;
            State(Phase.Acting,(Web.Private?"隐私窗口 · ":"普通窗口 · ")+(plan.Note.Length>0 ? plan.Note : "打开网页"));
            Check(version,token);
            await Web.Navigate(plan.Text,token,()=>Check(version,token));
            if(prior==null) View=new WindowSource(settings,Web.Window){TaskRoot=Web.Window.Root};
            else if(prior.Root!=Web.Window.Root)
            {
                var source=(WindowSource)View;
                var targets=source.Targets;
                int i=Array.FindIndex(targets,w=>w.Root==prior.Root && w.Pid==prior.Pid);
                if(i<0) throw new UserError("浏览器已移出任务窗口");
                targets[i]=Web.Window;
                View=new WindowSource(settings,targets){DiscoveryTask=source.DiscoveryTask,TaskRoot=Web.Window.Root};
            }
            independent.Reset();
            hintFrame=blockedFrame=null;
            stalled=changedResults=0;
            settleMs=180;
            previous="已核实导航地址，请核对实际页面内容。预期 "+plan.Expected;
            progress.Recoveries=0;
            actions.Enqueue("已打开 "+new Uri(plan.Text).Host+" "+plan.Note);
        }
        async Task LocateTool(Plan plan,int version,CancellationToken token)
        {
            bool browser=plan.Text=="浏览器" || plan.Text.Equals("Chrome",StringComparison.OrdinalIgnoreCase) || plan.Text.Equals("Edge",StringComparison.OrdinalIgnoreCase);
            if(browser && OpenIntent.LocalOnly(task)) throw new TargetChanged("用户要求本地处理，未打开浏览器");
            var source=View as WindowSource;
            var targets=new List<WindowSurface>(source==null ? new WindowSurface[0] : source.Targets);
            string app=plan.Text=="浏览器"?"edge":AppLaunch.Canonical(plan.Text);
            if(targets.Count>=4 || targets.Exists(w=>AppLaunch.IsApp(w,app)) || located.Contains(app))
                throw new TargetChanged("已定位或尝试过该工具，或已到四窗口上限，请改用现有控件");
            using(var operation=CancellationTokenSource.CreateLinkedTokenSource(token))
            {
                locating=operation;
                try
                {
                    Check(version,token);
                    WindowSurface window;
                    if(browser && Web==null)
                    {
                        var web=Browsers.Create(app,task);
                        State(Phase.Acting,web.Private?"准备隐私窗口":"准备普通浏览器窗口");
                        await web.Start(operation.Token);
                        Web=web;
                        window=web.Window;
                    }
                    else window=await AppLaunch.LocalWindow(app,operation.Token,label=>State(Phase.Acting,label),null,false,BrowserMode.Requested(task)==true);
                    Check(version,token);
                    if(window==null || !window.Matches()) throw new TargetChanged("未找到稳定的目标窗口");
                    located.Add(app);
                    targets.Add(window);
                    View=new WindowSource(settings,targets.ToArray()){DiscoveryTask=task,TaskRoot=Web==null?IntPtr.Zero:Web.Window.Root};
                    independent.Reset();
                    hintFrame=blockedFrame=null;
                    cachedHints=lastInput=lastImage="";
                    stalled=changedResults=0;
                    if(pointer!=null) pointer.Dismiss();
                    previous+="，已定位。检查新画面，保持用户原有内容，需要时新开标签页。";
                    actions.Enqueue(plan.Describe());
                }
                catch(UserError error) { throw new TargetChanged(error.Message); }
                finally { locating=null; }
            }
        }

        async Task<bool> StillCurrent(ScreenFrame frame,ScreenSampler sampler,int version,CancellationToken token,bool strictPixels = true)
        {
            DateTime now = DateTime.UtcNow;
            var fresh = await sampler.FreshAsync(now,now,token);
            Check(version,token);
            var last = fresh[fresh.Count-1];
            if (strictPixels) return !last.ChangedSince(frame);
            // For final verification of a live page, window identity is the
            // invariant; animations, counters and lazy images may keep changing.
            // Give a short bounded settle window, then accept the latest frame.
            if (!last.ChangedSince(frame)) return true;
            if (View is IIsolatedSource && !WindowHints.SameWindows(frame,last)) return false;
            // A single discrete content change means the answer was based on
            // a stale observation and must be discarded. Continuous repaint
            // (animations, live counters, lazy images) with stable window
            // identity is accepted so dynamic pages can still be verified.
            var clock = System.Diagnostics.Stopwatch.StartNew();
            ScreenFrame prior = last;
            int changes = 0;
            while (clock.ElapsedMilliseconds < 1200)
            {
                await Task.Delay(120,token);
                now = DateTime.UtcNow;
                var again = await sampler.FreshAsync(now,now,token);
                Check(version,token);
                prior = last;
                last = again[again.Count-1];
                if (View is IIsolatedSource && !WindowHints.SameWindows(frame,last)) return false;
                if (last.ChangedSince(prior)) changes++;
                else if (changes == 0) break;
            }
            return changes >= (View is IIsolatedSource ? 3 : 2);
        }

        // If a pinned application is still repainting during multiple decisions,
        // wait for it locally. Ordinary movement elsewhere never enters these frames.
        async Task WaitForQuiet(ScreenSampler sampler,int version,CancellationToken token)
        {
            waiting = true;
            try
            {
                State(Phase.Watching,"画面持续变化 · 稳定后自动核对");
                var since = System.Diagnostics.Stopwatch.StartNew();
                var total=System.Diagnostics.Stopwatch.StartNew();
                var before = sampler.Latest;
                while (waiting)
                {
                    Check(version,token);
                    // A live page may never be pixel-still. After the bounded
                    // wait, continue from the latest observation instead of
                    // failing the whole task; step/time limits still apply.
                    if(total.ElapsedMilliseconds>6000)
                    {
                        State(Phase.Watching,"画面仍在变化 · 按最新画面继续核对");
                        return;
                    }
                    if (sampler.Unavailable) throw new FrameUnavailable();
                    var next = sampler.Latest;
                    if (next != null && next != before)
                    {
                        if (next.ChangedSince(before)) since.Restart();
                        else if (since.ElapsedMilliseconds >= 550) return;
                        before = next;
                    }
                    await Task.Delay(80,token);
                }
            }
            finally { waiting = false; }
        }
        internal Action<Plan,IndependentInput.Destination,string> BeforeIndependentInput { get; set; }
        internal event Action<Plan,string> IndependentAction;
        internal VirtualPointer Pointer { get { return pointer; } }
        // Physical pixel bounds of the assistant island, supplied by the host
        // window so the virtual mouse can run out from beside it.
        internal Func<Rectangle> PointerHome { get; set; }

        void BeginIndependent()
        {
            independent = settings.Independent ? new IndependentInput(ExplorerTarget.CopyRequested(task),task) : null;
            actions.Clear();
            trace.Clear();
            located.Clear();
            GoalCount=VerifiedSignals=RecoveryCount=0;
            QuestionOptions=null;
            lastResult="";
            progress=new TaskProgress(task);
            verifyOnce=false;
            stalled = changedResults = 0; settleMs = 60; blockedFrame = null;
            ClearZoom();
            if (independent != null && pointer == null && overlay != null)
                pointer = new VirtualPointer { Home = PointerHome };
            BeginClosure();
        }

        string Progress()
        {
            if(actions.Count==0) return "";
            string history=String.Join(" → ",actions);
            return "本任务最近已执行（按时间排序） "+history.Substring(Math.Max(0,history.Length-1100));
        }

        async Task WaitForChange(ScreenSampler sampler, int version, CancellationToken token)
        {
            waiting = true;
            try
            {
                var timer=System.Diagnostics.Stopwatch.StartNew();
                State(Phase.Watching,progress.Monitor?"等待画面变化 · 可说“继续”重看":"暂未确认 · 即将换方法");
                while (waiting && version == revision && !gate.IsPaused && !sampler.Unavailable)
                {
                    token.ThrowIfCancellationRequested();
                    var next = sampler.Latest;
                    if (next != null && next.ChangedSince(blockedFrame)) break;
                    if(!progress.Monitor && timer.ElapsedMilliseconds>=1200)
                    {
                        if (InteractiveQuestions && progress.Recoveries >= 2)
                        {
                            Question = "换过入口后仍未看到结果。要继续等待，还是调整目标？";
                            break;
                        }
                        previous="画面未变化，重新核对结果，改用其他可访问入口。不要重复输入或提交。";
                        FailProgress(previous);
                        RecoveryCount++; hintFrame=null;
                        State(Phase.Watching,"换方法 · 第 "+RecoveryCount+" 次");
                        break;
                    }
                    await Task.Delay(95,token);
                }
            }
            finally { waiting = false; stalled = 0; }
        }

        async Task<bool> IndependentStep(Plan plan, ScreenFrame frame, ScreenSampler sampler, int version, CancellationToken token)
        {
            if (overlay != null) overlay.ClearMark();
            blockedFrame = frame;
            settleMs = 45;
            if (!plan.IsInput)
            {
                if (plan.Action == "watch")
                {
                    // Reconcile an asynchronous submission once. Idle monitoring
                    // and a second watch still sleep until the scene changes.
                    if(verifyOnce)
                    {
                        verifyOnce=false;
                        previous="提交后再次核对各窗口的最新反馈。全部符合用户目标就返回 done，不要重复提交。若仍需监看才返回 watch。";
                        stalled=0;
                        settleMs=350;
                    }
                    else stalled=2;
                    return false;
                }
                if (plan.Action == "wait")
                {
                    State(Phase.Watching,"正在等待应用响应");
                    for (int ms = 0; ms < plan.Ms; ms += 50)
                    {
                        Check(version,token);
                        await Task.Delay(Math.Min(50,plan.Ms-ms),token);
                    }
                }
                return false;
            }
            bool same = plan.Fingerprint() == lastInput && frame.DataUrl == lastImage;
            if (same && (plan.WritesText || repeated >= 2))
            {
                stalled = 2;
                previous = "没有画面反馈，已拦截重复动作。";
                return false;
            }

            Action check = delegate { Check(version, token); };
            var input = independent;
            var target = await Task.Run(() => input.Resolve(frame,plan,controls),token);
            check();
            State(Phase.Acting,plan.Note.Length == 0 ? previous : plan.Note);
            if(pointer!=null) pointer.HideMenu();
            if (pointer != null) await pointer.Visit(target.Point,plan.Action != "move",check,plan.Action == "drag");
            if (pointer != null && plan.Action == "drag") await pointer.Visit(target.End,false,check,true);
            check();
            if (sampler.Unavailable) throw new FrameUnavailable();
            if (View is IIsolatedSource && (plan.WritesText || (plan.Action == "key" && !input.FileMenu)))
            {
                // Explorer regenerates the Shell identity and verifies both
                // folders at commit. Unrelated hover updates must not unbind it.
                // A source value in the other pinned window may have changed
                // while the model was thinking, even if the destination has not.
                if (!await StillCurrent(frame,sampler,version,token))
                    throw new TargetChanged("窗口内容有变化，已拦截旧输入，重新读取");
            }
            if (plan.HasPoint && plan.Action != "move" && !plan.WritesText)
            {
                // A cached frame may predate the pointer animation or model decision.
                var now = DateTime.UtcNow;
                await sampler.FreshAsync(now,now,token);
                check();
            }
            var latest = sampler.Latest;
            if (latest == null || sampler.Unavailable) throw new FrameUnavailable();
            var surface = target.Surface;
            int x = Coords.Scale(target.Point.X-surface.Bounds.X+surface.Image.X-frame.Area.X,frame.Area.Width);
            int y = Coords.Scale(target.Point.Y-surface.Bounds.Y+surface.Image.Y-frame.Area.Y,frame.Area.Height);
            if (latest.Area != frame.Area ||
                (View is IIsolatedSource && !WindowHints.SameWindows(frame,latest)) ||
                (plan.HasPoint && ChangedNear(frame,latest,plan,x,y)))
                throw new TargetChanged("落点附近画面已改变，重新定位");
            bool delivery=target.Drop!=null && target.Drop.Kind!="CabinetWClass";
            if(delivery && !progress.AllowDelivery(target.Drop,plan.FileName))
                throw new TargetChanged("已经投递到此窗口，不能重复投递");
            var guard = BeforeIndependentInput;
            if (guard != null) guard(plan,target,target.WriteTarget != null ? target.WriteTarget.Label : input.Label);
            bool popup=pointer!=null && plan.Action=="right_click" && target.Surface.Kind=="CabinetWClass";
            using(var prepared=popup?new ShellTransfer.CommandMenu():null)
            {
                bool? pageScrolled=null;
                if(plan.Action=="scroll" && Web!=null && Web.Window.Root==target.Surface.Root && Web.Page!=null && target.Covered)
                {
                    // A covered browser may have thousands of siblings in the
                    // accessible tree. Use the document provider directly.
                    try
                    {
                        pageScrolled=await Task.Run(()=>ControlMotion.ScrollDocument(target.Surface,Web.Page,plan.Delta,
                            delegate { check(); target.Check(); check(); }),token);
                    }
                    catch(System.Runtime.InteropServices.COMException) {throw new TargetChanged("无法核对滚动位置");}
                    if(pageScrolled.HasValue) input.Reset();
                    if(pageScrolled==false) throw new TargetChanged("页面滚动位置没变化，可能已到边缘");
                }
                if(!pageScrolled.HasValue)
                    await Task.Run(delegate { input.Execute(target,plan,check,prepared); },token);
                if(delivery) progress.RecordDelivery(target.Drop,plan.FileName);
                check();
                if(popup) pointer.ShowMenu(input.MenuFile==null?null:prepared);
            }
            if (pointer != null && plan.Action == "drag") pointer.Release();
            if (pointer != null && plan.Action != "move") pointer.Describe(input.Label,target.Covered);
            if(Web!=null && Web.Window.Root==target.Surface.Root && plan.Action=="click")
            {
                Web.Clicked(input.Label=="已选标签页");
                if(input.Label!="已选标签页") settleMs=600;
            }
            if(target.Drop!=null) previous+=" 目标 "+target.Drop.Label;
            if(input.MenuFile!=null && plan.FileName==null) previous+=" "+input.MenuFile;
            previous += input.Label.Length == 0 ? "" : " · " + input.Label;
            if(input.Label=="已粘贴文件" || input.Label=="已拖放副本") previous+="（已核对副本大小，列表刷新可能延迟，不要点击空白或重复复制）";
            if (input.Bound && plan.HasPoint && !plan.WritesText) previous += " 已定位";
            if (plan.WritesText) previous += " 已写入";
            if(input.Label=="已选标签页" && plan.Note.Length>0) previous+=" · "+plan.Note;
            actions.Enqueue(previous.Length > 155 ? previous.Substring(0,155) : previous);
            if (workflowSteps == null && trace.Count < 40) trace.Add(plan);
            progress.Executed(plan,frame);
            if(plan.Expected.Length>0) previous+="\n预期（待核实，非事实） "+plan.Expected;
            while (actions.Count > 20) actions.Dequeue();
            if (input.Bound && plan.HasPoint && !plan.WritesText) settleMs = 1;
            else if (plan.Action == "scroll" || !input.Bound) settleMs = Math.Max(settleMs,105);
            repeated = same ? repeated + 1 : 1;
            verifyOnce=target.Drop!=null || (plan.Action=="click" && BrowserTabs.Browser(target.Surface) && !input.Bound);
            lastInput = plan.Fingerprint();
            lastImage = frame.DataUrl;
            stalled = 0;
            if(!same && plan.Action!="move") progress.Recoveries=0;
            var handler = IndependentAction;
            if (handler != null) handler(plan,input.Label);
            return false;
        }

        internal static bool ChangedNear(ScreenFrame frame, ScreenFrame latest, Plan plan, int x, int y)
        {
            if (frame.Scene == null || latest.Scene == null) return frame.DataUrl != latest.DataUrl;
            return frame.Scene.ChangedAt(latest.Scene,x,y) ||
                (plan.Action == "drag" && frame.Scene.ChangedAt(latest.Scene,plan.X2,plan.Y2));
        }

        static Rectangle MarkArea(ScreenFrame frame, Plan plan)
        {
            if (frame.Surfaces == null || frame.Surfaces.Length == 0 || !frame.Surfaces[0].Isolated) return frame.Area;
            if (plan.Action == "ask" || plan.Action == "clear") return frame.Surfaces[0].Bounds;
            var pt = plan.Stroke == null ? new Point(plan.X,plan.Y) : plan.Stroke[0];
            foreach (var item in frame.Surfaces)
            {
                if (!item.Image.Contains(Coords.PointIn(frame.Area,pt.X,pt.Y))) continue;
                if (plan.HasEnd && !item.Image.Contains(Coords.PointIn(frame.Area,plan.X2,plan.Y2))) break;
                if (plan.Stroke != null && plan.Stroke.Exists(p => !item.Image.Contains(Coords.PointIn(frame.Area,p.X,p.Y)))) break;
                return new Rectangle(item.Bounds.X-item.Image.X,item.Bounds.Y-item.Image.Y,frame.Area.Width,frame.Area.Height);
            }
            throw new TargetChanged("每个标注应位于一个窗口内");
        }
    }
}
