using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;

namespace ComputerUse
{
    internal enum ControlMode { Guide, Review, Auto, Independent }
    internal enum Sense { Vision, Ocr }
    internal enum Phase { Idle, Seeing, Thinking, Confirming, Acting, Watching, Paused, Asking, Done, Error }

    internal class UserError : Exception
    {
        public UserError(string message) : base(message) { }
    }

    internal sealed class InvalidAction : UserError
    {
        internal InvalidAction() : base("模型返回的单步 JSON 不符合动作协议，未执行。请检查模型、输入模式和输出长度。") {}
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
        internal string Goals="",Remember="",Evidence="",Expected="",Precondition="",Constraints="",Success="",MemoryNote="";
        internal int Stage;
        public string Note { get; private set; }
        public string Think { get; private set; }
        public List<Plan> Steps { get; private set; }
        public string Text { get; private set; }
        public string Key { get; private set; }
        public string Cell { get; private set; }
        public string Anchor { get; private set; }
        public string Target { get; private set; }
        public string FileName { get; private set; }
        public string[] Options { get; private set; }
        public int X { get; private set; }
        public int Y { get; private set; }
        public int X2 { get; private set; }
        public int Y2 { get; private set; }
        public int Delta { get; private set; }
        public int Ms { get; private set; }
        public int Seconds { get; private set; }
        public bool ExpectChange { get; private set; }
        public bool Monitor { get; private set; }
        public int ZoomX { get; private set; }
        public int ZoomY { get; private set; }
        public int ZoomW { get; private set; }
        public int ZoomH { get; private set; }
        public bool Confirm { get; private set; }
        public bool HasPoint { get { return X >= 0; } }
        public bool WritesText { get { return Action == "type" || Action == "fill"; } }
        public bool HasEnd { get { return X2 >= 0; } }
        public List<Point> Stroke { get; private set; }
        public bool IsAnnotation { get { return Action == "mark" || Action == "draw" || Action == "label" || Action == "erase" || Action == "clear"; } }
        public bool IsInput { get { return (HasPoint && !IsAnnotation) || Action == "type" || Action == "key"; } }
        public bool IsCapture { get { return Action == "delayed_capture"; } }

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
                X = -1, Y = -1, X2 = -1, Y2 = -1, ExpectChange = true
            };
            if ((plan.Action == "click" || plan.Action == "double_click") && fields.ContainsKey("target"))
            {
                plan.Target = Read(fields, "target", 128).Trim();
                if (plan.Target.Length == 0) throw Invalid();
            }
            plan.Think=ReadOptional(fields,"think",240);
            plan.Precondition=ReadOptional(fields,"precondition",160);
            plan.Constraints=ReadOptional(fields,"constraints",200);
            plan.Success=ReadOptional(fields,"success",120);
            plan.MemoryNote=ReadOptional(fields,"memory",160);
            plan.Goals=ReadOptional(fields,"goals",320);
            plan.Expected=ReadOptional(fields,"expect",128);
            plan.Remember=ReadOptional(fields,"remember",128);
            if(fields.ContainsKey("stage")) plan.Stage=Number(fields,"stage",1,8);
            if(plan.Action=="done") plan.Evidence=ReadOptional(fields,"evidence",96);
            if (fields.ContainsKey("confirm"))
            {
                if (!(fields["confirm"] is bool)) throw Invalid();
                plan.Confirm = (bool)fields["confirm"];
                fields.Remove("confirm");
            }
            switch (plan.Action)
            {
                case "plan":
                    var steps = Json.Get(fields, "steps") as List<object>;
                    fields.Remove("steps");
                    if (steps == null || steps.Count < 2 || steps.Count > 4) throw Invalid();
                    var parsed = new List<Plan>();
                    foreach (var item in steps)
                    {
                        var stepMap = item as Dictionary<string, object>;
                        if (stepMap == null) throw Invalid();
                        var step = Plan.Parse(Json.Encode(stepMap));
                        if (!BatchStep(step.Action)) throw Invalid();
                        parsed.Add(step);
                    }
                    plan.Steps = parsed;
                    break;
                case "navigate":
                    plan.Text=Read(fields,"url",1200);
                    break;
                case "open":
                    plan.Text=Read(fields,"app",24);
                    // Any installed/known application name is allowed as a bare
                    // name; never paths, arguments, URLs or shell commands.
                    if(!System.Text.RegularExpressions.Regex.IsMatch(plan.Text,@"^[\p{L}\p{N}][\p{L}\p{N} _+\-]{0,23}$")) throw Invalid();
                    break;
                case "fill": case "click": case "double_click": case "right_click": case "move":
                case "drag": case "scroll": case "mark":
                    plan.X = Number(fields, "x", 0, 1000);
                    plan.Y = Number(fields, "y", 0, 1000);
                    if ((plan.Action=="drag" || plan.Action=="right_click") && fields.ContainsKey("file"))
                    {
                        plan.FileName=Read(fields,"file",255);
                        if (!ExplorerTarget.ValidName(plan.FileName)) throw Invalid();
                    }
                    if ((plan.Action == "click" || plan.Action == "fill") && fields.ContainsKey("cell"))
                    {
                        string cell = Read(fields,"cell",10).ToUpperInvariant();
                        if (!ValidCell(cell)) throw Invalid();
                        plan.Cell = cell;
                    }
                    if ((plan.Action == "click" || plan.Action == "fill") && plan.Cell == null && fields.ContainsKey("anchor"))
                    {
                        plan.Anchor = Read(fields,"anchor",10);
                        if (plan.Anchor != "end" && plan.Anchor != "point") throw Invalid();
                    }
                    if (plan.Action == "fill")
                    {
                        if (plan.Cell == null && plan.Anchor != "end") throw Invalid();
                        plan.Text = Read(fields,"text",400,true);
                        if (String.IsNullOrWhiteSpace(plan.Text)) throw Invalid();
                    }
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
                case "zoom":
                    plan.ZoomX = Number(fields, "x", 0, 1000);
                    plan.ZoomY = Number(fields, "y", 0, 1000);
                    plan.ZoomW = Number(fields, "w", ZoomDetail.MinSizePm, 1000);
                    plan.ZoomH = Number(fields, "h", ZoomDetail.MinSizePm, 1000);
                    if (plan.ZoomX + plan.ZoomW > 1000 || plan.ZoomY + plan.ZoomH > 1000) throw Invalid();
                    break;
                case "erase":
                    plan.X = Number(fields, "x", 0, 1000);
                    plan.Y = Number(fields, "y", 0, 1000);
                    if (fields.ContainsKey("x2") || fields.ContainsKey("y2"))
                    {
                        plan.X2 = Number(fields, "x2", 0, 1000);
                        plan.Y2 = Number(fields, "y2", 0, 1000);
                    }
                    break;
                case "label":
                    plan.X = Number(fields, "x", 0, 1000);
                    plan.Y = Number(fields, "y", 0, 1000);
                    if (plan.Note.Length == 0) throw Invalid();
                    break;
                case "draw":
                    var points = Json.Get(fields, "points") as List<object>;
                    if (points == null || points.Count < 2 || points.Count > 32) throw Invalid();
                    fields.Remove("points");
                    plan.Stroke = new List<Point>();
                    foreach (var item in points)
                    {
                        var pair = item as List<object>;
                        if (pair == null || pair.Count != 2) throw Invalid();
                        plan.Stroke.Add(new Point(Coordinate(pair[0]), Coordinate(pair[1])));
                    }
                    break;
                case "clear": break;
                case "delayed_capture":
                    plan.Seconds = Number(fields, "seconds", 1, 15);
                    if (fields.ContainsKey("expect_change"))
                    {
                        object flag = fields["expect_change"];
                        fields.Remove("expect_change");
                        if (!(flag is bool)) throw Invalid();
                        plan.ExpectChange = (bool)flag;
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
                case "ask":
                    if (fields.ContainsKey("options"))
                    {
                        var raw = Json.Get(fields, "options") as List<object>;
                        fields.Remove("options");
                        if (raw == null || raw.Count < 1 || raw.Count > 5) throw Invalid();
                        var choices = new List<string>();
                        foreach (var item in raw)
                        {
                            string option = item as string;
                            if (option == null) throw Invalid();
                            option = option.Trim();
                            if (option.Length == 0 || option.Length > 20) throw Invalid();
                            foreach (char c in option)
                                if (Char.IsControl(c) || (c >= '\u202a' && c <= '\u202e') || (c >= '\u2066' && c <= '\u2069'))
                                    throw Invalid();
                            choices.Add(option);
                        }
                        plan.Options = choices.ToArray();
                    }
                    break;
                case "watch":
                    if (fields.ContainsKey("monitor"))
                    {
                        object flag = fields["monitor"];
                        fields.Remove("monitor");
                        if (!(flag is bool)) throw Invalid();
                        plan.Monitor = (bool)flag;
                    }
                    break;
                case "done": break;
                default: throw Invalid();
            }
            if (fields.Count != 0) throw Invalid();
            return plan;
        }

