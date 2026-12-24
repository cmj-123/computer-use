using System;
using System.Threading;
using System.Threading.Tasks;

namespace ComputerUse
{
    internal static partial class LiveProbe
    {
        static async Task<int> WebProbe()
        {
            using(var model=new ModelClient(Settings()))
            using(var stop=new CancellationTokenSource(20000))
            {
                var token=stop.Token;
                await PackagedApps.Prepare();
                Log("Local index ready");
                var foreground=await OpenIntent.Decide(model,"打开 GitHub","github",true,token);
                var background=await OpenIntent.Decide(model,"打开 GitHub，然后帮我整理开源项目的信息，做好后告诉我","github",false,token);
                Log("Model decisions "+foreground.Foreground+" "+background.Foreground);
                if(!foreground.FromModel || !background.FromModel || !foreground.Foreground || background.Foreground)
                    throw new Exception("Unexpected model focus decision");
                bool web=false;
                var result=await AppLaunch.EnsureAsync("打开 GitHub",token,msg=>{
                    Log(msg);
                    if(msg.Contains("本地未找到")) web=true;
                },null,model);
                if(!web || result.Completed==null || result.Windows.Count!=1 || !result.Completed.Contains("网页版"))
                    throw new Exception("Expected verified web fallback");
                var w=result.Windows[0];
                Log("PASS local miss, browser host verified, foreground="+(Win32.GetForegroundWindow()==w.Root));
                var active=Win32.GetForegroundWindow();
                var reuse=await AppLaunch.EnsureAsync("后台打开 GitHub",token,Log,null,model);
                if(reuse.Windows.Count!=1 || reuse.Windows[0].Root!=w.Root || active!=Win32.GetForegroundWindow())
                    throw new Exception("Background reuse or focus changed");
                Log("PASS verified browser reused without another activation");
                return 0;
            }
        }
    }
}
