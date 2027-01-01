using Mist.ProgramAnalysis.Content;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Holdings = System.Collections.Immutable.ImmutableDictionary<object, Mist.ProgramAnalysis.Flow.Holding>;

namespace Mist.ProgramAnalysis.Flow;

/// <summary>
/// Which of a constructor's owned parameters its chain clause still holds: before each argument, where a
/// throw leaves them to the clause, and as the body begins, which owes only what the clause has not handed on.
/// </summary>
internal sealed class ChainLifetimes
{
    private readonly Constructor constructor;
    private readonly NewExpression call;
    private readonly List<Holdings> entries = [];

    private ChainLifetimes(FlowGraphs flowGraphs, Constructor constructor, NewExpression call, IReadOnlyList<Parameter> owned)
    {
        this.constructor = constructor;
        this.call = call;
        Owned = owned;

        var state = owned.Aggregate(Holdings.Empty.WithComparers(ReferenceEqualityComparer.Instance), (held, parameter) => held.SetItem(parameter, Holding.Owned));
        var forwarded = new List<Parameter>();
        for(var i = 0; i < call.Arguments.Count; i++)
        {
            entries.Add(state);
            if(Forwarded(flowGraphs, i) is { } passed && Hands(flowGraphs, i))
            {
                forwarded.Add(passed);
            }

            var (_, exit) = Solve(flowGraphs, i, call.Arguments[i]);
            state = state.SetItems(exit.Where(held => state.ContainsKey(held.Key)));
        }

        AtBody = state.SetItems(forwarded.Select(parameter => KeyValuePair.Create((object)parameter, Holding.Unowned)));
    }

    public IReadOnlyList<Parameter> Owned { get; }

    public Holdings AtBody { get; }

    public static ChainLifetimes? Of(FlowGraphs flowGraphs, Constructor constructor)
    {
        if(ChainCalls.Of(constructor) is not { } call)
        {
            return null;
        }

        var owned = constructor.ParametersList
            .Where(parameter => LifetimeOwners.Owns(flowGraphs, parameter.Type, parameter.Modifier.IsRef, parameter.Modifier.Ownership)).ToList();
        return owned.Count == 0 ? null : new ChainLifetimes(flowGraphs, constructor, call, owned);
    }

    public bool Hands(FlowGraphs flowGraphs, int index)
    {
        return StepHandoffs.Takes(flowGraphs, ArgumentInput.At(call.Arguments, call.Constructor?.ParametersList, index));
    }

    public LifetimePlan At(FlowGraphs flowGraphs, int index, Expression root)
    {
        var (plan, exit) = Solve(flowGraphs, index, root);
        return Owing(plan, exit);
    }

    public LifetimePlan OfCall(FlowGraphs flowGraphs, NewExpression chained)
    {
        var (plan, exit) = LocalLifetimes.Solved(flowGraphs, chained, constructor);
        return Owing(plan, exit);
    }

    private LifetimePlan Owing(LifetimePlan plan, Holdings exit)
    {
        foreach(var parameter in Owned.Where(parameter => exit.GetValueOrDefault(parameter) == (Holding.Owned | Holding.Unowned)))
        {
            plan.Owe(parameter);
        }

        return plan;
    }

    private (LifetimePlan Plan, Holdings Exit) Solve(FlowGraphs flowGraphs, int index, Expression root)
    {
        return LocalLifetimes.Solved(flowGraphs, root, constructor, handsOn: Forwarded(flowGraphs, index) is null, lends: !Hands(flowGraphs, index), entering: entries[index]);
    }

    public Parameter? Forwarded(FlowGraphs flowGraphs, int index)
    {
        return LifetimeOwners.Of(flowGraphs, call.Arguments[index], constructor, holder: null).OwnerOf(call.Arguments[index]) as Parameter;
    }
}