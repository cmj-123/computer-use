using System;
using System.Text;
using System.Text.RegularExpressions;

namespace ComputerUse
{
    internal enum NumberCommand { None, Show, Hide, Click }

    internal sealed class NumberRequest
    {
        internal NumberCommand Command;
        internal int Index;
    }

    // Exact local commands for numbered controls. A sentence that merely
    // mentions numbering stays a normal task for the planner.
    internal static class LocalNumbers
    {
        internal const int Max = 48;

        static readonly Regex ShowZh = new Regex(
            @"^(?:请|帮我)?(?:显示|标出|标注|打开|查看)(?:一下)?(?:当前|这个|窗口)?的?(?:控件|按钮|可点)?(?:编号|序号)(?:一下|吧)?$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        static readonly Regex HideZh = new Regex(
            @"^(?:请|帮我)?(?:隐藏|清除|清掉|取消|关闭|收起|去掉)(?:一下)?(?:控件|按钮)?(?:编号|序号)(?:一下|吧)?$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        static readonly Regex ShowEn = new Regex(
            @"^(?:please\s+)?show\s+(?:the\s+)?(?:control\s+)?numbers?$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        static readonly Regex HideEn = new Regex(
            @"^(?:please\s+)?(?:hide|clear|close|remove)\s+(?:the\s+)?(?:control\s+)?numbers?$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        const string Token = @"[0-9０-９零〇一二两三四五六七八九十百]{1,4}";
        static readonly Regex ClickZhExplicit = new Regex(
            @"^(?:请|帮我)?(?:点击|点选|按下|按|选择|选)(?:一下)?(?:第)?(?:编号|序号)\s*(?:第)?\s*(" + Token + @")(?:号|个)?(?:的)?(?:控件|按钮)?$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        static readonly Regex ClickZhBare = new Regex(
            @"^(?:点击|点|选|选择|按)\s*(?:第)?(" + Token + @")(?:号|个)?$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        static readonly Regex ClickEnExplicit = new Regex(
            @"^(?:please\s+)?(?:click|press|choose|pick|select)\s+(?:control\s+|item\s+|number\s+|no\.?\s*|#)([0-9]{1,3})$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        static readonly Regex ClickEnBare = new Regex(
            @"^(?:click|press|choose|pick|select)\s+([0-9]{1,3})$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        internal static NumberRequest Parse(string text, bool numbersVisible)
        {
            string line = Clean(text);
            if (line.Length == 0) return null;
            if (ShowZh.IsMatch(line) || ShowEn.IsMatch(line))
                return new NumberRequest { Command = NumberCommand.Show };
            if (HideZh.IsMatch(line) || HideEn.IsMatch(line))
                return new NumberRequest { Command = NumberCommand.Hide };
            Match match = ClickZhExplicit.Match(line);
            if (!match.Success && numbersVisible)
            {
                match = ClickZhBare.Match(line);
                if (!match.Success) match = ClickEnBare.Match(line);
            }
            if (!match.Success) match = ClickEnExplicit.Match(line);
            if (!match.Success) return null;
            int index = ParseNumber(match.Groups[1].Value);
            return new NumberRequest { Command = NumberCommand.Click, Index = index < 0 ? 0 : index };
        }

        static string Clean(string text)
        {
            if (String.IsNullOrWhiteSpace(text)) return "";
            return text.Trim().TrimEnd('。', '！', '!', '.', '？', '?', '，', ',', '；', ';', '、').Trim();
        }

        // 1..999 for digits, 1..99 for the common Chinese forms. Anything
        // else is -1: callers report that instead of guessing a target.
        internal static int ParseNumber(string token)
        {
            if (String.IsNullOrWhiteSpace(token)) return -1;
            token = token.Trim();
            var digits = new StringBuilder();
            for (int i = 0; i < token.Length; i++)
            {
                char c = token[i];
                if (c >= '0' && c <= '9') digits.Append(c);
                else if (c >= '０' && c <= '９') digits.Append((char)('0' + (c - '０')));
                else { digits.Length = 0; break; }
            }
            if (digits.Length == token.Length)
            {
                int value;
                return Int32.TryParse(digits.ToString(), out value) && value >= 1 && value <= 999 ? value : -1;
            }
            int ten = token.IndexOf('十');
            if (ten >= 0)
            {
                if (token.IndexOf('十', ten + 1) >= 0) return -1;
                string head = token.Substring(0, ten), tail = token.Substring(ten + 1);
                int tens = head.Length == 0 ? 1 : Digit(head);
                int ones = tail.Length == 0 ? 0 : Digit(tail);
                if (tens < 1 || tens > 9 || ones < 0 || ones > 9) return -1;
                int value = tens * 10 + ones;
                return value >= 1 ? value : -1;
            }
            if (token.Length != 1) return -1;
            int single = Digit(token);
            return single >= 1 && single <= 9 ? single : -1;
        }

        static int Digit(string text)
        {
            if (text == null || text.Length != 1) return -1;
            switch (text[0])
            {
                case '零': case '〇': return 0;
                case '一': return 1;
                case '二': case '两': return 2;
                case '三': return 3;
                case '四': return 4;
                case '五': return 5;
                case '六': return 6;
                case '七': return 7;
                case '八': return 8;
                case '九': return 9;
                default: return -1;
            }
        }
    }
}
