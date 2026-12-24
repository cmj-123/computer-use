using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;

namespace ComputerUse
{
    internal enum NaturalIntent { None, Steer, Query, Queue }

    internal sealed class RoutedUtterance
    {
        internal NaturalIntent Kind;
        internal string Body = "";
    }

    // Natural mid-task speech without the old fixed prefixes. Only strong
    // correction / question / follow-up cues match; filler or incidental
    // speech stays ignored so background chatter cannot rewrite a task.
    internal static class IntentRouter
    {
        static readonly Regex Queue = new Regex(
            @"^(?:排队|下一个(?:任务)?|下一项|等(?:一)?下?再|等会儿?再|做完(?:这个|当前|这件)?再|然后帮我|另外帮我|之后帮我|接下来帮我|待会(?:儿)?(?:帮我)?)[，,：:\s]*(.{2,})$",
            RegexOptions.Singleline | RegexOptions.CultureInvariant);

        static readonly Regex Steer = new Regex(
            @"^(?:不对|错了|说错了|改一下|改下|更正一下|纠正一下|等等(?=[，,：:\s])|(?:然后|接着|之后|最后|并且|同时)(?:再|把|帮我|请)?|先别(?:点|动|做|填|弄)?|先不要(?:点|动|做|填|弄)?|不要(?:点|动|做|填|弄)?|别(?:点|动|做|填|弄)(?!的)|只(?!要)|应该是|不是(?:这个|让你|我要的)|我是说|准确地说|把.{0,24}(?:改成|换成|改为))(.{2,})$",
            RegexOptions.Singleline | RegexOptions.CultureInvariant);

        static readonly Regex QueryStart = new Regex(
            @"^(?:为什么|为啥|怎么(?:停|回事|还没|不动|不继续|停了|了)|做到哪|到哪了|到哪步|进度|现在(?:在)?(?:干|做)(?:嘛|什么)|干什么呢|刚才|刚刚|你刚才|你刚刚|结果(?:呢|是什么)?|多少钱|哪一个|哪个是|是什么|在哪(?:里|儿)?|停在哪|卡在哪)",
            RegexOptions.CultureInvariant);

        static readonly Regex QueryCue = new Regex(
            @"[?？]|[吗呢]|多少|哪|什么|怎么|为什么|是不是|有没有|多久|几",
            RegexOptions.CultureInvariant);

        internal static RoutedUtterance Classify(string text)
        {
            if (String.IsNullOrWhiteSpace(text)) return new RoutedUtterance();
            string value = text.Trim();
            var queue = Queue.Match(value);
            if (queue.Success)
            {
                string body = queue.Groups[1].Value.Trim();
                body = body.TrimEnd('。', '，', '！', '.', '!', '?', '？');
                if (body.Length >= 2) return new RoutedUtterance { Kind = NaturalIntent.Queue, Body = body };
            }
            string bare = value.TrimEnd('。', '，', '！', '.', '!', '?', '？');
            if (Steer.IsMatch(bare)) return new RoutedUtterance { Kind = NaturalIntent.Steer, Body = value };
            if (QueryStart.IsMatch(value) && QueryCue.IsMatch(value))
                return new RoutedUtterance { Kind = NaturalIntent.Query, Body = value };
            return new RoutedUtterance();
        }
    }

    // Maps short answers ("2", "第二个", "B") to the option text a model asked
    // for. Free answers pass through unchanged.
    internal static class OptionAnswer
    {
        static readonly Regex Pick = new Regex(
            @"^(?:选项|选|选第|第)?\s*([0-9一二三四五两ABCDE])\s*(?:个|项|条|号)?$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        internal static string Resolve(string answer, string[] options)
        {
            if (options == null || options.Length == 0) return (answer ?? "").Trim();
            string text = (answer ?? "").Trim();
            if (text.Length == 0) return "";
            string bare = text.TrimEnd('。', '，', '！', '.', '!', '?', '？', ',');
            var match = Pick.Match(bare);
            if (match.Success)
            {
                int index = Index(match.Groups[1].Value);
                if (index >= 1 && index <= options.Length) return options[index - 1];
            }
            for (int i = 0; i < options.Length; i++)
                if (String.Equals(Clean(options[i]), Clean(bare), StringComparison.OrdinalIgnoreCase))
                    return options[i];
            return text;
        }

        static string Clean(string value)
        {
            if (String.IsNullOrEmpty(value)) return "";
            var builder = new StringBuilder(value.Length);
            foreach (char c in value.Trim())
                if (!Char.IsWhiteSpace(c)) builder.Append(c);
            return builder.ToString();
        }

        static int Index(string token)
        {
            if (String.IsNullOrEmpty(token)) return 0;
            char c = Char.ToUpperInvariant(token[0]);
            if (c >= '1' && c <= '9') return c - '0';
            if (c >= 'A' && c <= 'E') return c - 'A' + 1;
            switch (c)
            {
                case '一': return 1;
                case '二': case '两': return 2;
                case '三': return 3;
                case '四': return 4;
                case '五': return 5;
                default: return 0;
            }
        }
    }
}
