using System.Collections.Immutable;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Holdings = System.Collections.Immutable.ImmutableDictionary<Mist.ProgramModel.Model.LocalVariable, System.Collections.Immutable.ImmutableHashSet<Mist.ProgramAnalysis.Handling.Held>>;
using Moves = System.Collections.Generic.IReadOnlyDictionary<string, System.Collections.Immutable.ImmutableHashSet<Mist.ProgramAnalysis.Handling.Held>>;

namespace Mist.ProgramAnalysis.Handling;

/// <summary>
/// What a lambda, a local function or a method group leaves in the instance's fields, counted where this body runs it and not
/// where it is written. A function this body hands to other code may have run or not, so a field then holds only what it holds
/// either way: refusing on what the function might have linked would refuse a program that never runs it.
/// </summary>
internal sealed partial class HeldValues
{
    private static readonly CalledMember InPlace = new(null, "", TypeSubstitution.Empty, []);

    private readonly Dictionary<object, FlowGraph> written = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<object, (Holdings Entry, Moves Left)> summaries = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<object> summarizing = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<LocalVariable, FunctionSlot> functions = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<LocalVariable> renamed = new(ReferenceEqualityComparer.Instance);

    private void FindWritten(FlowGraph graph)
    {
        foreach(var (creation, nested) in graph.Nested)
        {
            written[creation is LocalFunctionStatement local ? local.Function : creation] = nested;
            FindWritten(nested);
        }
    }

    private Holdings Name(Holdings state, LocalVariable local, Expression value, bool mayKeep = false)
    {
        if(movesOf is null)
        {
            return state;
        }

        var named = FunctionsOf(state, value);
        var slot = SlotOf(local);

        if(!ReferenceEquals(declaredIn.GetValueOrDefault(local, outermost!), running))
        {
            grew |= renamed.Add(local);
        }

        return !state.ContainsKey(slot) && !named.Any(IsFunction) ? state : state.SetItem(slot, [.. mayKeep ? named.Concat(HeldBy(state, slot)) : named]);
    }

    private Holdings NameTarget(Holdings state, AssignmentExpression assignment, Expression target, Expression value)
    {
        return target is LocalReferenceExpression { Local: { IsRef: false } local } ? Name(state, local, value, assignment.IsCoalescing) : MayRun(state, FunctionsOf(state, value));
    }

    private Holdings RunFunctions(Holdings state, Expression evaluated)
    {
        if(movesOf is null)
        {
            return state;
        }

        foreach(var called in CallsAt(evaluated))
        {
            state = called.Arguments.Aggregate(state, (current, argument) => MayRun(current, FunctionsOf(current, argument.Value)));
            state = called.LocalFunction is { } function ? Ran(state, function, called)
                : called.Member is null && evaluated is InvocationExpression { Receiver: var run } ? FunctionsOf(state, run).Select(held => Ran(state, held.Source)).Aggregate(Join)
                : state;
        }

        return state;
    }

    private Holdings MayRun(Holdings state, IEnumerable<Held> handed)
    {
        return handed.Where(IsFunction).Select(held => Ran(state, held.Source)).Aggregate(state, (current, ran) => ran.Keys.OfType<FieldSlot>()
            .Aggregate(current, (kept, slot) => kept.SetItem(slot, HeldBy(kept, slot).Intersect(HeldBy(ran, slot)))));
    }

    private Holdings Ran(Holdings state, object function)
    {
        return function switch
        {
            FunctionReferenceExpression group => CalledMember.ClosedAt(group, null).First() is { LocalFunction: { } local } called
                ? Ran(state, local, InContext(called, group)) : ImpliedCalls(group).Aggregate(state, Move),
            LambdaExpression or AsyncBlockExpression => Ran(state, function, InPlace),
            _ => state,
        };
    }

    private Holdings Ran(Holdings state, object function, CalledMember called)
    {
        if(!written.TryGetValue(function, out var graph) || !summarizing.Add(function))
        {
            return state;
        }

        var entry = state.RemoveRange(state.Keys.OfType<FieldSlot>());

        if(!summaries.TryGetValue(function, out var known) || !Same(Join(known.Entry, entry), known.Entry))
        {
            entry = known.Entry is null ? entry : Join(known.Entry, entry);
            (var outer, running) = (running, graph);
            var solution = FlowSolution<Holdings>.Solve(graph, this, entry);
            running = outer;
            summaries[function] = known = (entry, solution.ReachesExit ? LeftBy(solution.AtExit) : ImmutableDictionary<string, ImmutableHashSet<Held>>.Empty);
        }

        _ = summarizing.Remove(function);
        return Moved(state, known.Left, called);
    }

    private IEnumerable<Held> FunctionsOf(Holdings state, Expression value)
    {
        return Operands.Selected(value).SelectMany(function => function switch
        {
            FunctionReferenceExpression or LambdaExpression => [new Held(function)],
            LocalReferenceExpression { Local: var local } when !renamed.Contains(local) => HeldBy(state, SlotOf(local)),
            LocalReferenceExpression { Local: var local } => HeldBy(state, SlotOf(local)).Add(new Held(Held.Anything)),
            _ => (IEnumerable<Held>)[new Held(Held.Anything)],
        });
    }

    private static bool IsFunction(Held held)
    {
        return !ReferenceEquals(held.Source, Held.Anything);
    }

    private FunctionSlot SlotOf(LocalVariable local)
    {
        return functions.TryGetValue(local, out var slot) ? slot : functions[local] = new FunctionSlot(local.Name);
    }

    private sealed class FunctionSlot(string name) : LocalVariable(name, ErrorType.Instance);
}