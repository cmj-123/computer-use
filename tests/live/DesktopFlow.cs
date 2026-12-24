using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Threading.Tasks;
using System.Drawing;
using NativeUia;
using Cursor=System.Windows.Forms.Cursor;

namespace ComputerUse
{
    internal static partial class LiveProbe
    {
        [System.Runtime.InteropServices.DllImport("user32.dll",EntryPoint="GetClipboardSequenceNumber")]
        static extern uint ClipboardSequence();

        static int DesktopFlow(bool live=false,bool tabs=false,bool workflow=false)
        {
            var app=new Application {ShutdownMode=ShutdownMode.OnExplicitShutdown};
            int exit=1;
            app.Startup+=async delegate {
                string tag=Guid.NewGuid().ToString("N").Substring(0,7);
                string dir=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"flow-"+tag);
                string a="Inbox"+tag,b="Archive"+tag,c="Page"+tag;
                string fixture=new Random().Next(1000,9999).ToString(), name="Note-"+fixture+".txt";
                string source=Path.Combine(dir,a),dest=Path.Combine(dir,b),page=Path.Combine(dir,c+".html");
                Directory.CreateDirectory(source); Directory.CreateDirectory(dest);
                File.WriteAllText(Path.Combine(source,name),"Original "+fixture);
                File.WriteAllText(page,"<!doctype html><title>"+c+"</title><style>body{font:28px Segoe UI;text-align:center}input,button{display:block;width:65%;margin:18px auto;font-size:28px}</style><p>Code "+fixture+"</p><input aria-label='Test code' id='code'><button onclick=\"if(document.getElementById('code').value=='"+fixture+"'){document.title='PASS-"+c+"';this.innerText='Verified';document.body.style.background='#acfac0'}\">Verify</button>");
                string receipt=Path.Combine(dir,"Receipt"+tag+".html");
                if(tabs)
                {
                    File.WriteAllText(receipt,File.ReadAllText(page).Replace(c,"Receipt"+tag).Replace("Code "+fixture,"Enter code from Page"));
                    File.WriteAllText(page,"<!doctype html><title>"+c+"</title><h1 style='font:60px Arial;text-align:center'>Code "+fixture+"</h1>");
                }
                File.WriteAllText(Path.Combine(source,"Extra.txt"),"Clipboard "+fixture);
                if(live) File.WriteAllText(Path.Combine(source,"Note-"+(9999-int.Parse(fixture)).ToString("D4")+".txt"),"Decoy");
                var cursor=new VirtualPointer();
                WindowSurface[] targets=null;
                try
                {
                    string edge=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),@"Microsoft\Edge\Application\msedge.exe");
                    string args="--no-first-run --disable-default-apps --no-default-browser-check --disable-component-update --disable-background-networking --disable-sync --disable-renderer-backgrounding --disable-backgrounding-occluded-windows --force-renderer-accessibility=complete --user-data-dir=\""+Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"desktop-flow-profile")+"\" "+(tabs?"--new-window \""+new Uri(page).AbsoluteUri+"\" \""+new Uri(receipt).AbsoluteUri+"\"":"--app=\""+new Uri(page).AbsoluteUri+"\"");
                    string objective="请从 "+a+" 使用右键菜单复制 Extra.txt 到 "+b+"。在 "+c+" 网页读出 Code。只选编号完全吻合的那一个 Note 文件，分别拖放到归档文件夹 "+b+" 和即将出现的 Drop"+tag+" 接收窗口。切换到 Receipt"+tag+" 浏览器标签页填入该编号并点击 Verify。确认两个副本、接收窗口和网页全部成功后结束。";
                    if(workflow)
                    {
                        objective="打开 Edge，然后"+objective;
                        var workspace=new AppLaunch.Workspace { App="edge",Arguments=args,Accept=w=>w.Title.Contains(c) };
                        if(!AppLaunch.RequestedApps(objective).SequenceEqual(new[]{"edge"})) throw new Exception("Unexpected app request");
                        var launched=await AppLaunch.EnsureAsync(objective,System.Threading.CancellationToken.None,Log,workspace);
                        if(launched.Windows.Count!=1 || !workspace.Accept(launched.Windows[0]) || launched.Completed!=null) throw new Exception("Missing verified launch");
                        Log("PASS new private Edge window verified");
                    }
                    else Process.Start(edge,args).Dispose();
                    await Until(()=>WindowSurface.Visible(Win32.VirtualScreen,true).Any(w=>w.Title.Contains(c) && w.Kind.StartsWith("Chrome_WidgetWin")),18000,"Edge test page");
                    await Task.Delay(850);
                    Process.Start("explorer.exe","/n,\""+source+"\"").Dispose();
                    await Until(()=>WindowSurface.Visible(Win32.VirtualScreen,true).Any(w=>w.Title.Contains(a) && w.Kind=="CabinetWClass"),12000,"source Explorer");
                    Process.Start("explorer.exe","/n,\""+dest+"\"").Dispose();
                    string task="从 "+a+" 复制 Extra.txt 并拖放网页编号对应的文件到 "+b+"，再去 "+c+" 输入编号";
                    int prior=-1, seen=-1;
                    await Until(delegate {
                        var own=WindowSurface.Visible(Win32.VirtualScreen,true).Where(x=>x.Title.Contains(tag)).ToArray();
                        if(seen!=own.Length) {
                            seen=own.Length;
                            foreach(var w in own) Log("Fixture "+w.Kind+" score="+AppRouter.Rank(task,w.Kind,w.Title)+" suffix="+System.Text.RegularExpressions.Regex.Replace(w.Title.Substring(w.Title.IndexOf(tag,StringComparison.Ordinal)+7),@"[^\s\-\u4e00-\u9fa5]","_"));
                        }
                        targets=AppRouter.Select(task,own);
                        if(prior!=targets.Length) {prior=targets.Length; Log("Recognized targets="+prior);}
                        return targets.Length==3;
                    },25000,"automatic test window selection");
                    await Task.Delay(850);
                    targets=AppRouter.Select(task,WindowSurface.Visible(Win32.VirtualScreen,true));
                    if(targets.Length!=3 || !targets[0].Title.Contains(a)||!targets[1].Title.Contains(b)||!targets[2].Title.Contains(c))
                        throw new Exception("Unexpected route");
                    Log("Route "+String.Join(" ",targets.Select(w=>w.Kind)));
                    var config=new AppSettings {VisionMaxWidth=2250};
                    var view=new WindowSource(config,targets);
                    var input=new IndependentInput(ExplorerTarget.CopyRequested(task));
                    if(tabs)
                    {
                        await ModelFlow(targets,source,dest,c,fixture,objective,tag,workflow);
                        exit=0; return;
                    }
                    var browserClient=ControlTarget.CreateClient(); bool printed=false;
                    await Until(delegate {
                        var root=browserClient.ElementFromHandle(targets[2].Root);
                        if(!printed) {
                            var nodes=root.FindAll(TreeScope.TreeScope_Descendants,browserClient.CreateTrueCondition());
                            Log("Browser nodes "+String.Join(",",Enumerable.Range(0,Math.Min(35,nodes.Length)).Select(i=>nodes.GetElement(i).CurrentControlType)));
                            printed=true;
                        }
                        return root.FindFirst(TreeScope.TreeScope_Descendants,browserClient.CreatePropertyCondition(30005,"Test code"))!=null &&
                            root.FindFirst(TreeScope.TreeScope_Descendants,browserClient.CreatePropertyCondition(30005,"Verify"))!=null;
                    },12000,"web controls");
                    if(live)
                    {
                        await ModelFlow(targets,source,dest,c,fixture,"请从 "+a+" 用右键菜单复制 Extra.txt 到 "+b+"，并将与 "+c+" 网页 Code 对应的 Note 文件拖放复制到同一目标文件夹。网页输入框填入该编号并点击 Verify。两个文件和网页成功结果都核对后再结束。不要操作其他文件。");
                        exit=0; return;
                    }
                    var codes=browserClient.ElementFromHandle(targets[2].Root).FindAll(TreeScope.TreeScope_Descendants,
                        browserClient.CreatePropertyCondition(30003,50020));
                    string id=Enumerable.Range(0,codes.Length).Select(i=>codes.GetElement(i).CurrentName)
                        .Single(x=>x!=null && System.Text.RegularExpressions.Regex.IsMatch(x,@"^Code [0-9]{4}$")).Substring(5);
                    if(id!=fixture) throw new Exception("Unexpected browser code");
                    name="Note-"+id+".txt";
                    var fg=Win32.GetForegroundWindow();
                    var focus=ControlHints.Focus(fg);
                    var pos=Cursor.Position;
                    uint clip=ClipboardSequence();
                    uint last=LastUserInteraction(); int changes=0;
                    Action check=delegate {
                        if(ClipboardSequence()!=clip) throw new Exception("System clipboard changed");
                        uint now=LastUserInteraction();
                        if(now!=last) {last=now; changes++; fg=Win32.GetForegroundWindow();focus=ControlHints.Focus(fg);pos=Cursor.Position;return;}
                        if(fg!=Win32.GetForegroundWindow() || focus!=ControlHints.Focus(fg)) throw new Exception("Focus changed "+WindowSurface.Class(fg)+"/"+WindowSurface.Class(focus)+" to "+WindowSurface.Class(Win32.GetForegroundWindow())+"/"+WindowSurface.Class(ControlHints.Focus(Win32.GetForegroundWindow())));
                        if(pos!=Cursor.Position) throw new Exception("Cursor moved");
                    };
                    Func<string,Task> step=async json=>{
                        using(var shot=view.Capture())
                        {
                            var f=new ScreenFrame(shot.DataUrl,"test",shot.Area,DateTime.UtcNow){Surfaces=shot.Surfaces};
                            var p=Plan.Parse(json); Log("Starting "+p.Action); check();
                            var d=input.Resolve(f,p);
                            await cursor.Visit(d.Point,true,check);
                            if(p.HasEnd) await cursor.Visit(d.End,false,check);
                            await Task.Run(()=>input.Execute(d,p,check));
                            cursor.Describe(input.Label,d.Covered);
                            await Task.Delay(200);
                            check();
                            Log("Step "+p.Action+" "+input.Label);
                        }
                    };
                    string extra="",filePoint="",endPoint="",field="",button="";
                    using (var shot=view.Capture())
                    {
                        var uia=ControlTarget.CreateClient();
                        for(int j=0;j<3;j++)
                        {
                            var s=shot.Surfaces[j];
                            var root=uia.ElementFromHandle(s.Root);
                            var nodes=root.FindAll(TreeScope.TreeScope_Descendants,uia.CreateTrueCondition());
                            Log("UIA "+j+" count="+nodes.Length);
                            for(int i=0;i<nodes.Length;i++)
                            {
                                var n=nodes.GetElement(i);
                                string label=n.CurrentName??"";

                                if(!(label.StartsWith("Extra")||label.StartsWith("Note-"+id)||label=="Test code"||label=="Verify")) continue;
                                var r=n.CurrentBoundingRectangle;
                                Log("Found "+j+" type="+n.CurrentControlType+" "+r.left+","+r.top);
                                int x=Coords.Scale((r.left+r.right)/2-s.Bounds.Left+s.Image.Left,shot.Area.Width);
                                int y=Coords.Scale((r.top+r.bottom)/2-s.Bounds.Top,shot.Area.Height);
                                string pair="\"x\":"+x+",\"y\":"+y;
                                if(j==0 && n.CurrentControlType==50007) { if(label.StartsWith("Extra")) extra=pair; else filePoint=pair; }
                                if(j==2&&label=="Test code") field=pair;
                                if(j==2&&label=="Verify") button=pair;
                            }
                            if(j==1) endPoint="\"x2\":"+Coords.Scale(s.Image.Left+s.Image.Width*.72,shot.Area.Width)+",\"y2\":"+Coords.Scale(s.Image.Height*.68,shot.Area.Height);
                        }
                    }
                    await Task.Delay(550); fg=Win32.GetForegroundWindow(); focus=ControlHints.Focus(fg); pos=Cursor.Position;
                    if(filePoint==""||extra=="") throw new Exception("Missing file");
                    bool rejected=false;
                    try { await step("{\"action\":\"right_click\",\"file\":\""+name+"\","+extra+"}"); }
                    catch(TargetChanged e) { rejected=e.Message.Contains("文件名与鼠标"); }
                    if(!rejected) throw new Exception("Expected mismatch rejection");
                    Log("PASS wrong file rejected");
                    await step("{\"action\":\"right_click\",\"file\":\"Extra.txt\","+extra+"}");
                    await step("{\"action\":\"key\",\"key\":\"ctrl+c\"}");
                    await step("{\"action\":\"right_click\","+endPoint.Replace("x2","x").Replace("y2","y")+"}");
                    await step("{\"action\":\"key\",\"key\":\"ctrl+v\"}");
                    if(File.ReadAllText(Path.Combine(dest,"Extra.txt"))!="Clipboard "+id) throw new Exception("Paste failed");
                    await step("{\"action\":\"drag\",\"file\":\""+name+"\","+filePoint+","+endPoint+"}");
                    if(File.ReadAllText(Path.Combine(dest,name))!="Original "+id || !File.Exists(Path.Combine(source,name))) throw new Exception("Copy failed");
                    if(field==""||button=="") throw new Exception("Missing browser controls");
                    await step("{\"action\":\"right_click\","+field+"}");
                    await step("{\"action\":\"key\",\"key\":\"ctrl+a\"}");
                    await step("{\"action\":\"type\",\"text\":\""+id+"\"}");
                    await step("{\"action\":\"click\",\"target\":\"Verify\","+button+"}");
                    await Until(()=>Win32.WindowTitle(targets[2].Root).Contains("PASS-"+c),2000,"browser verification");
                    check(); Log("PASS auto route, file, browser "+id+" cursor, clipboard and foreground checks, external inputs="+changes+"");
                    exit=0;
                }
                catch(Exception e) { Log("FAIL "+e.GetType().Name+" "+SafeError(e.Message)); }
                finally {
                    cursor.Close();
                    foreach(var w in WindowSurface.Visible(Win32.VirtualScreen,true).Where(x=>x.Title.Contains(tag)))
                    {
                        if(tabs && (w.Title.StartsWith("Drop"+tag) || (w.Title.Contains("Receipt"+tag) && w.Kind.StartsWith("Chrome_WidgetWin"))))
                        { try { ControlTarget.Message(w.Root,16,0,0); } catch {} continue; }
                        if(!(w.Title.Contains(a)||w.Title.Contains(b)||w.Title.Contains(c))) continue;
                        if(w.Kind=="CabinetWClass"||w.Kind.StartsWith("Chrome_WidgetWin"))
                            try { ControlTarget.Message(w.Root,16,0,0); } catch {}
                    }
                    app.Shutdown(exit);
                }
            };
            app.Run();
            return exit;
        }
    }
}
