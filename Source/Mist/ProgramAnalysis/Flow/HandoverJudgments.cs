using System.Collections.Concurrent;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Flow;

internal readonly record struct TaskReceiver(Method Callee, Parameter Parameter);

internal readonly record struct HandoverJudgment(bool IsHandedOn, bool MayHandOn, bool IsRead)
{
    public HeldTask Held => IsHandedOn ? HeldTask.HandedOn : IsRead ? HeldTask.Read : HeldTask.Unread;
}

/// <summary>
/// What each callee does with a task its parameter passes it. Callees that pass the task on, to each other or to
/// themselves, are judged together as a least fixed point, so a judgment never depends on which call asked first and none
/// is made again per call path. Whether a task was read settles only after every hand-off has, because a callee found to
/// hand the task on no longer counts as reading it, and settling both at once could take back an answer already used.
/// </summary>
internal sealed class HandoverJudgments
{
    private readonly ConcurrentDictionary<Parameter, HandoverJudgment> settled = new(ReferenceEqualityComparer.Instance);

    public HandoverJudgment Of(FlowGraphs flowGraphs, TaskReceiver receiver)
    {
        if(!settled.ContainsKey(receiver.Parameter))
        {
            Settle(flowGraphs, receiver);
        }

        return settled[receiver.Parameter];
    }

    private void Settle(FlowGraphs flowGraphs, TaskReceiver asked)
    {
        var group = new Group(settled);
        group.Reach(flowGraphs, asked);
        group.Solve(judgesReads: false);
        group.Solve(judgesReads: true);
        foreach(var (parameter, judgment) in group.Judgments)
        {
            _ = settled.TryAdd(parameter, judgment);
        }
    }

    private sealed class Group(ConcurrentDictionary<Parameter, HandoverJudgment> settled)
    {
        private readonly List<TaskHandovers> members = [];
        private readonly Dictionary<Parameter, List<TaskHandovers>> callers = new(ReferenceEqualityComparer.Instance);

        public Dictionary<Parameter, HandoverJudgment> Judgments { get; } = new(ReferenceEqualityComparer.Instance);

        public void Reach(FlowGraphs flowGraphs, TaskReceiver asked)
        {
            var pending = new Stack<TaskReceiver>([asked]);
            while(pending.TryPop(out var receiver))
            {
                if(settled.ContainsKey(receiver.Parameter) || !Judgments.TryAdd(receiver.Parameter, default))
                {
                    continue;
                }

                if(receiver.Callee.Body is not { } body)
                {
                    var handed = receiver.Parameter.Type is TypeParameter element && receiver.Callee.DeclaringType?.TypeParametersList.Contains(element) == true;
                    Judgments[receiver.Parameter] = new HandoverJudgment(handed, handed, !handed);
                    continue;
                }

                var member = new TaskHandovers(flowGraphs, receiver.Callee, body, receiver.Parameter);
                members.Add(member);
                foreach(var passedTo in member.Receivers)
                {
                    if(!callers.TryGetValue(passedTo.Parameter, out var known))
                    {
                        callers[passedTo.Parameter] = known = [];
                    }

                    known.Add(member);
                    pending.Push(passedTo);
                }
            }
        }

        public void Solve(bool judgesReads)
        {
            var pending = new Stack<TaskHandovers>(members);
            var queued = new HashSet<TaskHandovers>(members);
            while(pending.TryPop(out var member))
            {
                _ = queued.Remove(member);
                var resolved = member.Resolve(Known).Judgment;
                var judgment = resolved with { IsRead = judgesReads && resolved.IsRead };
                if(judgment == Judgments[member.Parameter])
                {
                    continue;
                }

                Judgments[member.Parameter] = judgment;
                foreach(var caller in callers.GetValueOrDefault(member.Parameter, []).Where(queued.Add))
                {
                    pending.Push(caller);
                }
            }
        }

        private HandoverJudgment Known(TaskReceiver receiver)
        {
            return Judgments.TryGetValue(receiver.Parameter, out var judgment) ? judgment : settled[receiver.Parameter];
        }
    }
}