using System.Collections.Immutable;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Statements;

namespace Mist.ProgramAnalysis.Rules;

internal sealed class ResultErrorFlow(FlowContent content) : IFlowLattice<ImmutableHashSet<object>>
{
    private static readonly ImmutableHashSet<object> Empty = ImmutableHashSet.Create<object>(ReferenceEqualityComparer.Instance);

    public static void Judge(object root, AnalysisContext context, IReadOnlyDictionary<ResultIdentityExpression, ResultCase> proven)
    {
        var graph = context.GraphOf(root);
        new ResultErrorFlow(new FlowContent(context.Model.Clones, graph)).Judge(graph, context, proven, Empty);
    }

    private void Judge(FlowGraph graph, AnalysisContext context, IReadOnlyDictionary<ResultIdentityExpression, ResultCase> proven, ImmutableHashSet<object> entry)
    {
        var hoisted = graph.Nested.Where(pair => pair.Key is LocalFunctionStatement).ToDictionary(ReferenceEqualityComparer.Instance);
        FlowSolution<ImmutableHashSet<object>>.Solve(graph, this, entry).Replay((state, step) =>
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
            Judge(unreached, context, proven, Empty);
        }
    }

    public ImmutableHashSet<object> Join(ImmutableHashSet<object> left, ImmutableHashSet<object> right)
    {
        return left.Union(right);
    }

    public bool Same(ImmutableHashSet<object> left, ImmutableHashSet<object> right)
    {
        return left.SetEquals(right);
    }

    public ImmutableHashSet<object> Transfer(ImmutableHashSet<object> state, FlowStep step)
    {
        var write = content.WriteAt(step);
        if(write.Variable is { } variable)
        {
            if(write.Matched && variable.IsKnownResultError)
            {
                return state.Add(variable);
            }

            return write.Initializer is { } value ? Set(state, variable, IsError(value, state)) : state;
        }

        var next = write.ReturnedOld is { } returned ? Set(state, returned.Site, IsError(returned.Value, state)) : state;
        foreach(var store in write.Stores)
        {
            if(store.Target is LocalReferenceExpression target)
            {
                next = Set(next, target.Local, IsError(store.Value, state));
            }
        }

        return next;
    }

    private static ImmutableHashSet<object> Set(ImmutableHashSet<object> state, object key, bool error)
    {
        return error ? state.Add(key) : state.Remove(key);
    }

    private static bool IsError(Expression expression, ImmutableHashSet<object> state)
    {
        return expression switch
        {
            LocalReferenceExpression reference => state.Contains(reference.Local),
            ResultIdentityExpression identity => IsError(identity.Operand, state),
            ImplicitConversionExpression conversion => IsError(conversion.Operand, state),
            CastExpression cast => IsError(cast.Operand, state),
            AsExpression converted => IsError(converted.Operand, state),
            _ => state.Contains(expression),
        };
    }
}