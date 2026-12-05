using System.Collections.Immutable;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;

namespace Mist.ProgramAnalysis.Ownership;

internal static partial class UsesTable
{
    private static Stands TupleResult(TupleLiteralExpression node, BodyView view)
    {
        return IsSplitTarget(node, view) ? Stands.Copy : Yielded(node, view);
    }

    private static ImmutableArray<Call> GatheringTuple(TupleLiteralExpression node, FlowStep _, BodyView view)
    {
        return Gathering(node.Elements, index => SharedElement(node, index, view) is { } element ? (RowReason.Shared, element) : null, UseAction.Move, YieldedBy(node, view), view, "in a tuple");
    }

    private static TupleLiteralExpression? Targets(Expression target, IMistType source)
    {
        return target is TupleLiteralExpression group && Inner(source) is ITupleType tuple && group.Elements.Count == tuple.ElementTypes.Count ? group : null;
    }

    private static bool IsSplitTarget(TupleLiteralExpression target, BodyView view)
    {
        return view.Taker(target) switch
        {
            AssignmentExpression { IsCoalescing: false, Target: var whole, Value: var from } when ReferenceEquals(target, whole)
                => Targets(target, from.Type) is not null,
            TupleLiteralExpression parent => IsSplitTarget(parent, view),
            _ => false,
        };
    }

    private static ImmutableArray<Call> StoreParts(Expression target, Expression from, AssignmentExpression at, BodyView view)
    {
        var value = Operand(from, view);

        if(Targets(target, from.Type) is not { } projected)
        {
            return Storing(target, value, from, at, again: false, view);
        }

        var temporary = value.As == StandsAs.Temporary;
        var takes = new List<Call>();
        var stores = new List<Call>();
        addStores(projected, from, ((ITupleType)Inner(from.Type)).ElementTypes, value with { First = [] });

        return
        [
            .. value.First,
            .. temporary ? Made(Takes.By(value, UseAction.Move, from, view)) : [],
            .. takes,
            .. stores,
        ];

        void addStores(TupleLiteralExpression targets, Expression syntax, IReadOnlyList<IMistType> elements, Stands tuple)
        {
            for(var index = 0; index < elements.Count; index++)
            {
                var destination = targets.Elements[index];
                var type = elements[index];
                var source = syntax is TupleLiteralExpression literal && index < literal.Elements.Count ? literal.Elements[index] : syntax;
                var element = new ElementReadExpression(source.Node, type, from);
                var projectedValue = temporary ? Yielded(element, view) : Field(from, tuple, [index], type, view);

                if(Targets(destination, type) is { } nested)
                {
                    addStores(nested, source, ((ITupleType)Inner(type)).ElementTypes, projectedValue);
                    continue;
                }

                if(projectedValue.As == StandsAs.Copy)
                {
                    takes.AddRange(Made(Takes.Location(projectedValue, UseAction.Read, element, view)));
                }

                foreach(var store in Storing(destination, projectedValue, element, at, again: false, view))
                {
                    // A whole tuple move detaches its elements. Only uses of named storage need to precede every store.
                    if(temporary)
                    {
                        stores.Add(store);
                    }
                    else
                    {
                        takes.AddRange(Made([.. store.Uses.Where(use => ReferenceEquals(use.At, element))]));
                        stores.Add(store with { Uses = [.. store.Uses.Where(use => !ReferenceEquals(use.At, element))] });
                    }
                }

                if(temporary && projectedValue.As == StandsAs.Temporary)
                {
                    stores.AddRange(Dropped(projectedValue, type, at, view));
                }
            }
        }
    }
}