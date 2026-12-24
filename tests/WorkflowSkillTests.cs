using System;
using System.Collections.Generic;
using System.IO;

namespace ComputerUse.Tests
{
    internal static partial class Runner
    {
        static void WorkflowSkillTests()
        {
            Test("Workflow commands parse save, run, list and delete", delegate
            {
                var command = WorkflowCommands.Parse("记住为工作流 周五报账");
                Equal(WorkflowCommandKind.Save, command.Kind);
                Equal("周五报账", command.Name);
                Equal(WorkflowCommandKind.Save, WorkflowCommands.Parse("保存成工作流 周五报账。").Kind);
                command = WorkflowCommands.Parse("运行工作流 周五报账：12月|8100");
                Equal(WorkflowCommandKind.Run, command.Kind);
                Equal("周五报账", command.Name);
                Equal(2, command.Args.Length);
                Equal("12月", command.Args[0]); Equal("8100", command.Args[1]);
                command = WorkflowCommands.Parse("运行工作流 周五报账");
                Equal(0, command.Args.Length);
                Equal("清空表格", WorkflowCommands.Parse("执行一下工作流 清空表格").Name);
                Equal(WorkflowCommandKind.List, WorkflowCommands.Parse("列出工作流").Kind);
                Equal(WorkflowCommandKind.List, WorkflowCommands.Parse("查看所有工作流？").Kind);
                command = WorkflowCommands.Parse("删除工作流 周五报账");
                Equal(WorkflowCommandKind.Delete, command.Kind);
                Equal("周五报账", command.Name);
                IsTrue(WorkflowCommands.Parse("打开工作流文件夹") == null);
                IsTrue(WorkflowCommands.Parse("工作流是什么") == null);
                IsTrue(WorkflowCommands.Parse("运行工作流 ../evil") == null);
            });

            Test("Workflow builder parameterizes typed text and rejects unsafe traces", delegate
            {
                var trace = new List<Plan>
                {
                    Plan.Parse(@"{""action"":""click"",""x"":100,""y"":200,""target"":""输入框""}"),
                    Plan.Parse(@"{""action"":""type"",""text"":""旧文本""}"),
                    Plan.Parse(@"{""action"":""key"",""key"":""enter""}"),
                    Plan.Parse(@"{""action"":""click"",""x"":300,""y"":400,""target"":""保存(S)""}"),
                    Plan.Parse(@"{""action"":""type"",""text"":""第二段""}")
                };
                string error;
                var definition = WorkflowBuilder.FromTrace("测试流程", "填表", trace, out error);
                IsTrue(definition != null);
                Equal(5, definition.Steps.Count);
                Equal(2, definition.Inputs);
                var plans = definition.Instantiate(new[] { "标题\"一", "8100" });
                Equal(5, plans.Count);
                Equal("标题\"一", plans[1].Text);
                Equal("8100", plans[4].Text);
                Equal("输入框", plans[0].Target);
                Equal("保存(S)", plans[3].Target);
                Throws(delegate { definition.Instantiate(new[] { "onlyone" }); });

                IsTrue(WorkflowBuilder.FromTrace("x", "t", new List<Plan> { Plan.Parse(@"{""action"":""click"",""x"":10,""y"":20}") }, out error) == null);
                IsTrue(error.Contains("未命名"));
                IsTrue(WorkflowBuilder.FromTrace("x", "t", new List<Plan> { Plan.Parse(@"{""action"":""fill"",""x"":1,""y"":2,""anchor"":""end"",""text"":""x""}") }, out error) == null);
                IsTrue(error.Contains("暂不支持"));
                IsTrue(WorkflowBuilder.FromTrace("x", "t", new List<Plan>(), out error) == null);
            });

            Test("Workflow store round trips, replaces by name and tolerates corruption", delegate
            {
                string dir = Path.Combine(Path.GetTempPath(), "cu-wf-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(dir);
                try
                {
                    string file = Path.Combine(dir, "workflows.json");
                    var store = new WorkflowStore(file);
                    var trace = new List<Plan>
                    {
                        Plan.Parse(@"{""action"":""click"",""x"":10,""y"":20,""target"":""输入框""}"),
                        Plan.Parse(@"{""action"":""type"",""text"":""hello""}"),
                        Plan.Parse(@"{""action"":""key"",""key"":""enter""}")
                    };
                    string error;
                    var definition = WorkflowBuilder.FromTrace("测试流程", "填表", trace, out error);
                    store.Save(definition);
                    Equal(1, store.Names().Length);
                    var loaded = new WorkflowStore(file).Get("测试流程");
                    IsTrue(loaded != null);
                    Equal(3, loaded.Steps.Count);
                    Equal(1, loaded.Inputs);
                    Equal("你好", loaded.Instantiate(new[] { "你好" })[1].Text);

                    var shorter = WorkflowBuilder.FromTrace("测试流程", "填表", new List<Plan>
                    {
                        Plan.Parse(@"{""action"":""click"",""x"":10,""y"":20,""target"":""按钮""}"),
                        Plan.Parse(@"{""action"":""type"",""text"":""x""}")
                    }, out error);
                    store.Save(shorter);
                    Equal(1, store.Names().Length);
                    Equal(2, store.Get("测试流程").Steps.Count);

                    store.Save(WorkflowBuilder.FromTrace("另一个", "别的", trace, out error));
                    Equal(2, store.Names().Length);
                    IsTrue(store.Delete("测试流程"));
                    IsFalse(store.Delete("测试流程"));
                    Equal(1, store.Names().Length);
                    IsTrue(store.Get("测试流程") == null);

                    File.WriteAllText(file, "not json");
                    Equal(0, new WorkflowStore(file).Names().Length);
                }
                finally { try { Directory.Delete(dir, true); } catch (Exception) { } }
            });
        }
    }
}
