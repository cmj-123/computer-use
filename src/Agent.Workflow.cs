using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace ComputerUse
{
    internal sealed partial class Agent
    {
        Queue<Plan> workflowSteps;
        string workflowName = "";
        string workflowTask = "";
        string lastTask = "";
        readonly List<Plan> trace = new List<Plan>();

        internal string LastTask { get { return lastTask ?? ""; } }
        internal IList<Plan> LastTrace { get { return new List<Plan>(trace); } }

        // Replays a recorded workflow locally. Each step uses the same
        // IndependentStep verification as a model action; if the screen or a
        // control no longer matches, the remaining steps go back to the model.
        internal Task StartWorkflowAsync(WorkflowDefinition workflow, string[] args)
        {
            if (IsRunning) throw new UserError("当前已有任务在运行。");
            if (workflow == null) throw new UserError("找不到这个工作流。");
            if (!settings.Independent) throw new UserError("工作流重放仅支持独立操作模式。");
            List<Plan> steps = workflow.Instantiate(args);
            if (steps.Count == 0) throw new UserError("工作流没有可执行的步骤。");
            workflowSteps = new Queue<Plan>(steps);
            workflowName = workflow.Name;
            workflowTask = String.IsNullOrWhiteSpace(workflow.Task) ? ("运行工作流：" + workflow.Name) : workflow.Task;
            task = "运行工作流：" + workflow.Name;
            Forget();
            revised = LoginPending = scrollSent = false;
            stop = new CancellationTokenSource();
            gate.Reset();
            return LoopAsync(stop.Token);
        }

        async Task<bool> WorkflowStepAsync(ScreenFrame frame, ScreenSampler sampler, int version, CancellationToken token)
        {
            if (workflowSteps.Count == 0)
            {
                workflowSteps = null;
                lastResult = "已完成工作流「" + workflowName + "」";
                Completed = true;
                State(Phase.Done, "已完成工作流 · " + workflowName);
                return true;
            }
            Check(version, token);
            Plan step = workflowSteps.Dequeue();
            string label = "工作流「" + workflowName + "」：" + step.Describe() +
                (step.Think.Length > 0 ? "；" + step.Think : "");
            previous = label;
            State(Phase.Acting, step.Note.Length > 0 ? step.Note : step.Describe());
            try
            {
                await IndependentStep(step, frame, sampler, version, token);
            }
            catch (TargetChanged error)
            {
                var remaining = new StringBuilder(step.Describe());
                while (workflowSteps.Count > 0) remaining.Append(" → ").Append(workflowSteps.Dequeue().Describe());
                workflowSteps = null;
                task = "原任务：" + workflowTask + "\n继续执行工作流「" + workflowName + "」的剩余步骤（之前的步骤已成功，不要重复）：" +
                    remaining + "。控件位置或窗口若有变化，请按当前画面自行调整并完成原目标。";
                previous = "工作流「" + workflowName + "」在此处中断：" + error.Message +
                    "。请从当前画面继续剩余目标，不要重复已成功的步骤。";
                hintFrame = null;
                controls = null;
                cachedHints = "";
                stalled = 0;
                RecoveryCount++;
                if (progress != null) progress.ResetPath();
                State(Phase.Watching, "工作流中断 · 交给模型继续");
                return false;
            }
            hintFrame = null;
            controls = null;
            cachedHints = "";
            Check(version, token);
            return false;
        }
    }
}
