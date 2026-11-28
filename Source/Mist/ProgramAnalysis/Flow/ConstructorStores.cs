using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Flow;

/// <summary>
/// For each store a constructor makes into a field or an automatic property of its own type, whether the field is unstored on every path to it, stored
/// on every path, or neither. A store the flow does not reach directly, such as one in a lambda or a local function, has no
/// entry, which <see cref="EndedValues.StoreOf"/> reads as unknown.
/// </summary>
internal sealed class ConstructorStores : IFlowLattice<(ImmutableHashSet<object> May, ImmutableHashSet<object> Must)>
{
    private static readonly ConditionalWeakTable<Constructor, Solved> Known = new();

    private static readonly ImmutableHashSet<object> None = ImmutableHashSet.Create<object>(ReferenceEqualityComparer.Instance);

    private readonly ConcreteType declaring;

    private ConstructorStores(ConcreteType declaring)
    {
        this.declaring = declaring;
    }

    public static IReadOnlyDictionary<AssignmentExpression, ConstructorStore> Of(Constructor constructor)
    {
        return Known.GetValue(constructor, Solve).Stores;
    }

    public static IReadOnlyList<(object Slot, ConstructorStore Store)> Whole(Constructor constructor, AssignmentExpression store)
    {
        return Known.GetValue(constructor, Solve).Wholes.GetValueOrDefault(store) ?? [];
    }

    public (ImmutableHashSet<object> May, ImmutableHashSet<object> Must) Join((ImmutableHashSet<object> May, ImmutableHashSet<object> Must) left, (ImmutableHashSet<object> May, ImmutableHashSet<object> Must) right)
    {
        return (left.May.Union(right.May), left.Must.Intersect(right.Must));
    }

    public bool Same((ImmutableHashSet<object> May, ImmutableHashSet<object> Must) left, (ImmutableHashSet<object> May, ImmutableHashSet<object> Must) right)
    {
        return left.May.SetEquals(right.May) && left.Must.SetEquals(right.Must);
    }

    public (ImmutableHashSet<object> May, ImmutableHashSet<object> Must) Transfer((ImmutableHashSet<object> May, ImmutableHashSet<object> Must) state, FlowStep step)
    {
        if(step.Kind != FlowStepKind.Evaluate)
        {
            return state;
        }

        foreach(var field in Stored(step.Node))
        {
            state = (state.May.Add(field), state.Must.Add(field));
        }

        return state;
    }

    private static Solved Solve(Constructor constructor)
    {
        var found = new Dictionary<AssignmentExpression, ConstructorStore>(ReferenceEqualityComparer.Instance);
        var wholes = new Dictionary<AssignmentExpression, IReadOnlyList<(object, ConstructorStore)>>(ReferenceEqualityComparer.Instance);
        if(constructor is not { Body: { } body, DeclaringType: ConcreteType declaring })
        {
            return new Solved(found, wholes);
        }

        var lattice = new ConstructorStores(declaring);
        var entry = None.Union(InstanceStorage.Of(declaring).Where(slot => constructor.ChainKind is ConstructorChainKind.This || slot.Initializer is not null).Select(slot => slot.Member));
        var solution = FlowSolution<(ImmutableHashSet<object> May, ImmutableHashSet<object> Must)>.Solve(FlowGraphs.Shared.GraphOf(body), lattice, (entry, entry));

        static ConstructorStore kindOf((ImmutableHashSet<object> May, ImmutableHashSet<object> Must) state, object field)
        {
            return !state.May.Contains(field) ? ConstructorStore.First
                : state.Must.Contains(field) ? ConstructorStore.Overwrite
                : ConstructorStore.Unknown;
        }

        solution.Replay((state, step) =>
        {
            if(step is { Kind: FlowStepKind.Evaluate, Node: AssignmentExpression { IsCoalescing: false } store } && IsWhole(store))
            {
                wholes[store] = [.. lattice.Stored(store).Select(slot => (slot, kindOf(state, slot)))];
            }
            else if(step is { Kind: FlowStepKind.Evaluate, Node: AssignmentExpression { IsCoalescing: false } stored } && lattice.Stored(stored).FirstOrDefault() is { } field)
            {
                found[stored] = kindOf(state, field);
            }
        });

        return new Solved(found, wholes);
    }

    private static bool IsWhole(AssignmentExpression store)
    {
        return OwnershipAnalyzer.Unwrapped(store.Target) is ThisExpression;
    }

    private IEnumerable<object> Stored(object node)
    {
        if(node is AssignmentExpression { IsCoalescing: false } whole && IsWhole(whole))
        {
            return InstanceStorage.Of(declaring).Select(slot => slot.Member);
        }

        IEnumerable<Expression> targets = node is AssignmentExpression { IsCoalescing: false } assignment ? [assignment.Target] : Exchanges.Written(node);
        return targets.SelectMany(target => InstanceStorage.Of(declaring).Select(slot => slot.Member)
            .Where(storage => OwnershipAnalyzer.Unwrapped(target) is ThisExpression || EndedValues.Names(target, storage)));
    }

    private sealed record Solved(
        IReadOnlyDictionary<AssignmentExpression, ConstructorStore> Stores, IReadOnlyDictionary<AssignmentExpression, IReadOnlyList<(object Slot, ConstructorStore Store)>> Wholes);
}