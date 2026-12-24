using System;
using System.Text.RegularExpressions;

namespace ComputerUse
{
    // Exact, single scroll commands only. A compound goal needs the planner.
    internal static class LocalScroll
    {
        static readonly Regex command = new Regex(
            @"^(?:(?:请|帮我)?(?:再)?(?:往|向)(上|下)(?:滚动?|滑动?|翻)(一点点?|一些|一页)?|scroll (up|down)( a little| a bit)?|再来一点点?|再滚一点点?|a little more)$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        static Match Parse(string text)
        {
            return command.Match(text.Trim().TrimEnd('。','！','!','.').Trim());
        }
        internal static bool IsCommand(string text) { return Parse(text).Success; }

        internal static int Delta(string text, int last, long elapsed)
        {
            var m = Parse(text);
            if (!m.Success) return 0;
            if (!m.Groups[1].Success && !m.Groups[3].Success)
                return elapsed >= 0 && elapsed < 15000 ? Math.Sign(last) : 0;
            int amount = m.Groups[2].Value == "一页" ? 7 : m.Groups[2].Success || m.Groups[4].Success ? 1 : 3;
            return m.Groups[1].Value == "上" || m.Groups[3].Value.Equals("up",StringComparison.OrdinalIgnoreCase) ? -amount : amount;
        }
    }
}