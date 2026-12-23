using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;

namespace ComputerUse
{
    internal enum ControlMode { Guide, Review, Auto }
    internal enum Sense { Vision, Ocr }
    internal enum Phase { Idle, Seeing, Thinking, Confirming, Acting, Watching, Paused, Asking, Done, Error }

    internal class UserError : Exception
    {
        public UserError(string message) : base(message) { }
    }

    internal sealed class TransientModelError : UserError
    {
        public TransientModelError(string message) : base(message) { }
    }

    internal static class Coords
    {
        public static int Pixel(int value, int length)
        {
            if (value < 0 || value > 1000 || length < 1) throw new ArgumentOutOfRangeException();
            return (int)(((long)value * (length - 1) + 500) / 1000);
        }

        public static int Scale(double value, int length)
        {
            if (length <= 1) return 0;
            return (int)Math.Max(0, Math.Min(1000, Math.Round(1000.0 * value / (length - 1))));
        }

        public static Point PointIn(Rectangle area, int x, int y)
        {
            return new Point(area.Left + Pixel(x, area.Width), area.Top + Pixel(y, area.Height));
        }
    }

    // One reply authorizes at most one operation. Field lists are exact and case-sensitive.
    internal sealed class Plan
    {
        public const string Keys = "tab shift+tab enter escape space backspace delete left right up down home end pageup pagedown ctrl+a ctrl+c ctrl+v ctrl+f ctrl+z ctrl+s";
        public string Action { get; private set; }
        public string Note { get; private set; }
        public string Text { get; private set; }
        public string Key { get; private set; }
        public int X { get; private set; }
        public int Y { get; private set; }
        public int X2 { get; private set; }
        public int Y2 { get; private set; }
        public int Delta { get; private set; }
        public int Ms { get; private set; }
        public bool Confirm { get; private set; }
        public bool HasPoint { get { return X >= 0; } }
        public bool HasEnd { get { return X2 >= 0; } }
        public bool IsInput { get { return (HasPoint && Action != "mark") || Action == "type" || Action == "key"; } }

        public static Plan Parse(string input)
        {
            if (String.IsNullOrWhiteSpace(input) || input.Length > 8192) throw Invalid();
            input = input.Trim();
            // Some compatible servers wrap a single JSON object in a Markdown fence.
            string fence = new string((char)96, 3);
            if (input.StartsWith(fence, StringComparison.Ordinal) && input.EndsWith(fence, StringComparison.Ordinal))
            {
                int line = input.IndexOf('\n');
                if (line < 0 || line >= input.Length - 3) throw Invalid();
                string header = input.Substring(0, line).TrimEnd();
                if (header != fence && header != fence + "json") throw Invalid();
                input = input.Substring(line + 1, input.Length - line - 4).Trim();
            }
            Dictionary<string, object> fields;
            try { fields = Json.Object(input); }
            catch (FormatException) { throw Invalid(); }
            var plan = new Plan
            {
                Action = Read(fields, "action", 24), Note = ReadOptional(fields, "note", 800),
                X = -1, Y = -1, X2 = -1, Y2 = -1
            };
            if (fields.ContainsKey("confirm"))
            {
                if (!(fields["confirm"] is bool)) throw Invalid();
                plan.Confirm = (bool)fields["confirm"];
                fields.Remove("confirm");
            }
            switch (plan.Action)
            {
                case "click": case "double_click": case "right_click": case "move":
                case "drag": case "scroll": case "mark":
                    plan.X = Number(fields, "x", 0, 1000);
                    plan.Y = Number(fields, "y", 0, 1000);
                    if (plan.Action == "drag" || (plan.Action == "mark" && fields.ContainsKey("x2")))
                    {
                        plan.X2 = Number(fields, "x2", 0, 1000);
                        plan.Y2 = Number(fields, "y2", 0, 1000);
                        if (plan.Action == "mark" && (plan.X2 <= plan.X || plan.Y2 <= plan.Y)) throw Invalid();
                    }
                    if (plan.Action == "scroll")
                    {
                        plan.Delta = Number(fields, "delta", -8, 8);
                        if (plan.Delta == 0) throw Invalid();
                    }
                    break;
                case "type":
                    plan.Text = Read(fields, "text", 400, true);
                    break;
                case "key":
                    plan.Key = Read(fields, "key", 20).ToLowerInvariant();
                    if (!Keys.Split(' ').Contains(plan.Key)) throw Invalid();
                    break;
                case "wait":
                    plan.Ms = Number(fields, "ms", 80, 5000);
                    break;
                case "watch": case "ask": case "done": break;
                default: throw Invalid();
            }
            if (fields.Count != 0) throw Invalid();
            return plan;
        }

