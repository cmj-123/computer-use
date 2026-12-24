using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Cursor=System.Windows.Forms.Cursor;

namespace ComputerUse
{
    internal static partial class LiveProbe
    {
        sealed class PrivateView : IIsolatedSource,IStreamingSource
        {
            readonly WindowSource source;
            internal readonly Rectangle[] regions;
            public WindowSurface[] Targets { get { return source.Targets; } }
            public Rectangle Area { get { return source.Area; } }
            internal int Receiver;
            static Rectangle ContentBox(NativeUia.IUIAutomation2 client,WindowSurface w)
            {
                var content=WindowHints.Content(client,w);
                if(content==null) throw new System.Runtime.InteropServices.COMException();
                return WindowHints.Box(content);
            }
            public PrivateView(AppSettings settings,WindowSurface[] windows,string tag,string task)
            {
                var client=ControlTarget.CreateClient();
                regions=windows.Select(w=>Rectangle.Intersect(w.Bounds,ContentBox(client,w))).ToArray();
                if(regions.Any(r=>r.Width<150 || r.Height<100)) throw new Exception("Missing test content");
                source=new WindowSource(settings,windows);
                if(tag!=null) source.DiscoveryTask=task;
                source.VisibleRegion=s=>{
                    int i=Array.FindIndex(windows,w=>w.Root==s.Root && w.Pid==s.Pid);
                    if(i<0)
                    {
                        if(tag!=null && s.Pid==Receiver && s.Title.StartsWith("Drop"+tag)) return s.Bounds;
                        throw new FrameUnavailable();
                    }
                    var initial=windows[i];
                    if(s.Bounds!=initial.Bounds || (s.Title!=initial.Title && !(i==2 &&
                        (s.Title=="PASS-"+initial.Title || (tag!=null && (s.Title.StartsWith("Receipt"+tag) || s.Title.StartsWith("PASS-Receipt"+tag)))))))
                        throw new FrameUnavailable();
                    return regions[i];
                };
            }
            public ScreenObservation Capture() { return source.Capture(); }
            public ScreenObservation Capture(FrameEncoder encoder) { return source.Capture(encoder); }
        }