        static bool BatchStep(string action)
        {
            return action == "click" || action == "double_click" || action == "type" ||
                action == "key" || action == "scroll" || action == "wait" || action == "move";
        }

        internal static bool ValidCell(string cell)
        {
            if (String.IsNullOrEmpty(cell) || cell.Length > 10) return false;
            int i = 0, column = 0, row = 0;
            while (i < cell.Length && cell[i] >= 'A' && cell[i] <= 'Z')
            {
                if (i >= 3) return false;
                column = column*26 + cell[i++] - 'A' + 1;
            }
            if (column == 0 || column > 16384 || i == cell.Length || cell[i] == '0') return false;
            for (; i < cell.Length; i++)
            {
                if (cell[i] < '0' || cell[i] > '9') return false;
                row = row*10 + cell[i]-'0';
                if (row > 1048576) return false;
            }
            return row > 0;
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

        static int Coordinate(object value)
        {
            if (!(value is int) || (int)value < 0 || (int)value > 1000) throw Invalid();
            return (int)value;
        }

        static UserError Invalid()
        {
            return new InvalidAction();
        }

        public string Fingerprint()
        {
            return String.Join("|", Action, X, Y, X2, Y2, Key, Text, Delta, Cell, Anchor,FileName,Target,
                ZoomX, ZoomY, ZoomW, ZoomH, Seconds, ExpectChange ? 1 : 0, Monitor ? 1 : 0);
        }

        public string Describe()
        {
            string point = " (" + X + ", " + Y + ")";
            switch (Action)
            {
                case "plan": return "连续执行 " + (Steps == null ? 0 : Steps.Count) + " 步";
                case "navigate": return "访问公开网页";
                case "open": return "定位应用 "+Text;
                case "click": return "单击" + point;
                case "double_click": return "双击" + point;
                case "right_click": return "右键" + FileName + point;
                case "move": return "移动到" + point;
                case "drag": return "拖动" + FileName + point + " → (" + X2 + ", " + Y2 + ")";
                case "scroll": return (Delta > 0 ? "向下" : "向上") + "滚动 " + Math.Abs(Delta) + " 格" + point;
                case "key": return "按键 " + Key.ToUpperInvariant();
                case "type": return "输入 “" + Text + "”";
                case "fill": return "填写 “" + Text + "”";
                case "label": return "文字标注" + point;
                case "draw": return "画笔标注";
                case "erase": return "擦除标注" + point;
                case "clear": return "清除标注";
                case "mark": return "标注" + point;
                case "wait": return "等待 " + Ms + " ms";
                case "watch": return "等待画面变化";
                case "zoom": return "放大区域 (" + ZoomX + ", " + ZoomY + ") " + ZoomW + "×" + ZoomH;
                case "delayed_capture": return "延时截图 " + Seconds + " 秒后捕获";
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
            if (!plan.IsInput || mode == ControlMode.Guide || mode == ControlMode.Independent) return false;
            if (mode == ControlMode.Review || plan.Confirm || plan.Action == "drag" ||
                plan.Action == "right_click" || plan.Action == "double_click") return true;
            if (plan.Key != null && (" enter space delete backspace ctrl+v ctrl+s ctrl+z ctrl+c ").Contains(" " + plan.Key + " "))
                return true;
            string words = (task + " " + plan.Note + " " + plan.Text).ToLowerInvariant();
            return Sensitive.Any(words.Contains);
        }
    }
}
