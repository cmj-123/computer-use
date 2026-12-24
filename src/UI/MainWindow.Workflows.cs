using System;

namespace ComputerUse
{
    internal sealed partial class MainWindow
    {
        sealed class PendingWorkflowRun
        {
            internal WorkflowDefinition Definition;
            internal string[] Args;
        }

        readonly WorkflowStore workflows = new WorkflowStore();
        PendingWorkflowRun pendingWorkflow;

        // Local workflow commands: save the last successful trace, list, delete
        // or replay one. Replay is queued like a task so stop/pause/status work.
        bool TryWorkflowCommand(string text)
        {
            if (previewMode) return false;
            WorkflowCommand command = WorkflowCommands.Parse(text);
            if (command == null) return false;
            if (queue.Running)
            {
                SetState("当前有任务在运行，请先完成或停止后再使用工作流", phase);
                return true;
            }
            try
            {
                switch (command.Kind)
                {
                    case WorkflowCommandKind.Save:
                    {
                        string error;
                        WorkflowDefinition definition = WorkflowBuilder.FromTrace(command.Name, agent.LastTask, agent.LastTrace, out error);
                        if (definition == null) { SetState(error, Phase.Error); return true; }
                        workflows.Save(definition);
                        SetState("已保存工作流「" + definition.Name + "」· " + definition.Steps.Count + " 步" +
                            (definition.Inputs > 0 ? "，" + definition.Inputs + " 个输入（多个用 | 分隔）" : "") +
                            "。说“运行工作流 " + definition.Name + "”即可重放。", Phase.Done);
                        return true;
                    }
                    case WorkflowCommandKind.List:
                    {
                        string[] names = workflows.Names();
                        SetState(names.Length == 0
                            ? "还没有保存的工作流。完成一个任务后说“记住为工作流 名称”。"
                            : "工作流（" + names.Length + "）：" + String.Join("、", names), Phase.Done);
                        return true;
                    }
                    case WorkflowCommandKind.Delete:
                    {
                        bool deleted = workflows.Delete(command.Name);
                        SetState(deleted ? "已删除工作流「" + command.Name + "」" : "没有名为「" + command.Name + "」的工作流",
                            deleted ? Phase.Done : Phase.Error);
                        return true;
                    }
                    case WorkflowCommandKind.Run:
                    {
                        WorkflowDefinition definition = workflows.Get(command.Name);
                        if (definition == null)
                            throw new UserError("没有名为「" + command.Name + "」的工作流。说“列出工作流”可查看已保存的名称。");
                        if (command.Args.Length != definition.Inputs)
                            throw new UserError("工作流「" + definition.Name + "」需要 " + definition.Inputs + " 个输入" +
                                (definition.Inputs > 0 ? "（多个用 | 分隔）" : "") + "，这次提供了 " + command.Args.Length + " 个。");
                        pendingWorkflow = new PendingWorkflowRun { Definition = definition, Args = command.Args };
                        string display = "运行工作流：" + definition.Name +
                            (command.Args.Length > 0 ? "（" + String.Join(" | ", command.Args) + "）" : "");
                        if (!queue.Submit(display, false, null)) { pendingWorkflow = null; return true; }
                        RunQueue();
                        return true;
                    }
                }
            }
            catch (UserError error)
            {
                pendingWorkflow = null;
                SetState(error.Message, Phase.Error);
                return true;
            }
            catch (Exception error)
            {
                pendingWorkflow = null;
                SetState("工作流操作失败：" + error.Message, Phase.Error);
                return true;
            }
            return false;
        }
    }
}