        static async Task ModelFlow(WindowSurface[] windows,string source,string dest,string page,string code,string task,string tag=null,bool workflow=false)
        {
            var cfg=Settings(); cfg.Mode="independent"; cfg.VisionMaxWidth=1440; cfg.CaptureIntervalMs=180;
            var route=AppRouter.Select(task,WindowSurface.Visible(Win32.VirtualScreen,true));
            if(!route.Select(w=>w.Root).SequenceEqual(windows.Select(w=>w.Root))) throw new Exception("Unexpected model route");
            PrivateView view=null;
            for(int attempt=0;attempt<5 && view==null;attempt++)
            {
                try { view=await Task.Run(()=>new PrivateView(cfg,route,tag,task)); }
                catch(System.Runtime.InteropServices.COMException) {Log("Waiting for accessible window");}
                if(view==null) await Task.Delay(400);
            }
            if(view==null) throw new Exception("Missing accessible content");
            bool tab=false,delivered=false;
            int keys=0,keysActing=0;
            var overlay=new AnnotationWindow();
            var agent=new Agent(cfg,overlay){View=view};
            var fg=Win32.GetForegroundWindow(); var focus=ControlHints.Focus(fg); var pos=Cursor.Position;
            uint last=LastUserInteraction(), clip=ClipboardSequence();
            bool menu=false,drag=false,pasted=false;
            int mouse=0, concurrent=0, actions=0, overlapping=0;
            bool acting=false,started=false;
            Action check=delegate {
                if(clip!=ClipboardSequence()) throw new Exception("Clipboard sequence changed");
                uint now=LastUserInteraction();
                if(now!=last) { last=now; pos=Cursor.Position;fg=Win32.GetForegroundWindow();focus=ControlHints.Focus(fg);return; }
                if(pos!=Cursor.Position) throw new Exception("Unexpected cursor change");
                if(fg!=Win32.GetForegroundWindow() || focus!=ControlHints.Focus(fg)) throw new Exception("Unexpected focus change "+WindowSurface.Class(fg)+" to "+WindowSurface.Class(Win32.GetForegroundWindow()));
            };
            Action<bool> movement=delegate { mouse++; if(acting) overlapping++; if(agent.Pointer!=null && agent.Pointer.IsVisible) concurrent++; agent.NotifyUserMouseActivity(); };
            Action keyboard=delegate { keys++; if(acting) keysActing++; };
            Win32.UserKeyActivity+=keyboard;
            Win32.UserMouseActivity+=movement;
            Win32.EscapePressed+=agent.Stop;
            Win32.StartEscapeMonitor(); Win32.StartMouseMonitor();
            agent.StateChanged+=(state,msg)=>{ acting=state==Phase.Acting;
                if(acting && !started)
                {
                    started=true;
                    if(fg!=Win32.GetForegroundWindow() || focus!=ControlHints.Focus(fg)) Log("Startup focus changed before first action");
                    last=LastUserInteraction(); pos=Cursor.Position;fg=Win32.GetForegroundWindow();focus=ControlHints.Focus(fg);
                }
                if(tag!=null && state==Phase.Thinking && view.Receiver==0)
                {
                    using(var child=System.Diagnostics.Process.Start(System.Diagnostics.Process.GetCurrentProcess().MainModule.FileName,"--drop-target "+tag))
                        view.Receiver=child.Id;
                }
                 if(state==Phase.Error || state==Phase.Watching || state==Phase.Thinking || state==Phase.Done) Log(state+" "+SafeError(msg)); };
            agent.BeforeIndependentInput=(p,d,label)=>{
                check();
                int j=Array.FindIndex(route,w=>w.Root==d.Surface.Root);
                Log("Model "+p.Action+" "+p.Key+" "+p.FileName+" "+(p.WritesText && p.Text.All(Char.IsDigit)?p.Text:"")+" window="+j+" "+p.X+","+p.Y+" end="+p.X2+","+p.Y2);
                bool tabHit=j==2 && tag!=null && p.Action=="click" && d.Point.Y<view.regions[2].Top;
                if((j==0 || j==1) && p.Action=="right_click" && !view.regions[j].Contains(d.Point))
                    throw new TargetChanged("右键位置不在文件列表，重新核对控件中心");
                if(tabHit && !BrowserTabs.IsTab(ControlTarget.CreateClient(),d.Surface,d.Point,view.regions[2]))
                    throw new TargetChanged("标签位置已改变");
                if((j==0 || j==1) && p.Action=="click" && view.regions[j].Contains(d.Point))
                    throw new TargetChanged("测试文件列表不允许单击，请重新核对进度");
                if(d.Drop!=null) Log("Drop "+d.Drop.Kind+" registered="+(FileDrop.Receiver(d.Drop,d.End)!=IntPtr.Zero)+" hit="+WindowSurface.Class(d.Drop.Hit(d.End)));
                if(j<0 || (!tabHit && !view.regions[j].Contains(d.Point)) || !agent.Pointer.IsVisible ||
                    (j<2 && p.Action!="right_click" && p.Action!="drag" && p.Action!="key" && p.Action!="move") ||
                    (p.Action=="drag" && (j!=0 || d.Drop==null || (!(d.Drop.Root==route[1].Root && view.regions[1].Contains(d.End)) && !(tag!=null && d.Drop.Pid==view.Receiver)))) ||
                    (j==1 && p.FileName!=null) || (j==0 && p.Key=="ctrl+v") ||
                    (p.WritesText && (j!=2 || p.Text.Length>12 || !p.Text.All(Char.IsDigit))))
                    throw new Exception("Outside test scope");
            };
            agent.IndependentAction+=(p,label)=>{
                check();
                actions++;
                if(p.Action=="right_click" && label.Contains("系统菜单") && (p.FileName==null || Path.GetFileNameWithoutExtension(p.FileName)=="Extra")) menu=true;
                if(p.Action=="drag" && Path.GetFileNameWithoutExtension(p.FileName)=="Note-"+code)
                {
                    if(label=="已拖放副本") drag=true;
                    if(label.Contains("投递")) delivered=true;
                }
                if(label=="已选标签页") tab=true;
                if(label=="已粘贴文件") pasted=true;
                Log("Executed "+p.Action+" "+label+" latency="+agent.Latency.LastRequestMs+"ms mouse="+mouse);
            };
            try
            {
                Log("Official "+cfg.Model+" autonomous task");
                var run=agent.StartAsync(task);
                await Until(()=>run.IsCompleted || agent.Latency.Requests>22 || (!workflow && agent.WaitingForChange && Timer.ElapsedMilliseconds>32000),120000,"DeepSeek desktop");
                if(!run.IsCompleted)
                {
                    Log("Pending verification web="+Win32.WindowTitle(route[2].Root).StartsWith("PASS-")+" copies="+Directory.GetFiles(dest).Length+" sent="+delivered+" shell="+agent.Pointer.ShellMenus);
                    throw new Exception("Decision limit or waiting");
                }
                await run; check();
                string file="Note-"+code+".txt";
                using(var process=System.Diagnostics.Process.GetCurrentProcess())
                    Log("OEM extension modules="+process.Modules.Cast<System.Diagnostics.ProcessModule>().Count(m=>m.FileName.IndexOf("Lenovo",StringComparison.OrdinalIgnoreCase)>=0));
                Log("Windows="+view.Targets.Length+" shell="+agent.Pointer.ShellMenus+" native popups="+agent.Pointer.NativeMenus+" tab="+tab+" delivered="+delivered+" keys="+keys+" keysActing="+keysActing);
                if(tag!=null && (!tab || !delivered || view.Targets.Length!=4 || agent.Pointer.ShellMenus<1 ||
                    !Win32.WindowTitle(view.Targets[3].Root).Contains("received "+file))) throw new Exception("Tab, menu or receiving process not verified");
                Log("Native menu="+menu+" pasted="+pasted+" drag="+drag+" mouse="+mouse+" concurrent="+concurrent+" acting="+overlapping);
                if(!menu || !drag || !pasted || !agent.Completed || agent.Latency.Requests==0 || !Win32.WindowTitle(route[2].Root).Contains("PASS-"+(tag==null?page:"Receipt"+tag)) ||
                    Directory.GetFiles(dest).Length!=2 || Directory.GetFiles(source).Length!=3 ||
                    File.ReadAllText(Path.Combine(dest,file))!="Original "+code ||
                    File.ReadAllText(Path.Combine(dest,"Extra.txt"))!="Clipboard "+code)
                    throw new Exception("Postcondition failed "+SafeError(agent.Question??""));
                Log("Goals="+agent.GoalCount+" verified="+agent.VerifiedSignals+" recovery="+agent.RecoveryCount);
                if(workflow && agent.GoalCount<2) throw new Exception("No goal decomposition");
                Log("PASS real DeepSeek verified code="+code+" decisions="+agent.Latency.Requests+" actions="+actions+" mouse="+mouse+" concurrent="+concurrent+" acting="+overlapping);
            }
            finally
            {
                Log("Input stats mouse="+mouse+" mouseActing="+overlapping+" keys="+keys+" keysActing="+keysActing+" native="+(agent.Pointer==null?0:agent.Pointer.NativeMenus));
                agent.Stop(); Win32.UserKeyActivity-=keyboard; Win32.UserMouseActivity-=movement;Win32.EscapePressed-=agent.Stop;Win32.StopEscapeMonitor();
                if(agent.Pointer!=null) agent.Pointer.Close(); overlay.Close();
            }
        }
    }
}