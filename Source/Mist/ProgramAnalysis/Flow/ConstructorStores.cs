using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Flow;

/// <summary>
/// For each store a constructor makes into a field of its own type, whether the field is unstored on every path to it, stored
/// on every path, or neither. A store the flow does not reach directly, such as one in a lambda or a local function, has no
/// entry, which <see cref="EndedValues.StoreOf"/> reads as unknown.
/// </summary>
internal sealed class ConstructorStores : IFlowLattice<(ImmutableHashSet<Field> May, ImmutableHashSet<Field> Must)>
{
    private static readonly ConditionalWeakTable<Constructor, IReadOnlyDictionary<AssignmentExpression, ConstructorStore>> Known = new();

    private static readonly ImmutableHashSet<Field> None = ImmutableHashSet.Create<Field>(ReferenceEqualityComparer.Instance);

    private readonly ConcreteType declaring;

    private ConstructorStores(ConcreteType declaring)
    {
        this.declaring = declaring;
    }

    public static IReadOnlyDictionary<AssignmentExpression, ConstructorStore> Of(Constructor constructor)
    {
        return Known.GetValue(constructor, Solve);
    }

    public (ImmutableHashSet<Field> May, ImmutableHashSet<Field> Must) Join((ImmutableHashSet<Field> May, ImmutableHashSet<Field> Must) left, (ImmutableHashSet<Field> May, ImmutableHashSet<Field> Must) right)
    {
        return (left.May.Union(right.May), left.Must.Intersect(right.Must));
    }

    public bool Same((ImmutableHashSet<Field> May, ImmutableHashSet<Field> Must) left, (ImmutableHashSet<Field> May, ImmutableHashSet<Field> Must) right)
    {
        return left.May.SetEquals(right.May) && left.Must.SetEquals(right.Must);
    }

    public (ImmutableHashSet<Field> May, ImmutableHashSet<Field> Must) Transfer((ImmutableHashSet<Field> May, ImmutableHashSet<Field> Must) state, FlowStep step)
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

    private static IReadOnlyDictionary<AssignmentExpression, ConstructorStore> Solve(Constructor constructor)
    {
        var found = new Dictionary<AssignmentExpression, ConstructorStore>(ReferenceEqualityComparer.Instance);
        if(constructor is not { Body: { } body, DeclaringType: ConcreteType declaring })
        {
            return found;
        }

        var lattice = new ConstructorStores(declaring);
        var solution = FlowSolution<(ImmutableHashSet<Field> May, ImmutableHashSet<Field> Must)>.Solve(FlowGraphs.Shared.GraphOf(body), lattice, (None, None));

        solution.Replay((state, step) =>
        {
            if(step is { Kind: FlowStepKind.Evaluate, Node: AssignmentExpression { IsCoalescing: false } store } && lattice.Stored(store).FirstOrDefault() is { } field)
            {
                found[store] = !state.May.Contains(field) ? ConstructorStore.First
                    : state.Must.Contains(field) ? ConstructorStore.Overwrite
                    : ConstructorStore.Unknown;
            }
        });

        return found;
    }

    private IEnumerable<Field> Stored(object node)
    {
        IEnumerable<Expression> targets = node is AssignmentExpression { IsCoalescing: false } assignment ? [assignment.Target] : Exchanges.Written(node);
        return targets.SelectMany(target => declaring.FieldsList.Where(field => EndedValues.Names(target, field)));
    }
}