        static string Read(Dictionary<string, object> fields, string name, int max, bool literal = false)
        {
            string value = Json.Get(fields, name) as string;
            fields.Remove(name);
            if (value == null || value.Length == 0 || value.Length > max ||
                (!literal && String.IsNullOrWhiteSpace(value))) throw Invalid();
            foreach (char c in value)
                if ((Char.IsControl(c) && (name != "note" || (c != '\r' && c != '\n' && c != '\t'))) ||
                    (c >= '\u202a' && c <= '\u202e') || (c >= '\u2066' && c <= '\u2069') ||
                    (literal && (c == '\u2028' || c == '\u2029'))) throw Invalid();
            return value;
        }

        static string ReadOptional(Dictionary<string, object> fields, string name, int max)
        {
            if (!fields.ContainsKey(name)) return "";
            return Read(fields, name, max);
        }

        static int Number(Dictionary<string, object> fields, string name, int low, int high)
        {
            object value = Json.Get(fields, name);
            fields.Remove(name);
            if (!(value is int) || (int)value < low || (int)value > high) throw Invalid();
            return (int)value;
        }

        static UserError Invalid()
        {
            return new UserError("模型返回的单步 JSON 不符合动作协议，未执行。请检查模型、输入模式和输出长度。");
        }

        public string Fingerprint()
        {
            return String.Join("|", Action, X, Y, X2, Y2, Key, Text, Delta);
        }

        public string Describe()
        {
            string point = " (" + X + ", " + Y + ")";
            switch (Action)
            {
                case "click": return "单击" + point;
                case "double_click": return "双击" + point;
                case "right_click": return "右键" + point;
                case "move": return "移动到" + point;
                case "drag": return "拖动" + point + " → (" + X2 + ", " + Y2 + ")";
                case "scroll": return (Delta > 0 ? "向下" : "向上") + "滚动 " + Math.Abs(Delta) + " 格" + point;
                case "key": return "按键 " + Key.ToUpperInvariant();
                case "type": return "输入 “" + Text + "”";
                case "mark": return "标注" + point;
                case "wait": return "等待 " + Ms + " ms";
                case "watch": return "等待画面变化";
                case "ask": return "需要补充";
                default: return "完成";
            }
        }
    }

    internal static class Safety
    {
        static readonly string[] Sensitive = {
            "删除", "发送", "发出", "分享", "发布", "付款", "支付", "转账", "购买", "下单", "密码", "密钥",
            "凭证", "验证码", "授权", "同意", "登录", "提交", "覆盖", "清空", "卸载", "安装", "下载", "上传",
            "执行命令", "终端", "关机", "永久", "隐私", "敏感", "注销", "确认", "移除", "保存",
            "send", "submit", "buy", "pay", "share", "post", "publish", "order", "checkout", "delete", "remove",
            "accept", "allow", "password", "token", "secret", "sign in", "log in", "install", "download", "upload",
            "terminal", "command", "overwrite", "save", "confirm", "authorize", "purchase"
        };

        public static bool NeedsReview(ControlMode mode, Plan plan, string task)
        {
            if (!plan.IsInput || mode == ControlMode.Guide) return false;
            if (mode == ControlMode.Review || plan.Confirm || plan.Action == "drag" ||
                plan.Action == "right_click" || plan.Action == "double_click") return true;
            if (plan.Key != null && (" enter space delete backspace ctrl+v ctrl+s ctrl+z ctrl+c ").Contains(" " + plan.Key + " "))
                return true;
            string words = (task + " " + plan.Note + " " + plan.Text).ToLowerInvariant();
            return Sensitive.Any(words.Contains);
        }
    }
}
