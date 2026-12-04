using System.Collections.Immutable;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;

namespace Mist.ProgramAnalysis.Ownership;

internal static partial class UsesTable
{
    private static Stands AssignmentResult(AssignmentExpression node, BodyView view)
    {
        return !node.IsCoalescing && Targets(node.Target, node.Value.Type) is { } targets
            ? StoredTuple(targets, view)
            : StoredAs(node.Target, Operand(node.Value, view), view);
    }

    private static Stands StoredTuple(TupleLiteralExpression targets, BodyView view)
    {
        ImmutableArray<Stands> elements = [.. targets.Elements.Select(target => StoredElement(target, view))];
        var owned = elements.Any(element => element.As == StandsAs.Places);

        return new Stands(owned ? StandsAs.Places : StandsAs.Copy, [.. elements.SelectMany(element => element.Places).Distinct()], []) { Elements = elements };
    }

    private static Stands StoredElement(Expression target, BodyView view)
    {
        if(target is TupleLiteralExpression nested)
        {
            return StoredTuple(nested, view);
        }

        if(!view.IsOwnedValue(target.Type))
        {
            return Stands.Copy;
        }

        var slot = Operand(target, view);

        return new Stands(StandsAs.Places, slot.As == StandsAs.Places ? slot.Places : [], []);
    }

    private static Stands TupleResult(TupleLiteralExpression node, BodyView view)
    {
        return TargetFor(node, view) is not null || IsSplitTarget(node, view) ? Stands.Copy : Yielded(node, view);
    }

    private static ImmutableArray<Call> GatheringTuple(TupleLiteralExpression node, FlowStep _, BodyView view)
    {
        return TargetFor(node, view) is null
            ? Gathering(node.Elements, index => SharedElement(node, index, view) is { } element ? (RowReason.Shared, element) : null, UseAction.Move, YieldedBy(node, view), view)
            : [];
    }

    private static TupleLiteralExpression? Targets(Expression target, IMistType source)
    {
        return target is TupleLiteralExpression group && Inner(source) is ITupleType tuple && group.Elements.Count == tuple.ElementTypes.Count ? group : null;
    }

    private static TupleLiteralExpression? TargetFor(TupleLiteralExpression source, BodyView view)
    {
        return view.Taker(source) switch
        {
            AssignmentExpression { IsCoalescing: false, Target: var target, Value: var value } when ReferenceEquals(value, source) => Targets(target, source.Type),
            TupleLiteralExpression outer when TargetFor(outer, view) is { } outerTarget => Targets(outerTarget.Elements[outer.Elements.TakeWhile(element => !ReferenceEquals(element, source)).Count()], source.Type),
            _ => null,
        };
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
        if(from is TupleLiteralExpression literal && Targets(target, from.Type) is { } group)
        {
            return [.. group.Elements.Zip(literal.Elements).SelectMany(pair => StoreParts(pair.First, pair.Second, at, view))];
        }

        var value = Operand(from, view);

        if(Targets(target, from.Type) is not { } projected)
        {
            return Storing(target, value, from, at, again: false, view);
        }

        var temporary = value.As == StandsAs.Temporary && !value.HasElements;
        var elements = ((ITupleType)Inner(from.Type)).ElementTypes;

        return
        [
            .. value.First,
            .. temporary ? Made(Takes.By(value, UseAction.Move, from, view)) : [],
            .. StoreElements(projected, from, elements, value with { First = [] }, at, temporary, view),
        ];
    }

    // A tuple temporary is taken whole. Its detached elements can move independently of the tuple's storage.
    private static IEnumerable<Call> StoreElements(
        TupleLiteralExpression targets, Expression from, IReadOnlyList<IMistType> elements, Stands tuple, AssignmentExpression at, bool temporary, BodyView view)
    {
        for(var index = 0; index < elements.Count; index++)
        {
            var target = targets.Elements[index];
            var type = elements[index];
            var element = new ElementReadExpression(from.Node, type, from);
            var value = temporary ? Yielded(element, view) : Field(from, tuple, [index], type, view);

            if(Targets(target, type) is { } nested)
            {
                foreach(var call in StoreElements(nested, from, ((ITupleType)Inner(type)).ElementTypes, value, at, temporary, view))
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