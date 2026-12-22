using System.Collections.Immutable;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model.Expressions;

namespace Mist.ProgramAnalysis;

internal sealed partial class FunctionValueUses
{
    private readonly Dictionary<(Body Body, bool OutputsEscape, int Entry), List<Invocation>> contexts = [];
    private readonly Queue<Invocation> pending = [];
    private readonly Queue<Invocation> reporting = [];
    private Invocation current = null!;

    private void Solve(Body body, bool outputsEscape)
    {
        var root = Context(body, State.EntryFor(new Activation(body, body.Root, null, TypeSubstitution.Empty), outputsEscape), outputsEscape);
        while(pending.TryDequeue(out var call))
        {
            call.Queued = false;
            current = call;
            var flow = FlowSolution<State?>.Solve(call.Body.Graph, this, call.Entry);
            call.Flow = flow;

            // An unsolved call has no known return path. Using the entry as a provisional return would bypass writes.
            var exit = Join(call.Exit, flow.ReachesExit && flow.AtExit is { } returned ? WithoutTemporaries(returned) : null);
            if(!Same(call.Exit, exit))
            {
                call.Exit = exit;
                foreach(var caller in call.Callers)
                {
                    Schedule(caller);
                }
            }
        }

        Report(root);
        while(reporting.TryDequeue(out var call))
        {
            current = call;
            call.Flow!.Replay((state, step) =>
            {
                if(state is not null)
                {
                    _ = StepInBody(state, step, report: true);
                }
            });
        }

        contexts.Clear();
    }

    private State? StepInBody(State state, FlowStep step, bool report)
    {
        var after = Step(state, step, report);
        return after is not null && step.Kind == FlowStepKind.Evaluate && current.Body.Root is Expression result
            && ReferenceEquals(result, step.Node)
            ? Return(after, result, report)
            : after;
    }

    private State? Run(Body body, Activation? enclosing, TypeSubstitution closing, State state, bool report, InvocationExpression? call,
        Expression? read = null)
    {
        var site = (Expression?)call ?? read;
        var activation = new Activation(body, (object?)site ?? body.Root, enclosing, closing);
        var frame = new CallFrame(activation, state, site);
        var entry = frame.Enter();
        var target = Context(body, entry, outputsEscape: site is null);
        if(report)
        {
            Report(target);
        }
        else
        {
            _ = target.Callers.Add(current);
        }

        if(target.Exit is not { } exit)
        {
            return null;
        }

        var result = frame.Leave(exit);
        return site is null ? result : Remember(result, site, exit.Returned);
    }

    private static State WithoutTemporaries(State state)
    {
        return state with { Values = state.Values.RemoveRange(state.Values.Keys.OfType<Expression>()) };
    }

    private Invocation Context(Body body, State entry, bool outputsEscape)
    {
        var key = (body, outputsEscape, HashOf(entry));
        if(!contexts.TryGetValue(key, out var entries))
        {
            contexts.Add(key, entries = []);
        }

        foreach(var existing in entries)
        {
            if(Same(existing.Entry, entry))
            {
                return existing;
            }
        }

        var context = new Invocation(body, entry, outputsEscape);
        entries.Add(context);
        Schedule(context);
        return context;
    }

    /// <summary>Reads only what <see cref="Same"/> compares, in no order, so equal entries always share a bucket.</summary>
    private static int HashOf(State state)
    {
        return HashCode.Combine(state.Frame, HashOf(state.Values), HashOf(state.Aliases), HashOf(state.Escaped), HashOf(state.Shared), HashOf(state.Active));
    }

    private static int HashOf<T>(ImmutableDictionary<object, ImmutableHashSet<T>> entries)
    {
        var hash = 0;
        foreach(var (slot, items) in entries)
        {
            hash += HashCode.Combine(slot, HashOf(items));
        }

        return hash;
    }

    private static int HashOf<T>(ImmutableHashSet<T> items)
    {
        var hash = 0;
        foreach(var item in items)
        {
            hash += HashCode.Combine(item);
        }

        return hash;
    }

    private void Schedule(Invocation call)
    {
        if(!call.Queued)
        {
            call.Queued = true;
            pending.Enqueue(call);
        }
    }

    private void Report(Invocation call)
    {
        if(!call.Reported)
        {
            call.Reported = true;
            _ = reachedBodies.Add((call.Body.Root, call.Entry.Frame.Closing));
            reporting.Enqueue(call);
        }
    }

    private sealed class Invocation(Body body, State entry, bool outputsEscape)
    {
        public Body Body { get; } = body;
        public State Entry { get; } = entry;
        public bool OutputsEscape { get; } = outputsEscape;
        public HashSet<Invocation> Callers { get; } = [];
        public FlowSolution<State?>? Flow { get; set; }
        public State? Exit { get; set; }
        public bool Queued { get; set; }
        public bool Reported { get; set; }
    }
}