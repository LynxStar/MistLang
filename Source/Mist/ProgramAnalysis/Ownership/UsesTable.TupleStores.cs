using System.Collections.Immutable;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;

namespace Mist.ProgramAnalysis.Ownership;

internal static partial class UsesTable
{
    private static Stands AssignmentResult(AssignmentExpression node, BodyView view)
    {
        return ReadAssignmentTarget(node.Target, node.Type, view);
    }

    private static Stands ReadAssignmentTarget(Expression target, IMistType type, BodyView view)
    {
        if(Targets(target, type) is { } tuple)
        {
            var types = ((ITupleType)Inner(type)).ElementTypes;
            ImmutableArray<Stands> elements = [.. tuple.Elements.Select((element, index) => ReadAssignmentTarget(element, types[index], view))];

            return new Stands(view.IsOwnedValue(type) ? StandsAs.Places : StandsAs.Copy, [.. elements.SelectMany(element => element.Places).Distinct()], [])
            {
                Elements = elements,
                ReadPlaces = [.. elements.SelectMany(element => element.ReadPlaces).Distinct()],
            };
        }

        if(!view.IsOwnedValue(type))
        {
            return Stands.Copy;
        }

        var places = Operand(target, view).Places;
        var reads = places.IsEmpty ? [new Place(target)] : places;

        return new Stands(StandsAs.Places, reads, []) { ReadPlaces = reads };
    }

    private static Stands TupleResult(TupleLiteralExpression node, BodyView view)
    {
        return IsSplitTarget(node, view) ? Stands.Copy : Yielded(node, view);
    }

    private static ImmutableArray<Call> GatheringTuple(TupleLiteralExpression node, FlowStep _, BodyView view)
    {
        return Gathering(node.Elements, index => SharedElement(node, index, view) is { } element ? (RowReason.Shared, element) : null, UseAction.Move, YieldedBy(node, view), view);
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
        var elements = ((ITupleType)Inner(from.Type)).ElementTypes;

        return
        [
            .. value.First,
            .. temporary ? Made(Takes.By(value, UseAction.Move, from, view)) : [],
            .. StoreElements(projected, from, from, elements, value with { First = [] }, at, temporary, view),
        ];
    }

    // A tuple temporary is taken whole. Its detached elements can move independently of the tuple's storage.
    private static IEnumerable<Call> StoreElements(
        TupleLiteralExpression targets, Expression from, Expression syntax, IReadOnlyList<IMistType> elements, Stands tuple, AssignmentExpression at, bool temporary, BodyView view)
    {
        for(var index = 0; index < elements.Count; index++)
        {
            var target = targets.Elements[index];
            var type = elements[index];
            var source = syntax is TupleLiteralExpression literal && index < literal.Elements.Count ? literal.Elements[index] : syntax;
            var element = new ElementReadExpression(source.Node, type, from);
            var value = temporary ? Yielded(element, view) : Field(from, tuple, [index], type, view);

            if(Targets(target, type) is { } nested)
            {
                foreach(var call in StoreElements(nested, from, source, ((ITupleType)Inner(type)).ElementTypes, value, at, temporary, view))
                {
                    yield return call;
                }

                continue;
            }

            var read = value.As == StandsAs.Copy ? Made(Takes.Location(value, UseAction.Read, element, view)) : [];
            var store = Storing(target, value, element, at, again: false, view);

            foreach(var call in read.Concat(store))
            {
                yield return call;
            }

            if(temporary && value.As == StandsAs.Temporary)
            {
                foreach(var call in Dropped(value, type, at, view))
                {
                    yield return call;
                }
            }
        }
    }
}