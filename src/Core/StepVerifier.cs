using System;
using System.Text.RegularExpressions;

namespace ComputerUse
{
    internal enum StepOutcome { Succeeded, Unverified, Failed, Timeout, Blocked, Cancelled }

    internal sealed class StepResult
    {
        internal StepOutcome Outcome;
        internal string Detail = "";
        internal string Evidence = "";
        internal string Observed = "";
        internal bool Changed;
        internal bool Retryable = true;

        internal bool IsSuccess { get { return Outcome == StepOutcome.Succeeded; } }

        internal string Label
        {
            get
            {
                switch (Outcome)
                {
                    case StepOutcome.Succeeded: return "成功";
                    case StepOutcome.Unverified: return "未验证";
                    case StepOutcome.Timeout: return "超时";
                    case StepOutcome.Blocked: return "受阻";
                    case StepOutcome.Cancelled: return "已取消";
                    default: return "失败";
                }
            }
        }

        internal string Summary
        {
            get
            {
                string text = Label + (Detail.Length > 0 ? "：" + Detail : "");
                if (Evidence.Length > 0 && Detail.IndexOf(Evidence, StringComparison.OrdinalIgnoreCase) < 0)
                    text += "（证据：" + Evidence + "）";
                return text;
            }
        }

        internal static StepResult Succeeded(string detail, string evidence = "", bool changed = false)
        {
            return new StepResult { Outcome = StepOutcome.Succeeded, Detail = detail ?? "", Evidence = evidence ?? "", Changed = changed };
        }

        internal static StepResult Unverified(string detail, bool changed = false)
        {
            return new StepResult { Outcome = StepOutcome.Unverified, Detail = detail ?? "", Changed = changed, Observed = changed ? "changed" : "unchanged" };
        }

        internal static StepResult Failed(string detail, bool retryable = true)
        {
            return new StepResult { Outcome = StepOutcome.Failed, Detail = detail ?? "", Retryable = retryable };
        }

        internal static StepResult Timeout(string detail)
        {
            return new StepResult { Outcome = StepOutcome.Timeout, Detail = detail ?? "", Retryable = true };
        }

        internal static StepResult Cancelled(string detail)
        {
            return new StepResult { Outcome = StepOutcome.Cancelled, Detail = detail ?? "", Retryable = true };
        }

        internal static StepResult From(CaptureOutcome outcome)
        {
            if (outcome == null) return Unverified("延时截图没有返回结果");
            if (outcome.Success)
                return new StepResult { Outcome = StepOutcome.Succeeded, Detail = outcome.Detail, Evidence = outcome.Path, Changed = outcome.Changed };
            return new StepResult { Outcome = StepOutcome.Unverified, Detail = outcome.Detail, Evidence = outcome.Path, Changed = outcome.Changed };
        }
    }

    // Compares the observation after an action with what was expected before
    // it ran. A model's claim or an invoked tool is never treated as success
    // on its own: textual expectations must be visible, and input actions
    // without an explicit expectation report whether the screen actually moved.
    internal static class StepVerifier
    {
        static readonly Regex EffectCue = new Regex(
            @"出现|显示|切换|变为|打开|加载|滚动|下移|列出|包含|结果|页面|列表|卡片|简介|描述|内容|条目",
            RegexOptions.Compiled);

        internal static StepResult Verify(Plan plan, ScreenFrame before, ScreenFrame after, string visibleText)
        {
            if (plan == null) return StepResult.Failed("没有待验证的步骤");
            string expected = plan.Expected ?? "";
            bool changed = before != null && after != null && after.ChangedSince(before);
            string haystack = visibleText ?? "";
            if (expected.Length > 0)
            {
                string evidence = ContainsExpected(haystack, expected);
                if (evidence != null)
                    return StepResult.Succeeded("预期已确认：" + evidence, evidence, changed);
                // Short literal evidence must appear verbatim. A phrase that
                // describes an expected effect ("出现…", "页面变为…") is
                // checked against the actual screen delta, not as a literal
                // string that could never appear in visible text.
                if (expected.Length >= 8 && expected.IndexOf('|') < 0 && EffectCue.IsMatch(expected) && changed)
                    return StepResult.Succeeded("画面已变化，按实际效果继续核对：" + Shorten(expected, 60), "", true);
                return StepResult.Unverified("预期“" + Shorten(expected, 80) + "”未在最新画面或可读文字中确认" +
                    (changed ? "（画面有变化，请核对是否已出现）" : "（画面没有可见变化）"), changed);
            }
            switch (plan.Action)
            {
                case "move": case "wait": case "watch": case "zoom":
                case "navigate": case "open": case "plan": case "ask": case "done":
                    return StepResult.Succeeded("已执行 " + plan.Describe() + (changed ? "；画面已变化" : ""), "", changed);
            }
            if (plan.IsAnnotation)
                return StepResult.Succeeded("已展示标注" + (changed ? "；画面已变化" : ""), "", changed);
            if (plan.IsCapture)
                return StepResult.Succeeded("已设置延时截图倒计时", "", changed);
            if (plan.IsInput)
            {
                if (after == null) return StepResult.Unverified("执行后没有新画面可核对，不能假定操作已生效");
                if (changed) return StepResult.Succeeded("画面已变化", "画面已变化", true);
                return StepResult.Unverified("未观察到可见变化；不要假定操作已经生效，请核对后换方法", false);
            }
            return StepResult.Succeeded("已执行", "", changed);
        }

        // Expected text may list alternatives separated by "|"; any one of
        // them appearing in the readable evidence confirms the expectation.
        internal static string ContainsExpected(string visibleText, string expected)
        {
            if (String.IsNullOrEmpty(visibleText) || String.IsNullOrEmpty(expected)) return null;
            if (visibleText.IndexOf(expected, StringComparison.OrdinalIgnoreCase) >= 0) return expected;
            if (expected.IndexOf('|') < 0) return null;
            foreach (string part in expected.Split('|'))
            {
                string item = part.Trim();
                if (item.Length > 0 && visibleText.IndexOf(item, StringComparison.OrdinalIgnoreCase) >= 0) return item;
            }
            return null;
        }

        static string Shorten(string value, int max)
        {
            if (String.IsNullOrEmpty(value) || value.Length <= max) return value ?? "";
            return value.Substring(0, max) + "…";
        }
    }
}
