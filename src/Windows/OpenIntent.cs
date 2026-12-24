using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace ComputerUse
{
    internal sealed class MissingApp : UserError
    {
        internal MissingApp(string app) : base("本地找不到「"+app+"」。你指的是哪个应用？请说全名，或说“用浏览器打开”加公开服务名。") {}
    }

    // The model selects policy only. It cannot supply a URL, command or new app.
    internal sealed class OpenIntent
    {
        internal bool Foreground, PublicApp, FromModel;
        internal static bool Background(string task)
        {
            return Regex.IsMatch(task,@"后台|别切换|不切换|不要切到前台|别抢焦点|不要打扰|不打扰|不要置前|\bin the background\b",RegexOptions.IgnoreCase);
        }

        internal static string Normalize(string task)
        {
            task=BrowserMode.Plain(task);
            string plain=Regex.Replace(task,@"^((?:请|帮我|麻烦|给我|先)*)(?:在后台|后台|在前台|前台|只在本地|仅在本地|只用本地)\s*(?=(?:帮我|给我)?(?:打开|启动|调出))","$1");
            plain=Regex.Replace(plain,@"^((?:请|帮我|麻烦|给我)*(?:打开|启动))浏览器([。！.!？?\s]*)$","$1Edge$2");
            plain=Regex.Replace(plain,@"^(打开|启动)\s*(?:本地的?|电脑上的)","$1");
            plain=Regex.Replace(plain,@"[，,]\s*(?:不要上网|不联网|(?:别|不要|禁止|不用|无需)(?:用|打开|去)?(?:网页|浏览器|网站|搜索|上网))[。！.!？?\s]*$","");
            return Regex.Replace(plain,@"(?:，|,)?\s*(?:放到前台|切到前台|到前台|放在后台|保持后台|别抢焦点|不要打扰我|不要切到前台|给我看看|给我看|在后台|在前台|in the background)[。！.!？?\s]*$","",RegexOptions.IgnoreCase);
        }

        internal static bool LocalOnly(string task)
        {
            return Regex.IsMatch(task,@"本地|电脑上的|不要上网|不联网|(?:别|不要|禁止|不用|无需)(?:用|打开|去)?(?:网页|浏览器|网站|搜索|上网)|客户端|桌面版");
        }

        // Public lookups do not need the user's desktop or personal tabs. Leave
        // tasks about an existing window, local data or a specific app alone.
        static bool LocalContext(string task)
        {
            const string privateScope=@"文档|桌面|表格|本机|笔记|库里|邮件|剪贴板|微信|聊天|文件夹|资源管理器|记事本|内网|内部|我的|个人|私有|私密|登录|账号|密码|验证码|密钥|历史记录|收藏夹|书签";
            const string existing=@"当前|窗口|屏幕|选中|已经?打开|打开的|已有|现有|这个|这里|本页|标签页|刚才|刚刚|项目中|切到|切换";
            const string mixed=@"不要|不用|禁止|别打开|无需|下载|上传|粘贴|填入|写入|写到|导出|拷贝|复制到|保存|\b(?:Word|Excel|Firefox|Outlook|workspace|folder|desktop|clipboard|history|private|password)\b";
            return String.IsNullOrWhiteSpace(task) || LocalOnly(task) || AppRouter.RefersToCurrent(task) ||
                Regex.IsMatch(task,privateScope+"|"+existing+"|"+mixed,RegexOptions.IgnoreCase|RegexOptions.ECMAScript);
        }
        internal static string SearchBrowser(string task)
        {
            task=BrowserMode.Plain(task);
            if(LocalContext(task)) return null;
            if(!Regex.IsMatch(task,@"搜索|搜一下|搜搜|搜一搜|查找|检索|找一?下|找[些一二三四五六七八九十\d几]|查一?下|查一查|查资料|[上网]搜|(?:浏览器|网上|上网|联网).{0,6}[查搜找]|\b(?:search|look up|find)\b",RegexOptions.IgnoreCase)) return null;
            if(!Regex.IsMatch(task,@"浏览器|上网|网上|全网|联网|互联网|公开(?:资料|信息|网站)|网站|官网|学术论文|论文|文献|网页搜索|\b(?:browser|online|web|papers?)\b|(?:Edge|Chrome)",RegexOptions.IgnoreCase))
                return null;
            return Regex.IsMatch(task,"Chrome|谷歌浏览器",RegexOptions.IgnoreCase)?"chrome":"edge";
        }

        internal static string LookupService(string task)
        {
            if(LocalContext(task)) return null;
            var m=Regex.Match(task,@"^(?:请|帮我|给我|麻烦|你|先)*(?:去|在|到)\s*(?<site>[\p{L}\p{N} +_-]{2,32}?)\s*(?:里|上|中)?(?:帮我|给我)?(?:搜|查找|检索|找|查一下|查一查)");
            return m.Success ? m.Groups["site"].Value.Trim() : null;
        }

        internal static async Task<string> LookupBrowser(ModelClient model,string task,CancellationToken token)
        {
            string direct=SearchBrowser(task);
            if(direct!=null) return direct;
            string name=LookupService(BrowserMode.Plain(task));
            bool? mode=BrowserMode.Requested(task);
            if(name==null || WindowSurface.Visible(Win32.VirtualScreen,true,true).Exists(w=>
                BrowserMode.Accept(w,mode,false) && (AppRouter.Rank(task,w.Kind,w.Title)>=0 || w.Title.IndexOf(name,StringComparison.OrdinalIgnoreCase)>=0))) return null;
            // No matched window. Use the existing text-only policy decision,
            // never a model-supplied command line or a site-specific shortcut.
            var intent=await Decide(model,task,name,false,token);
            return intent.PublicApp && intent.Destination(name,false)!=null ? "edge" : null;
        }

        internal static string WebName(string task)
        {
            var m=Regex.Match(task,@"^(?:请|帮我|麻烦|给我)*(?:(?:用|在)浏览器(?:里|中)?打开\s*(?<site>.+?)|打开\s*(?<site>.+?)(?:网页版|官网|网站))\s*[。！.!？?]*$");
            if(!m.Success) return null;
            string name=m.Groups["site"].Value.Trim();
            return Regex.IsMatch(name,@"^[\p{L}\p{N}][\p{L}\p{N} +_-]{0,49}$") ? AppLaunch.Canonical(name) : null;
        }

        internal static OpenIntent Parse(string json)
        {
            var map=Json.Object(json);
            if(map.Count!=2 || !(Json.Get(map,"foreground") is bool) || !(Json.Get(map,"publicApp") is bool))
                throw new FormatException();
            return new OpenIntent {Foreground=(bool)map["foreground"],PublicApp=(bool)map["publicApp"],FromModel=true};
        }

        internal static async Task<OpenIntent> Decide(ModelClient model,string task,string app,bool launchOnly,CancellationToken token)
        {
            bool back=Background(task);
            bool front=!back && Regex.IsMatch(task,@"前台|切换到|切到|调出|给我看|置前");
            var fallback=new OpenIntent {Foreground=!back && (front || launchOnly)};
            token.ThrowIfCancellationRequested();
            if(model==null || LocalOnly(task) || ((front || back) && Sites.ContainsKey(app)) || (String.IsNullOrWhiteSpace(model.Config.ApiKey) &&
                model.Config.BaseUrl.StartsWith("https://api.deepseek.com",StringComparison.OrdinalIgnoreCase))) return fallback;
            using(var limit=CancellationTokenSource.CreateLinkedTokenSource(token))
            {
                limit.CancelAfter(1800);
                try
                {
                    var result=Parse(await model.LaunchDecision(task,app,limit.Token));
                    if(front || back) result.Foreground=front;
                    return result;
                }
                catch(OperationCanceledException) { token.ThrowIfCancellationRequested(); }
                catch(System.Net.Http.HttpRequestException) {}
                catch(FormatException) {}
                catch(UserError) {}
                catch(System.IO.IOException) {}
            }
            return fallback;
        }

        static readonly Dictionary<string,string> Sites=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase) {
            {"github","github.com"},{"gitlab","gitlab.com"},{"b站","www.bilibili.com"},{"哔哩哔哩","www.bilibili.com"},
            {"bilibili","www.bilibili.com"},{"知乎","www.zhihu.com"},{"淘宝","www.taobao.com"},{"京东","www.jd.com"},
            {"百度","www.baidu.com"},{"抖音","www.douyin.com"},{"小红书","www.xiaohongshu.com"},
            {"deepseek","chat.deepseek.com"},{"深度求索","chat.deepseek.com"},{"chatgpt","chatgpt.com"},
            {"豆包","www.doubao.com"},{"腾讯文档","docs.qq.com"},{"飞书","www.feishu.cn"},
            {"微信","wx.qq.com"},{"网易云音乐","music.163.com"},{"qq邮箱","mail.qq.com"},
            {"youtube","www.youtube.com"},{"notion","www.notion.so"},{"figma","www.figma.com"},
            {"高德地图","www.amap.com"},{"百度地图","map.baidu.com"},{"微博","weibo.com"}
        };

        internal Uri Destination(string app,bool explicitWeb)
        {
            string host;
            if(Sites.TryGetValue(app,out host)) return new Uri("https://"+host+"/");
            if((!explicitWeb && !PublicApp) || !Regex.IsMatch(app,@"^[\p{L}\p{N}][\p{L}\p{N} +_-]{0,49}$") ||
                Regex.IsMatch(app,@"密码|密钥|验证码|账号|内部|内网|合同|身份证|工资|订单|病历|文件|项目|客户|\d{7}|token|secret|password",RegexOptions.IgnoreCase)) return null;
            return new Uri("https://www.bing.com/search?q="+Uri.EscapeDataString(app+" 官网"));
        }
    }
}
