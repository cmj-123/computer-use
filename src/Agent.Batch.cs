using System;
using System.Threading;
using System.Threading.Tasks;

namespace ComputerUse
{
    internal sealed partial class Agent
    {
        // Predict several deterministic steps in one model turn (OpenAI CUA
        // batches actions the same way) but still validate and execute each
        // step against a fresh frame. Any mismatch stops the batch and hands
        // the completed prefix back to the planner.
        async Task<bool> RunBatchAsync(Plan plan, ScreenFrame frame, ScreenSampler sampler, int version, CancellationToken token)
        {
            int count = plan.Steps == null ? 0 : plan.Steps.Count;
            if (count == 0) throw new InvalidAction();
            State(Phase.Watching, "连续执行 " + count + " 步");
            ScreenFrame current = frame;
            for (int index = 0; index < count; index++)
            {
                Plan step = plan.Steps[index];
                Check(version, token);
                int number = index + 1;
                string label = "批量 " + number + "/" + count + "：" + step.Describe() +
                    (step.Think.Length > 0 ? "；" + step.Think : "");
                if (index > 0)
                {
                    int rest = Math.Max(45, settleMs);
                    await Task.Delay(rest, token);
                    Check(version, token);
                    if (sampler.Unavailable) throw new FrameUnavailable();
                    var fresh = await sampler.FreshAsync(DateTime.UtcNow, DateTime.UtcNow, token);
                    Check(version, token);
                    if (fresh == null || fresh.Count == 0) throw new FrameUnavailable();
                    current = fresh[fresh.Count - 1];
                }
                if (step.Action == "wait")
                {
                    previous = label;
                    State(Phase.Watching, "等待 " + step.Ms + " ms");
                    for (int elapsed = 0; elapsed < step.Ms; elapsed += 50)
                    {
                        Check(version, token);
                        await Task.Delay(Math.Min(50, step.Ms - elapsed), token);
                    }
                    continue;
                }
                previous = label;
                State(Phase.Acting, step.Note.Length == 0 ? label : step.Note);
                try
                {
                    await IndependentStep(step, current, sampler, version, token);
                }
                catch (TargetChanged error)
                {
                    previous = "批量已成功执行前 " + index + " 步；第 " + number + " 步（" + step.Describe() +
                        "）未执行：" + error.Message + "。请根据当前画面重新核对，继续剩余目标，不要重复已成功的步骤。";
                    hintFrame = null;
                    controls = null;
                    cachedHints = "";
                    stalled = 0;
                    RecoveryCount++;
                    if (!IsPaused) State(Phase.Watching, "第 " + number + " 步未执行 · 重新规划");
                    return false;
                }
                hintFrame = null;
                controls = null;
                cachedHints = "";
                Check(version, token);
            }
            previous = "已按顺序执行完批量 " + count + " 步" +
                (plan.Note.Length > 0 ? "（" + plan.Note + "）" : "") +
                "，请根据新画面核对实际结果；计划不等于结果，不要重复已成功的步骤。";
            stalled = 0;
            return false;
        }
    }
}
