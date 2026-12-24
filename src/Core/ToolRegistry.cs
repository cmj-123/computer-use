using System;
using System.Collections.Generic;
using System.Text;

namespace ComputerUse
{
    internal enum ToolRisk { Observe, Annotate, Navigate, Input }

    internal sealed class ToolSpec
    {
        internal string Name = "";
        internal string Parameters = "";
        internal string Summary = "";
        internal ToolRisk Risk;
        internal bool Available = true;
        internal string Unavailable = "";
        internal bool IndependentOnly;
    }

    // The single source of truth for which tools exist this round, what they
    // accept, whether they are usable right now and how risky they are. The
    // planner receives Describe(); the executor calls Validate() before running
    // anything. Existing action handlers keep their own safety checks.
    internal sealed class ToolRegistry
    {
        readonly List<ToolSpec> items = new List<ToolSpec>();
        CaptureTools.Discovery capture = new CaptureTools.Discovery();
        readonly bool independent;
        internal bool DelayedCaptureAvailable { get; private set; }

        ToolRegistry(bool independent) { this.independent = independent; }

        internal IList<ToolSpec> All { get { return items; } }
        internal string CaptureDescription { get { return capture.Describe(); } }

        internal static ToolRegistry Create(bool independent, bool captureAvailable)
        {
            var registry = new ToolRegistry(independent);
            registry.DelayedCaptureAvailable = captureAvailable;
            registry.Add("click", "x y [target] [cell] [anchor]", "单击坐标或具名控件；target 为控件原名", ToolRisk.Input, true, "", false);
            registry.Add("double_click", "x y [target]", "双击", ToolRisk.Input, true, "", false);
            registry.Add("right_click", "x y [file]", "右键（可打开菜单）", ToolRisk.Input, true, "", false);
            registry.Add("move", "x y", "移动指针到坐标（不点击）", ToolRisk.Observe, true, "", false);
            registry.Add("drag", "x y x2 y2 [file]", "从起点拖到终点（按住拖动）", ToolRisk.Input, true, "", false);
            registry.Add("scroll", "x y delta(-8..8)", "在坐标处滚动，正数向下", ToolRisk.Input, true, "", false);
            registry.Add("type", "text", "在当前焦点位置输入文字", ToolRisk.Input, true, "", false);
            registry.Add("key", "key", "按键，如 enter、tab、ctrl+a、ctrl+v", ToolRisk.Input, true, "", false);
            registry.Add("wait", "ms(80..5000)", "等待一段时间后重新观察", ToolRisk.Observe, true, "", false);
            registry.Add("fill", "x y text [cell|anchor=end]", "直接写入固定 Office 文档（仅独立模式）", ToolRisk.Input, independent, independent ? "" : "仅独立模式支持", true);
            registry.Add("mark", "x y x2 y2 [note]", "屏幕框线标注（不写入应用）", ToolRisk.Annotate, true, "", false);
            registry.Add("label", "x y note", "屏幕文字气泡标注", ToolRisk.Annotate, true, "", false);
            registry.Add("draw", "points(2..32 对) [note]", "屏幕画笔标注", ToolRisk.Annotate, true, "", false);
            registry.Add("erase", "x y [x2 y2]", "擦除区域内标注", ToolRisk.Annotate, true, "", false);
            registry.Add("clear", "", "清除标注", ToolRisk.Annotate, true, "", false);
            registry.Add("watch", "[monitor=true|false]", "等待画面出现变化；monitor=true 表示持续监看直到变化，普通 watch 约 1.2 秒无变化会自动重查", ToolRisk.Observe, true, "", false);
            registry.Add("zoom", "x y w h", "请求该区域高清放大（一次性，下一轮附上）", ToolRisk.Observe, true, "", false);
            registry.Add("ask", "note [options(1..5)]", "向用户提出一个具体问题，等待补充", ToolRisk.Observe, true, "", false);
            registry.Add("open", "app(应用名称)", "定位或打开本机已安装/常见应用，只传应用名（仅独立模式）", ToolRisk.Navigate, independent, independent ? "" : "仅独立模式支持", true);
            registry.Add("navigate", "url", "打开公开网页（仅独立模式）", ToolRisk.Navigate, independent, independent ? "" : "仅独立模式支持", true);
            registry.Add("plan", "steps(2..4)", "合并可预测的连续小步骤（仅独立模式）", ToolRisk.Input, independent, independent ? "" : "仅独立模式支持", true);
            registry.Add("done", "note [evidence]", "所有结果都已核对后结束任务", ToolRisk.Observe, true, "", false);
            registry.Add("delayed_capture", "seconds(1..15) [expect_change=true|false]", "延时截图：设置倒计时；期间用其他动作打开目标（如右键菜单），到期自动捕获、保存并验证画面变化（预期出现/保持不变由 expect_change 指定）", ToolRisk.Observe, captureAvailable, captureAvailable ? "" : "没有可用的屏幕捕获方式", false);
            registry.capture = CaptureTools.Discover();
            return registry;
        }

        void Add(string name, string parameters, string summary, ToolRisk risk, bool available, string unavailable, bool independentOnly)
        {
            items.Add(new ToolSpec { Name = name, Parameters = parameters, Summary = summary, Risk = risk,
                Available = available, Unavailable = unavailable, IndependentOnly = independentOnly });
        }

        internal ToolSpec Find(string name)
        {
            for (int i = 0; i < items.Count; i++) if (items[i].Name == name) return items[i];
            return null;
        }

        internal bool IsAvailable(string name)
        {
            ToolSpec spec = Find(name);
            return spec != null && spec.Available;
        }

        // Executor-side gate. Existing actions keep their original checks; this
        // adds tool availability and argument preconditions before dispatch.
        internal bool Validate(Plan plan, bool captureAvailable, out string issue)
        {
            issue = "";
            if (plan == null) { issue = "没有可执行的步骤"; return false; }
            ToolSpec spec = Find(plan.Action);
            if (spec == null) { issue = "工具未注册：" + plan.Action; return false; }
            if (plan.Action == "delayed_capture")
            {
                if (!captureAvailable)
                {
                    issue = "工具 delayed_capture 当前不可用：没有可用的屏幕捕获方式。不要重复调用，请根据当前界面改用其他可见方式（例如等画面稳定后核对，或 ask 说明障碍）";
                    return false;
                }
                if (plan.Seconds < 1 || plan.Seconds > 15)
                {
                    issue = "工具 delayed_capture 需要 1–15 秒的 seconds";
                    return false;
                }
            }
            return true;
        }

        internal string Describe()
        {
            var text = new StringBuilder();
            text.Append("本轮实际可用工具与参数（只可调用列表内的 action；请为每步写 precondition（前提）和 expect（可观察的预期结果，短证据优先））：\n");
            for (int i = 0; i < items.Count; i++)
            {
                ToolSpec spec = items[i];
                text.Append("- ").Append(spec.Name);
                if (spec.Parameters.Length > 0) text.Append(' ').Append(spec.Parameters);
                text.Append("：").Append(spec.Summary);
                if (!spec.Available) text.Append("【当前不可用：").Append(spec.Unavailable).Append("】");
                text.Append('\n');
            }
            text.Append(capture.Describe()).Append('\n');
            return text.ToString();
        }
    }
}
