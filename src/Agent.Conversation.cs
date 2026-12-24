using System;
using System.Threading;
using System.Threading.Tasks;

namespace ComputerUse
{
    internal sealed partial class Agent
    {
        readonly Conversation history = new Conversation();
        internal bool ConversationEnabled;
        internal bool HasContext { get { return history.Available; } }
        bool revised, checkContinuation;
        string revisionNote = "";
        internal bool LoginPending { get; private set; }

        internal void Forget()
        {
            history.Clear();
            checkContinuation = false;
        }

        // Called before launch parsing. "Open the second one" refers to a
        // result in the same window, not an executable called "second one".
        internal bool TryContinue(string request)
        {
            if (!ConversationEnabled || IsRunning) return false;
            checkContinuation=false;
            if (LocalScroll.IsCommand(request) && LocalScroll.Delta(request,0,0)==0 && !history.Available)
                throw new UserError("没有刚才的滚动方向，请说向上或向下滚动");
            TaskBrowser prior;
            if (!history.Begin(settings,View,request,out prior)) return false;
            Web = prior;
            checkContinuation = true;
            AutoTools = false;
            return true;
        }

        bool scrollSent;
        // A scoped page can report its own scroll offset. Avoid starting
        // PrintWindow and the JPEG encoder for this purely local operation.
        async Task<bool> QuickScroll(int version,CancellationToken token)
        {
            var view=View as WindowSource;
            if (Web==null || Web.ReadOnly || Web.Page==null || !checkContinuation || view==null ||
                view.VisibleRegion!=null || !LocalScroll.IsCommand(task)) return false;
            var windows=view.Targets;
            if(windows.Length!=1 || windows[0].Root!=Web.Window.Root) return false;
            var surface=windows[0].Snapshot(System.Drawing.Point.Empty);
            if(surface==null) return false;
            windows[0]=surface;
            history.CheckFirstFrame(windows,Web.Page);
            int delta=history.ScrollDelta(task);
            if (delta==0) throw new UserError("请指定向上还是向下滚动");
            if (scrollSent) throw new UserError("已中断滚动，请核对当前位置");
            var plan=Plan.Parse(Json.Encode(new {action="scroll",x=500,y=550,delta=delta}));
            try
            {
                Action check=()=>Check(version,token);
                check();
                State(Phase.Acting,delta>0?"向下滚动":"向上滚动");
                var point=Coords.PointIn(surface.Bounds,plan.X,plan.Y);
                var hwnd=surface.Hit(point);
                if(hwnd==IntPtr.Zero || Win32.OwnWindow(hwnd)) throw new UserError("滚动目标不可用");
                var target=new IndependentInput.Destination { Surface=surface, Point=point, Hwnd=hwnd, Class=WindowSurface.Class(hwnd) };
                target.Check();
                if(pointer!=null) await pointer.Visit(point,false,check);
                check();
                if(BeforeIndependentInput!=null) BeforeIndependentInput(plan,target,"网页");
                scrollSent=true;
                bool? moved=await Task.Run(()=>ControlMotion.ScrollDocument(surface,Web.Page,delta,
                    delegate { check(); target.Check(); check(); }),token);
                check();
                if(!moved.HasValue) { scrollSent=false; return false; }
                if(moved.Value) history.Remember(settings,view,windows,Web,task,"",delta);
                Completed=moved.Value;
                State(Completed?Phase.Done:Phase.Error,Completed?"已核对滚动位置":"页面位置未变化，可能已到边缘");
                return true;
            }
            catch(System.Runtime.InteropServices.COMException) { throw new UserError("无法核对页面滚动位置"); }
            catch(TargetChanged e) { throw new UserError(e.Message); }
        }

