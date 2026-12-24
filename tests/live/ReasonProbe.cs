using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace ComputerUse
{
    internal static partial class LiveProbe
    {
        static async Task<int> ReasonCheck()
        {
            var config=Settings();
            config.Mode="independent";
            using(var model=new ModelClient(config))
            using(var session=new RealtimeSession(model))
            using(var stop=new CancellationTokenSource(65000))
            {
                foreach(var task in new[]{"去闲鱼找一下电机","给我找一些大模型的论文"})
                {
                    var state=new TaskProgress(task);
                    var tool=await session.DecideAsync(task,null,Agent.ToolHint+"当前只有画图窗口，没有其他可见入口。","画图","",stop.Token,state.Reason);
                    Log(tool.Describe()+" "+tool.Goals);
                    if(tool.Action!="open" || !new[]{"浏览器","Edge","Chrome"}.Contains(tool.Text) || tool.Goals.Length==0) return 4;
                    state.Observe(tool);
                    var first=await session.DecideAsync(task,null,Agent.BrowserReady+state.Hint()+"\n浏览器 控件中心：输入框搜索 x=480 y=361；按钮搜索 x=760 y=361","新标签页",tool.Describe()+"，已定位",stop.Token,state.Reason);
                    Log(first.Describe()+" "+first.Goals+" "+first.Expected);
                    if(first.Action!="click" || Math.Abs(first.X-480)>20 || Math.Abs(first.Y-361)>20) return 2;
                    state.Observe(first);
                    bool gate=task.Contains("闲鱼");
                    if(gate) state.Failed("此前路径无法使用，需要重新决定");
                    string view=gate?"闲鱼 页面显示 请先登录后查看，扫码登录，无其他内容":
                        "公开论文索引。可见文字 Large Language Models for Science (Lin, 2025)；可见文字 Efficient Large Language Models (Kim, 2024)。列表已到底。";
                    var answer=await session.DecideAsync(task,null,state.Hint()+"\n"+view,gate?"闲鱼":"论文索引","查询已执行，当前页面已经加载完成",stop.Token,state.Reason);
                    Log(answer.Action+" "+answer.Note);
                    if(gate ? answer.Action!="ask" || !answer.Note.Contains("登录") :
                        answer.Action!="done" || !answer.Note.Contains("Science") || !answer.Note.Contains("Efficient")) return 3;
                }
                return 0;
            }
        }
    }
}
