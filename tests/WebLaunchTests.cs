using System;
using System.Threading;
namespace ComputerUse.Tests
{
    internal static partial class Runner
    {
        static void WebLaunchTests()
        {
            Test("Displayed fractions stay attached to the right result and source",delegate {
                Equal("A ¥89.90 B ¥1200.50",WindowHints.Prices("A ￥ 89 .90 B ¥ 1,200 . 50"));
                const string hints="出处 https://example.org/a；标价 ¥89.90；出处 https://example.org/b；标价 ¥89；";
                Func<string,string> verify=text=>TaskBrowser.CheckReport(Plan.Parse(Json.Encode(new {action="done",evidence="title",note=text})),hints);
                Equal("",verify("A ¥89.90 https://example.org/a\nB ¥89 https://example.org/b"));
                IsTrue(verify("A ¥89 https://example.org/a").Length>0);
                IsTrue(verify("A ¥89.90 https://example.org/b").Length>0);
                IsTrue(verify("A https://example.org/c").Length>0);
                var noLink=Plan.Parse(Json.Encode(new {action="done",evidence="title",note="title"}));
                IsTrue(TaskBrowser.CheckReport(noLink,hints,"给出题目和链接").Length>0);
                Equal("",TaskBrowser.CheckReport(noLink,"title","只要标题，不要链接"));
                Equal("https://example.org/item?id=47",WindowHints.PublicLink("https://example.org/item?ref=track&id=47"));
                Equal("",WindowHints.PublicLink("https://example.org/item?id=47&token=hidden"));
                IsFalse(TaskBrowser.LoginRequired("登录 · 搜索"));
                IsTrue(TaskBrowser.LoginRequired("手机扫码安全登录"));
            });
            Test("Navigation only accepts a single public HTTPS destination",delegate {
                Uri uri;
                IsTrue(TaskBrowser.Address("https://example.org/search?q=按钮",out uri));
                foreach(string raw in new[]{"file:///a","javascript:void(0)","http://example.org",
                    "https://localhost/","https://127.0.0.1","https://[::1]/","https://printer.local/",
                    "https://user:pw@example.org","https://example.org:8443","https://example.org/a.exe",
                    "https://example.org/?api_key=secret","https://example.org/\" --flag"})
                    IsFalse(TaskBrowser.Address(raw,out uri));
                foreach(string ip in new[]{"127.0.0.1","192.168.0.1","169.254.169.254","100.64.0.1","172.18.0.2",
                    "198.18.0.2","::1","fe80::1","::ffff:10.0.0.1"}) IsFalse(TaskBrowser.Public(System.Net.IPAddress.Parse(ip)));
                IsTrue(TaskBrowser.Public(System.Net.IPAddress.Parse("1.1.1.1")));
                var plan=Plan.Parse(@"{""action"":""navigate"",""url"":""https://example.org/"",""expect"":""文档""}");
                Equal("https://example.org/",plan.Text);
                Throws(delegate {Plan.Parse(@"{""action"":""navigate"",""url"":""https://example.org/"",""x"":1}");});
            });
            Test("Navigation cannot leave a manually scoped window",delegate {
                var view=new ScriptedView();
                LocalSteps(new[]{@"{""action"":""navigate"",""url"":""https://example.org/""}",@"{""action"":""done""}"},delegate(Agent a){
                    IsTrue(a.StartAsync("核对标题").Wait(4500));
                    IsTrue(a.Completed && a.View==view && a.RecoveryCount==1);
                },view);
            });
            Test("Open request extracts target and honours explicit foreground and local constraints",delegate {
                Equal("github",AppLaunch.Single(OpenIntent.Normalize("帮我在后台打开 GitHub。")));
                Equal("微信",AppLaunch.Single(OpenIntent.Normalize("打开微信，给我看看")));
                Equal("微信",AppLaunch.Single(OpenIntent.Normalize("打开微信到前台")));
                Equal("微信",AppLaunch.Single(OpenIntent.Normalize("打开微信，不要用浏览器")));
                Equal("github",OpenIntent.WebName("用浏览器打开 GitHub。"));
                Equal("微信",OpenIntent.WebName("打开微信网页版"));
                Equal(null,OpenIntent.WebName("不要打开微信官网"));
                IsTrue(OpenIntent.LocalOnly("打开微信，不要用浏览器"));
                IsTrue(OpenIntent.LocalOnly("打开微信客户端"));
                IsFalse(OpenIntent.Decide(null,"打开微信，不要切到前台","微信",true,CancellationToken.None).Result.Foreground);
                IsTrue(OpenIntent.Decide(null,"切换到微信","微信",false,CancellationToken.None).Result.Foreground);
                IsFalse(OpenIntent.Decide(null,"打开微信，查找消息","微信",false,CancellationToken.None).Result.Foreground);
                Throws(delegate { OpenIntent.Decide(null,"打开微信","微信",true,new CancellationToken(true)).Wait(); });
            });
            Test("Routing model cannot choose URL or disclose private names in a search",delegate {
                var intent=OpenIntent.Parse(@"{""foreground"":false,""publicApp"":true}");
                IsTrue(intent.FromModel); IsFalse(intent.Foreground);
                Throws(delegate { OpenIntent.Parse(@"{""foreground"":true,""publicApp"":true,""url"":""bad""}"); });
                Throws(delegate { OpenIntent.Parse(@"{""foreground"":""true"",""publicApp"":true}"); });
                Equal(null,intent.Destination("内部工资系统",true));
                Equal(null,intent.Destination("javascript:bad",true));
                Equal(null,new OpenIntent().Destination("未知应用",false));
                var search=intent.Destination("Example App",false);
                Equal("www.bing.com",search.Host);
                IsTrue(WebLaunch.Matches(search,search.AbsoluteUri));
                IsFalse(WebLaunch.Matches(search,"https://www.bing.com/search?q=wrong"));
                IsFalse(WebLaunch.Matches(search,search.AbsoluteUri+"&q=other"));
                IsFalse(WebLaunch.Matches(search,search.AbsoluteUri.Replace("/search","/other")));
                IsTrue(WebLaunch.Matches(search,search.AbsoluteUri.Replace("%20","+")+"&lang=zh"));
            });
            Test("Web destination verification rejects impostor hosts and credentials",delegate {
                var url=new OpenIntent().Destination("GitHub",false);
                IsTrue(WebLaunch.Matches(url,"github.com/"));
                IsFalse(WebLaunch.Matches(url,"https://github.com.fake.example/"));
                IsFalse(WebLaunch.Matches(url,"https://github.com/team/private"));
                IsFalse(WebLaunch.Matches(url,"https://github.com@fake.example/"));
                IsFalse(WebLaunch.Matches(url,"https://fake@github.com/"));
                IsFalse(WebLaunch.Matches(url,"http://github.com/"));
            });
            Test("Missing app accepts a corrected name or an explicit web instruction",delegate {
                var q=new TaskQueue();
                q.AskAppName(); q.Submit("GitHub",false);
                Equal("打开GitHub",q.Active);
                q.Finish(false,""); q.AskAppName(); q.Submit("用浏览器打开 GitHub",false);
                Equal("用浏览器打开 GitHub",q.Active);
            });
        }
    }
}