        async Task<bool> ScrollOnce(ScreenFrame frame, ScreenSampler sampler, int version, CancellationToken token)
        {
            if (frame.Surfaces==null || frame.Surfaces.Length!=1)
                throw new UserError("有多个窗口，请指定要滚动的窗口");
            int delta=history.ScrollDelta(task);
            if (delta==0) throw new UserError("请指定向上还是向下滚动");
            var plan=Plan.Parse(Json.Encode(new {action="scroll",x=500,y=550,delta=delta}));
            previous=plan.Describe();
            if (scrollSent) throw new UserError("已中断滚动，请核对当前位置");
            scrollSent=true;
            if(checkContinuation) history.CheckFirstFrame(frame.Surfaces,Web==null?null:Web.Page);
            try { await IndependentStep(plan,frame,sampler,version,token); }
            catch (TargetChanged e) { throw new UserError("滚动目标已变化，请核对 · "+e.Message); }
            // Never repeat the wheel event, even when feedback is inconclusive.
            bool changed=false;
            for(int i=0;i<4;i++)
            {
                await Task.Delay(65,token);
                Check(version,token);
                var fresh=sampler.Latest;
                if (fresh!=null && WindowHints.SameWindows(frame,fresh) && fresh.ChangedSince(frame))
                { changed=true; break; }
            }
            if (changed)
                history.Remember(settings,View as WindowSource,frame.Surfaces,Web,task,"",delta);
            else Forget();
            Completed=changed;
            State(changed?Phase.Done:Phase.Error,changed?"已发送滚动 · 画面有变化":"未看到变化，可能已到边缘");
            return true;
        }

        internal bool Amend(string detail)
        {
            if (!IsRunning || !settings.Independent || Asking || Reviewing || Completed ||
                stop.IsCancellationRequested || String.IsNullOrWhiteSpace(detail)) return false;
            string next = task + "\n用户补充 " + detail.Trim();
            if (next.Length > 4000) return false;
            task = next;
            revised = true;
            revisionNote = detail.Trim();
            Interlocked.Increment(ref revision);
            if (locating != null) locating.Cancel();
            realtime.Interrupt();
            ClearOverlay();
            if (!IsPaused) State(Phase.Thinking,"已收到补充 · 重新核对");
            return true;
        }

        void ApplyRevision()
        {
            if (revised)
            {
                revised = false;
                Question = "";
                LoginPending = false;
                previous = "用户刚刚补充了要求，冲突处以最新补充为准。先按最新画面和已执行记录重新规划。上一动作可能已送达，禁止盲目重复。";
                independent = new IndependentInput(ExplorerTarget.CopyRequested(task),task);
                progress.Revise(task);
                CancelCapture("目标已修改");
                if (mission != null) mission.Revise(task, revisionNote);
                revisionNote = "";
                GoalCount = 0;
            }
            else
            {
                previous = "用户接管后恢复，请只按最新画面核对进度。上次记录（可能未执行） " + previous;
                if (independent != null) { independent.Reset(); progress.ResetPath(); }
            }
            hintFrame = blockedFrame = null;
            recognizedImage = null;
            cachedHints = lastInput = lastImage = "";
            ClearZoom();
            stalled = changedResults = repeated = 0;
            verifyOnce = false;
        }

        async Task<bool> RestoreBrowser(int version,CancellationToken token)
        {
            var source = View as WindowSource;
            if (Web == null || !Web.Lost || source == null || source.VisibleRegion != null) return false;
            var browser = Web;
            var targets = source.Targets;
            int index = Array.FindIndex(targets,w=>w.Root==browser.Window.Root && w.Pid==browser.Window.Pid);
            if (index < 0) return false;
            var replacement = await Task.Run(()=>browser.Replacement(),token);
            token.ThrowIfCancellationRequested();
            if (replacement == null || version != revision || gate.IsPaused || !browser.Lost || !replacement.Matches()) return false;
            targets[index] = browser.Window = replacement;
            browser.ResetTab();
            View = new WindowSource(settings,targets) { DiscoveryTask = source.DiscoveryTask, TaskRoot = replacement.Root };
            history.Rebound((WindowSource)View,index,replacement);
            independent.Reset();
            hintFrame = blockedFrame = null;
            cachedHints = lastImage = lastInput = "";
            stalled = changedResults = 0;
            progress.ResetPath();
            RecoveryCount++;
            previous = "同一浏览器的原页面已恢复，先核对最新画面，不重复操作。";
            State(Phase.Watching,"已找回原页面 · 重新核对");
            return true;
        }
    }
}
