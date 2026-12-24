using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace ComputerUse
{
    // Everything the planner may use for one decision. The model receives the
    // text form (StateContext) plus the latest screen; scripted planners in
    // tests receive the same structured snapshot and actually available tools.
    internal sealed class PlannerInput
    {
        internal string Goal = "", StateContext = "", Ocr = "", Title = "", Previous = "";
        internal int Frames;
        internal bool Reason;
        internal RealtimeMediaWindow Media;
        internal TaskStateView State;
        internal ToolRegistry Tools;
    }

    // Planner / model adapter boundary. The default adapter wraps the existing
    // multimodal session; the task loop only depends on this interface.
    internal interface ITaskPlanner
    {
        Task<Plan> DecideAsync(PlannerInput input, CancellationToken token);
    }

    internal sealed class ModelPlanner : ITaskPlanner
    {
        readonly RealtimeSession session;
        internal ModelPlanner(RealtimeSession session) { this.session = session; }

        public Task<Plan> DecideAsync(PlannerInput input, CancellationToken token)
        {
            if (input == null) throw new ArgumentNullException("input");
            return session.DecideAsync(input.Goal, input.Media, input.Ocr, input.Title, input.Previous,
                token, input.Reason, input.StateContext);
        }
    }
}
