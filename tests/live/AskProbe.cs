using System;
using System.Drawing;
using System.Windows;
using System.Threading.Tasks;

namespace ComputerUse
{
    internal static partial class LiveProbe
    {
        // No desktop capture, control handles or input destinations in this fixture.
        sealed class TwoRecords : IIsolatedSource
        {
            public volatile bool Updated;
            public Rectangle Area { get { return new Rectangle(0,0,720,260); } }
            readonly AppSettings settings;
            public TwoRecords(AppSettings config) { settings=config; }
            public ScreenObservation Capture()
            {
                var image=new Bitmap(Area.Width,Area.Height);
                using(var g=Graphics.FromImage(image))
                using(var font=new Font("Microsoft YaHei UI",24))
                {
                    g.Clear(Color.White);
                    g.DrawString("王明     设计部     3152",font,Brushes.Black,50,40);
                    g.DrawString("王明     采购部     "+(Updated?"8467":"9274"),font,Brushes.Black,50,145);
                }
                var shot=Screen.Encode(settings,image,Area,IntPtr.Zero,"人员编号");
                shot.Surfaces=new WindowSurface[0];
                return shot;
            }
        }

        static int AskProbe()
        {
            var config=Settings();
            config.Mode="independent";
            var app=new Application {ShutdownMode=ShutdownMode.OnExplicitShutdown};
            int result=1;
            app.Startup+=async delegate {
                var window=new MainWindow(false,false,config);
                try
                {
                    var view=new TwoRecords(config);
                    var agent=window.TestAgent;
                    agent.View=view;
                    string answer="";
                    agent.StateChanged+=(state,text)=>{
                        if (state==Phase.Done) answer=text;
                        if (state==Phase.Done || state==Phase.Asking || state==Phase.Error) Log(state+" "+SafeError(text));
                    };
                    window.Show();
                    window.island.More.IsEnabled=false;
                    window.island.Input.Text="告诉我王明的人员编号，只报我需要的那一个。";
                    window.SendDraft(false);
                    await Until(()=>agent.Asking || !agent.IsRunning,20000,"waiting for question");
                    if(!agent.Asking || agent.Latency.Requests!=1 || !agent.Question.Contains("部"))
                        throw new Exception("Expected a specific question before guessing");
                    await Task.Delay(600);
                    if(agent.Latency.Requests!=1) throw new Exception("Extra request while waiting");
                    view.Updated=true;
                    window.island.Input.Text="采购部的";
                    window.SendDraft(false);
                    await Until(()=>!agent.IsRunning || agent.Asking,20000,"waiting for answer");
                    if(!agent.Completed || !answer.Contains("8467") || answer.Contains("3152") || answer.Contains("9274"))
                        throw new Exception("Unverified response");
                    Log("PASS ambiguous name resolved against updated image in "+agent.Latency.Requests+" requests");
                    result=0;
                }
                catch(Exception error) { Log("FAIL "+SafeError(error.Message)); }
                finally { window.Close(); app.Shutdown(result); }
            };
            app.Run();
            return result;
        }
    }
}
