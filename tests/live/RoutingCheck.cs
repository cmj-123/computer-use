using System;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Threading.Tasks;
using Forms=System.Windows.Forms;

namespace ComputerUse
{
    internal static partial class LiveProbe
    {
        sealed class BackgroundPanel : Forms.Form
        {
            protected override bool ShowWithoutActivation {get{return true;}}
        }

        static void ModalPad()
        {
            using(var owner=new BackgroundPanel {Text="RoutePanel",ClientSize=new Size(360,240),StartPosition=Forms.FormStartPosition.CenterScreen})
            using(var dialog=new BackgroundPanel {Text="RouteOptions",ClientSize=new Size(330,180),StartPosition=Forms.FormStartPosition.CenterScreen})
            using(var timeout=new Forms.Timer {Interval=22000})
            {
                var button=new Forms.Button {Text="应用选项",Bounds=new Rectangle(100,60,130,60)};
                dialog.Controls.Add(button);
                button.Click+=delegate {owner.Text="RoutePanel PASS";owner.Enabled=true;dialog.Close();};
                owner.Shown+=delegate {dialog.Show(owner);owner.Enabled=false;};
                timeout.Tick+=delegate {owner.Close();};
                timeout.Start();
                Forms.Application.Run(owner);
            }
        }

        [System.Runtime.InteropServices.DllImport("user32.dll",EntryPoint="ShowWindowAsync")]
        static extern bool MinimizeFixture(IntPtr hwnd,int command);

        static async Task CheckRoutingAsync()
        {
            var cfg=new AppSettings {Mode="independent"};
            using(var one=new TestPad(cfg,"--native-pad"))
            using(var two=new TestPad(cfg,"--wpf-pad"))
            {
                await Until(()=>one.Ready(false) && two.Ready(false),5500,"two independent windows");
                var windows=new[]{one.Surface,two.Surface};
                var picked=AppRouter.Select("看看当前窗口",windows,two.Surface);
                if(picked.Length!=1 || picked[0].Root!=two.Surface.Root) throw new Exception("Wrong context");
                bool held=false;
                try { AppRouter.Select("查看Computer Use Test",windows); }
                catch(WindowChoice) { held=true; }
                if(!held) throw new Exception("Same title was not guarded");
                Log("PASS identical titles require disambiguation only without current-window context");
                if(!MinimizeFixture(one.Surface.Root,7)) throw new Exception("Cannot minimize test window");
                await Until(()=>WindowSurface.IsIconic(one.Surface.Root),2000,"minimize");
                var candidates=WindowSurface.Visible(Win32.VirtualScreen,true,true).Where(w=>w.Pid==one.Surface.Pid);
                var minimized=AppRouter.Select("查看Computer Use Test",candidates).Single();
                if(!AppLaunch.RestoreBound(minimized)) throw new Exception("Cannot restore fixture");
                await Until(()=>one.Surface.Matches(),3000,"restore");
                Log("PASS minimized target found and restored");
            }

            using(var child=Process.Start(new ProcessStartInfo(Process.GetCurrentProcess().MainModule.FileName,"--modal-pad")
                {UseShellExecute=false,CreateNoWindow=true}))
            {
                WindowSurface owner=null;
                try
                {
                    await Until(delegate {
                        owner=WindowSurface.Visible(Win32.VirtualScreen,true).FirstOrDefault(w=>w.Pid==child.Id && w.Title=="RoutePanel");
                        return owner!=null && !WindowSurface.IsWindowEnabled(owner.Root);
                    },5000,"disabled owner");
                    var modal=owner.ActiveDialog();
                    if(modal==null || modal.Title!="RouteOptions") throw new Exception("No verified native dialog");
                    bool blocked=false;
                    try { using(new WindowSource(cfg,owner).Capture()) {} }
                    catch(FrameUnavailable) { blocked=true; }
                    if(!blocked) throw new Exception("Manual selection escaped into modal");
                    var source=new WindowSource(cfg,owner){DiscoveryTask="查看RoutePanel"};
                    using(var shot=source.Capture())
                    {
                        var view=shot.Surfaces.Single();
                        if(view.Root!=modal.Root || view.Pid!=owner.Pid) throw new Exception("Modal scope");
                        var frame=new ScreenFrame(shot.DataUrl,shot.ForegroundTitle,shot.Area,DateTime.UtcNow){Surfaces=shot.Surfaces};
                        bool complete;
                        var map=new ControlMap();
                        var hints=WindowHints.Describe(frame,delegate{},out complete,false,null,map);
                        if(!complete || !hints.Contains("按钮应用选项")) throw new Exception("Missing dialog button hint");
                        var client=ControlTarget.CreateClient();
                        var node=client.ElementFromHandle(view.Root).FindFirst(NativeUia.TreeScope.TreeScope_Descendants,client.CreatePropertyCondition(30005,"应用选项"));
                        var rect=WindowHints.Box(node);
                        int x=Coords.Scale(rect.Left+rect.Width/2-view.Bounds.Left,frame.Area.Width);
                        int y=Coords.Scale(rect.Top-4-view.Bounds.Top,frame.Area.Height);
                        var plan=Plan.Parse(Json.Encode(new {action="click",target="应用选项",x=x,y=y}));
                        var input=new IndependentInput();
                        var dest=input.Resolve(frame,plan,map);
                        if(!rect.Contains(dest.Point)) throw new Exception("Near miss not corrected");
                        await Task.Run(()=>input.Execute(dest,plan,delegate{}));
                        await Until(()=>Win32.WindowTitle(owner.Root)=="RoutePanel PASS",2500,"dialog click");
                        if(view.Matches()) throw new Exception("Stale dialog valid");
                    }
                    using(var after=source.Capture())
                        if(after.Surfaces.Single().Root!=owner.Root) throw new Exception("Did not return to owner");
                    Log("PASS dialog detected, manual scope stayed fixed, 4px miss corrected, parent restored");
                }
                finally
                {
                    if(owner!=null && WindowSurface.Owner(owner.Root)==child.Id)
                        CloseTestWindow(owner.Root,0x10,IntPtr.Zero,IntPtr.Zero);
                }
            }
        }

        static int RoutingCheck()
        {
            try { CheckRoutingAsync().GetAwaiter().GetResult();return 0; }
            catch(Exception ex) { Log("FAIL "+SafeError(ex.Message));return 1; }
        }
    }
}
