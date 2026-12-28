using Mist.ProgramAnalysis.Content;
using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Statements;

namespace Mist.ProgramAnalysis.Rules;

internal sealed class ResultErrorFlow : IFlowLattice<ImmutableHashSet<LocalVariable>>
{
    private readonly ConditionalWeakTable<ReplaceExpression, LocalVariable> yields = [];

    public static void Judge(object root, AnalysisContext context, IReadOnlyDictionary<ResultIdentityExpression, ResultCase> proven)
    {
        new ResultErrorFlow().Judge(context.GraphOf(root), context, proven, ImmutableHashSet<LocalVariable>.Empty);
    }

    private void Judge(FlowGraph graph, AnalysisContext context, IReadOnlyDictionary<ResultIdentityExpression, ResultCase> proven, ImmutableHashSet<LocalVariable> entry)
    {
        var hoisted = graph.Nested.Where(pair => pair.Key is LocalFunctionStatement).ToDictionary(ReferenceEqualityComparer.Instance);
        FlowSolution<ImmutableHashSet<LocalVariable>>.Solve(graph, this, entry).Replay((state, step) =>
        {
            if(step is { Kind: FlowStepKind.Evaluate, Node: ResultIdentityExpression identity }
                && (proven.TryGetValue(identity, out var selected) ? selected == ResultCase.Failure : IsError(identity.Operand, state)))
            {
                context.Report(ProgramAnalysisDiagnostics.ResultErrorIsNotIdentity, identity.Node, [identity]);
            }

            if(step.Kind == FlowStepKind.Evaluate && graph.Nested.TryGetValue(step.Node, out var nested))
            {
                _ = hoisted.Remove(step.Node);
                Judge(nested, context, proven, state);
            }
        });

        foreach(var unreached in hoisted.Values)
        {
            Judge(unreached, context, proven, ImmutableHashSet<LocalVariable>.Empty);
        }
    }

    public ImmutableHashSet<LocalVariable> Join(ImmutableHashSet<LocalVariable> left, ImmutableHashSet<LocalVariable> right)
    {
        return left.Union(right);
    }

    public bool Same(ImmutableHashSet<LocalVariable> left, ImmutableHashSet<LocalVariable> right)
    {
        return left.SetEquals(right);
    }

    public ImmutableHashSet<LocalVariable> Transfer(ImmutableHashSet<LocalVariable> state, FlowStep step)
    {
        return step switch
        {
            { Kind: FlowStepKind.Bind, Variable: { IsKnownResultError: true } variable } => state.Add(variable),
            { Kind: FlowStepKind.Declare, Node: LocalDeclarationStatement { Local: var local, Initializer: { } value } } => Set(state, local, IsError(value, state)),
            { Kind: FlowStepKind.Evaluate, Node: AssignmentExpression { Target: LocalReferenceExpression { Local: var local }, Value: var value } } => Set(state, local, IsError(value, state)),
            { Kind: FlowStepKind.Evaluate, Node: CompoundAssignmentExpression { Target: LocalReferenceExpression { Local: var local } } } => state.Remove(local),
            { Kind: FlowStepKind.Evaluate, Node: SwapExpression or ReplaceExpression } => Exchanged(state, step.Node),
            _ => state,
        };
    }

    private ImmutableHashSet<LocalVariable> Exchanged(ImmutableHashSet<LocalVariable> state, object exchange)
    {
        var yielded = exchange is ReplaceExpression replace ? Set(state, Yielded(replace), IsError(replace.Slot, state)) : state;
        return SourceWrite.ExchangePairs(exchange)
            .Where(store => store.Target is LocalReferenceExpression)
            .Aggregate(yielded, (exchanged, store) => Set(exchanged, ((LocalReferenceExpression)store.Target).Local, IsError(store.Value, state)));
    }

    /// <summary>
    /// A replace yields its slot's old value, which the replace's own store has already overwritten by the time
    /// anything reads the result, so the result is tracked as a stand-in local of its own.
    /// </summary>
    private LocalVariable Yielded(ReplaceExpression replace)
    {
        return yields.GetValue(replace, replaced => new LocalVariable("<replaced>", replaced.Type));
    }

    private static ImmutableHashSet<LocalVariable> Set(ImmutableHashSet<LocalVariable> state, LocalVariable local, bool error)
    {
        return error ? state.Add(local) : state.Remove(local);
    }

    private bool IsError(Expression expression, ImmutableHashSet<LocalVariable> state)
    {
        return expression switch
        {
            LocalReferenceExpression reference => state.Contains(reference.Local),
            ReplaceExpression replace => state.Contains(Yielded(replace)),
            ResultIdentityExpression identity => IsError(identity.Operand, state),
            ImplicitConversionExpression conversion => IsError(conversion.Operand, state),
            CastExpression cast => IsError(cast.Operand, state),
            AsExpression converted => IsError(converted.Operand, state),
            _ => false,
        };
    }
}