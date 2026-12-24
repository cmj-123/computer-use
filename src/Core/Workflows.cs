using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace ComputerUse
{
    // A recorded workflow is a short local sequence of verified UI actions.
    // Typed text becomes {{text1}}, {{text2}}… inputs; no secrets should be
    // stored and replay always goes through the same per-step verification.
    internal sealed class WorkflowDefinition
    {
        internal string Name = "";
        internal string Task = "";
        internal int Inputs;
        internal List<string> Steps = new List<string>();

        internal List<Plan> Instantiate(string[] args)
        {
            if (args == null) args = new string[0];
            if (args.Length != Inputs)
                throw new UserError("工作流「" + Name + "」需要 " + Inputs + " 个输入" +
                    (Inputs > 0 ? "（多个输入用 | 分隔）" : "") + "，这次提供了 " + args.Length + " 个。");
            var plans = new List<Plan>();
            foreach (string json in Steps)
            {
                var map = Json.Object(json);
                if (String.Equals(Json.Get(map, "action") as string, "type", StringComparison.Ordinal))
                {
                    string text = Json.Get(map, "text") as string ?? "";
                    for (int i = 0; i < args.Length; i++)
                        text = text.Replace("{{text" + (i + 1) + "}}", args[i] ?? "");
                    map["text"] = text;
                }
                plans.Add(Plan.Parse(Json.Encode(map)));
            }
            return plans;
        }
    }

    internal enum WorkflowCommandKind { None, Save, Run, List, Delete }

    internal sealed class WorkflowCommand
    {
        internal WorkflowCommandKind Kind;
        internal string Name = "";
        internal string[] Args = new string[0];
    }

    internal static class WorkflowCommands
    {
        const string NamePattern = @"[A-Za-z0-9_\-\u4e00-\u9fff]{1,20}";
        static readonly Regex Save = new Regex(@"^(?:请|帮我)?(?:记住|保存|存)(?:为|成|一下)?工作流[\s:：]*(" + NamePattern + @")$", RegexOptions.CultureInvariant);
        static readonly Regex Run = new Regex(@"^(?:请|帮我)?(?:运行|执行|跑|重放)(?:一下)?工作流[\s:：]*(" + NamePattern + @")(?:[\s:：]+(.+))?$", RegexOptions.Singleline | RegexOptions.CultureInvariant);
        static readonly Regex List = new Regex(@"^(?:请)?(?:列出|查看|看看|有哪些)(?:所有)?(?:的)?工作流$", RegexOptions.CultureInvariant);
        static readonly Regex Delete = new Regex(@"^(?:请|帮我)?(?:删除|删掉|移除)工作流[\s:：]*(" + NamePattern + @")$", RegexOptions.CultureInvariant);

        internal static WorkflowCommand Parse(string text)
        {
            if (String.IsNullOrWhiteSpace(text)) return null;
            string value = text.Trim().TrimEnd('。', '，', '！', '.', '!', '?', '？').Trim();
            if (value.Length == 0) return null;
            Match match;
            match = Save.Match(value);
            if (match.Success) return new WorkflowCommand { Kind = WorkflowCommandKind.Save, Name = match.Groups[1].Value };
            match = Delete.Match(value);
            if (match.Success) return new WorkflowCommand { Kind = WorkflowCommandKind.Delete, Name = match.Groups[1].Value };
            match = Run.Match(value);
            if (match.Success)
            {
                var command = new WorkflowCommand { Kind = WorkflowCommandKind.Run, Name = match.Groups[1].Value };
                if (match.Groups[2].Success)
                {
                    string raw = match.Groups[2].Value.Trim();
                    if (raw.Length > 0)
                    {
                        string[] parts = raw.Split(new[] { '|', '｜' }, StringSplitOptions.None);
                        for (int i = 0; i < parts.Length; i++) parts[i] = parts[i].Trim();
                        command.Args = parts;
                    }
                }
                return command;
            }
            if (List.IsMatch(value)) return new WorkflowCommand { Kind = WorkflowCommandKind.List };
            return null;
        }
    }

    internal static class WorkflowBuilder
    {
        internal static WorkflowDefinition FromTrace(string name, string task, IList<Plan> trace, out string error)
        {
            error = "";
            if (trace == null || trace.Count == 0)
            {
                error = "还没有可保存的操作记录。先完成一个任务，再说“记住为工作流 " + name + "”。";
                return null;
            }
            var steps = new List<string>();
            int inputs = 0;
            foreach (Plan plan in trace)
            {
                var map = new Dictionary<string, object>();
                switch (plan.Action)
                {
                    case "click":
                    case "double_click":
                        if (String.IsNullOrEmpty(plan.Target))
                        {
                            error = "操作记录里有未命名控件的点击，无法安全重放。工作流只保存带名称控件的点击。";
                            return null;
                        }
                        map["action"] = plan.Action; map["x"] = plan.X; map["y"] = plan.Y; map["target"] = plan.Target;
                        break;
                    case "type":
                        inputs++;
                        map["action"] = "type"; map["text"] = "{{text" + inputs + "}}";
                        break;
                    case "key":
                        map["action"] = "key"; map["key"] = plan.Key;
                        break;
                    case "scroll":
                        map["action"] = "scroll"; map["x"] = plan.X; map["y"] = plan.Y; map["delta"] = plan.Delta;
                        break;
                    case "wait":
                        map["action"] = "wait"; map["ms"] = plan.Ms;
                        break;
                    case "move":
                        map["action"] = "move"; map["x"] = plan.X; map["y"] = plan.Y;
                        break;
                    case "fill":
                    case "drag":
                    case "right_click":
                    case "open":
                    case "navigate":
                        error = "该任务包含暂不支持重放的动作（" + plan.Action + "），未保存工作流。";
                        return null;
                    default:
                        continue; // observations / annotations are not replayed
                }
                steps.Add(Json.Encode(map));
                if (steps.Count >= 40) break;
            }
            if (steps.Count == 0)
            {
                error = "操作记录里没有可重放的步骤（需要点击具名控件、输入、按键、滚动或等待）。";
                return null;
            }
            return new WorkflowDefinition { Name = name, Task = (task ?? "").Trim(), Inputs = inputs, Steps = steps };
        }
    }

    internal sealed class WorkflowStore
    {
        readonly string file;
        readonly object gate = new object();

        internal WorkflowStore(string path = null)
        {
            file = path ?? Path.Combine(Path.GetDirectoryName(AppSettings.Path), "workflows.json");
        }

        internal WorkflowDefinition Get(string name)
        {
            lock (gate)
            {
                foreach (var item in Read()) if (String.Equals(item.Name, name, StringComparison.OrdinalIgnoreCase)) return item;
                return null;
            }
        }

        internal string[] Names()
        {
            lock (gate)
            {
                var list = Read();
                var names = new string[list.Count];
                for (int i = 0; i < list.Count; i++) names[i] = list[i].Name;
                return names;
            }
        }

        internal void Save(WorkflowDefinition workflow)
        {
            if (workflow == null || String.IsNullOrWhiteSpace(workflow.Name)) throw new UserError("工作流名称不能为空。");
            lock (gate)
            {
                var list = Read();
                list.RemoveAll(delegate(WorkflowDefinition item)
                {
                    return String.Equals(item.Name, workflow.Name, StringComparison.OrdinalIgnoreCase);
                });
                list.Add(workflow);
                while (list.Count > 50) list.RemoveAt(0);
                try { Write(list); }
                catch (Exception error) { throw new UserError("无法保存工作流：" + error.Message); }
            }
        }

        internal bool Delete(string name)
        {
            lock (gate)
            {
                var list = Read();
                int removed = list.RemoveAll(delegate(WorkflowDefinition item)
                {
                    return String.Equals(item.Name, name, StringComparison.OrdinalIgnoreCase);
                });
                if (removed == 0) return false;
                try { Write(list); }
                catch (Exception error) { throw new UserError("无法删除工作流：" + error.Message); }
                return true;
            }
        }

        List<WorkflowDefinition> Read()
        {
            var result = new List<WorkflowDefinition>();
            try
            {
                if (!File.Exists(file)) return result;
                var root = Json.Object(File.ReadAllText(file, Encoding.UTF8));
                var items = Json.Get(root, "workflows") as List<object>;
                if (items == null) return result;
                foreach (var raw in items)
                {
                    var map = raw as Dictionary<string, object>;
                    if (map == null) continue;
                    string name = Json.Get(map, "name") as string;
                    if (String.IsNullOrWhiteSpace(name) || name.Length > 20) continue;
                    var def = new WorkflowDefinition
                    {
                        Name = name,
                        Task = Json.Get(map, "task") as string ?? ""
                    };
                    int inputs;
                    if (Int32.TryParse(Json.Get(map, "inputs") as string, NumberStyles.Integer, CultureInfo.InvariantCulture, out inputs))
                        def.Inputs = Math.Max(0, Math.Min(20, inputs));
                    var steps = Json.Get(map, "steps") as List<object>;
                    if (steps != null)
                        foreach (var step in steps)
                        {
                            string json = step as string;
                            if (!String.IsNullOrWhiteSpace(json)) def.Steps.Add(json);
                        }
                    if (def.Steps.Count > 0) result.Add(def);
                }
            }
            catch (Exception) { }
            return result;
        }

        void Write(List<WorkflowDefinition> list)
        {
            var items = new List<object>();
            foreach (var item in list)
                items.Add(new Dictionary<string, object>
                {
                    {"name", item.Name}, {"task", item.Task ?? ""},
                    {"inputs", item.Inputs.ToString(CultureInfo.InvariantCulture)},
                    {"steps", new List<object>(item.Steps.ToArray())}
                });
            string dir = Path.GetDirectoryName(file);
            if (!String.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            string temp = file + ".tmp";
            File.WriteAllText(temp, Json.Encode(new Dictionary<string, object> { {"workflows", items} }), new UTF8Encoding(false));
            if (File.Exists(file)) File.Replace(temp, file, null); else File.Move(temp, file);
        }
    }
}
