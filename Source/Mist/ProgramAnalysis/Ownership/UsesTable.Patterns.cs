using System.Collections.Immutable;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;

namespace Mist.ProgramAnalysis.Ownership;

/// <summary>
/// The rows of a pattern. What a pattern is matched against is found once, by <see cref="Scrutinee"/>, from
/// what takes the pattern: the test's or the switch's operand, or the member its parent read. That operand's
/// deferred calls ran with the test's own Read, so every read a pattern makes takes it again with none.
/// </summary>
internal static partial class UsesTable
{
    private readonly record struct Matched(Stands Stands, object At, IMistType Type, object? Member);

    private static Row[] Patterns()
    {
        return
        [
            Row.For<IsPatternExpression>((_, _) => Stands.Copy, (node, step, view) => step.Kind == FlowStepKind.Run ? Tested(node, view) : []),
            Row.For<TypeTestPattern>((_, _) => Stands.Nothing, Matching),
            Row.For<CatchAllPattern>((_, _) => Stands.Nothing, Matching),
            Row.For<PropertyPattern>((_, _) => Stands.Nothing, Matching),
            Row.For<PropertySubpattern>(MemberRead, (node, step, view) => step.Kind == FlowStepKind.Run ? ReadingMember(node, view) : []),
            Row.For<TuplePattern>((_, _) => Stands.Nothing, Matching),
            Row.For<TupleElement>(ElementOf, (node, step, view) => step.Kind == FlowStepKind.Run ? ReadingElement(node, view) : []),
            Row.For<ListPattern>((_, _) => Stands.Nothing, (node, step, view) => step.Kind == FlowStepKind.Run ? Counting(node, view) : []),
            Row.For<ListPatternElement>(ItemOf, (node, step, view) => step.Kind == FlowStepKind.Run ? ReadingItem(node, view) : []),
            Row.Inert<ComparisonPattern>(Stands.Nothing),
            Row.Inert<RegexPattern>(Stands.Nothing),
            Row.Inert<ConjunctionPattern>(Stands.Nothing),
            Row.Inert<DisjunctionPattern>(Stands.Nothing),
            Row.Inert<NegatedPattern>(Stands.Nothing),
        ];
    }

    private static ImmutableArray<Call> Tested(IsPatternExpression node, BodyView view)
    {
        var scrutinee = Operand(node.Scrutinee, view);

        return Takes.After([scrutinee], [.. Made(Takes.By(scrutinee, UseAction.Read, node.Scrutinee, view))]);
    }

    private static ImmutableArray<Call> Matching(Pattern pattern, FlowStep step, BodyView view)
    {
        return step.Kind switch
        {
            FlowStepKind.Run when Moves(pattern) => Moving(pattern, view),
            FlowStepKind.Bind when pattern.Binding is { } name => Binding(pattern, name, view),
            _ => [],
        };
    }

    private static ImmutableArray<Call> Moving(Pattern pattern, BodyView view)
    {
        var matched = Scrutinee(pattern, view);

        return BindsMember(pattern, matched, view) ? [] : Made(Takes.By(matched.Stands, UseAction.Move, matched.At, view));
    }

    private static ImmutableArray<Call> Binding(Pattern pattern, LocalVariable name, BodyView view)
    {
        var matched = Scrutinee(pattern, view);
        var named = Named(pattern, new Place(name), view);

        if(BindsMember(pattern, matched, view))
        {
            return [new Call { Starts = [named], Refused = [new RowRefusal(RowReason.MemberBoundByPattern, pattern, matched.Member)] }];
        }

        var stands = matched.Stands;
        var uses = Moves(pattern) ? []
            : !view.IsOwnedValue(name.Type) ? Takes.By(stands, UseAction.Read, matched.At, view)
            : stands.As == StandsAs.Temporary ? Takes.By(stands, UseAction.Move, matched.At, view)
            : Takes.By(stands, LentAs(view.TierOf(name)), matched.At, view, until: name);

        return [new Call { Uses = uses, Starts = [named] }];
    }

    private static UseAction LentAs(Holder tier)
    {
        return tier switch
        {
            Holder.ReadonlyRef => UseAction.LiveView,
            Holder.Frozen => UseAction.Freeze,
            _ => UseAction.Borrow,
        };
    }

    private static bool Moves(Pattern pattern)
    {
        return pattern is TypeTestPattern { MovesScrutinee: true } or TuplePattern { MovesScrutinee: true };
    }

    private static bool BindsMember(Pattern pattern, Matched matched, BodyView view)
    {
        return matched.Member is not null && pattern.Binding is { } name && (view.IsOwnedValue(matched.Type) || view.IsOwnedValue(name.Type));
    }

    private static Matched Scrutinee(Pattern pattern, BodyView view)
    {
        return view.Taker(pattern) switch
        {
            IsPatternExpression test => Whole(test.Scrutinee, view),
            SwitchArm arm when view.Taker(arm) is SwitchExpression switched => Whole(switched.Scrutinee, view),
            PropertySubpattern member => new Matched(Operand(member, view), member, member.MemberType, member),
            ListPatternElement item => new Matched(Operand(item, view), item, item.ScrutineeType ?? pattern.NarrowedType, item),
            TuplePattern tuple when PositionOf(tuple, pattern) is { } element => new Matched(Operand(element, view), element, ElementType(element), element),
            TypeTestPattern refined when ReferenceEquals(refined.Refinement, pattern)
                => throw new NotSupportedException($"The uses table cannot match a refinement's predicate under {refined.NarrowedType.Name}: the model binds it once and shares it among every test of that type."),
            Pattern outer => Scrutinee(outer, view),
            var taker => throw new InvalidOperationException($"ICE: a {pattern.GetType().Name} taken by {taker?.GetType().Name ?? "nothing"} is matched against nothing."),
        };
    }

    private static Matched Whole(Expression scrutinee, BodyView view)
    {
        return new Matched(Operand(scrutinee, view) with { First = [] }, scrutinee, scrutinee.Type, null);
    }

    private static Matched Reached(Pattern reader, BodyView view)
    {
        return view.IsOwnedValue(reader.NarrowedType) || HeldInPlace(reader.NarrowedType)
            ? Scrutinee(reader, view)
            : new Matched(Stands.Copy, reader, reader.NarrowedType, null);
    }

    private static Stands MemberRead(PropertySubpattern node, BodyView view)
    {
        if(view.Taker(node) is not PropertyPattern parent)
        {
            return Stands.Nothing;
        }

        var holder = Reached(parent, view).Stands;

        return node.Member switch
        {
            FieldResult { Field: var field } => holder.As == StandsAs.Copy && !HeldInPlace(parent.NarrowedType)
                ? Stands.Copy
                : Field(node, holder, LocalStoragePath.Keys(Inner(parent.NarrowedType), field), node.MemberType, view),
            PropertyResult or ExtensionPropertyResult => view.IsOwnedValue(node.MemberType) ? Stands.Temporary(node) : Stands.Copy,
            _ => Stands.Nothing,
        };
    }

    private static ImmutableArray<Call> ReadingMember(PropertySubpattern node, BodyView view)
    {
        if(!TestsOrBinds(node.Pattern) || view.Taker(node) is not PropertyPattern parent)
        {
            return [];
        }

        return node.Member switch
        {
            FieldResult => Made(Takes.Location(Operand(node, view), UseAction.Read, node, view)),
            PropertyResult { Property: var declared } => Getting(declared, parent, node, view),
            ExtensionPropertyResult { Property: var extension } => Getting(extension, parent, node, view),
            _ => [],
        };
    }

    private static ImmutableArray<Call> Getting(Property property, PropertyPattern parent, PropertySubpattern node, BodyView view)
    {
        var holder = Reached(parent, view);

        return CallOf(property, view.Signatures.OfGetter(property), new CallReceiver(holder.Stands, holder.At, parent.NarrowedType), [], node, view, new CallResult(node, node.MemberType));
    }

    private static TupleElement? PositionOf(TuplePattern tuple, Pattern element)
    {
        for(var index = 0; index < tuple.Elements.Count; index++)
        {
            if(ReferenceEquals(tuple.Elements[index], element))
            {
                return new TupleElement(tuple, index);
            }
        }

        return null;
    }

    private static IMistType ElementType(TupleElement node)
    {
        return Inner(node.Tuple.NarrowedType) is ITupleType tuple && node.Index < tuple.ElementTypes.Count
            ? tuple.ElementTypes[node.Index]
            : node.Tuple.Elements[node.Index].NarrowedType;
    }

    private static Stands ElementOf(TupleElement node, BodyView view)
    {
        return Field(node, Scrutinee(node.Tuple, view).Stands, [node.Index], ElementType(node), view);
    }

    private static ImmutableArray<Call> ReadingElement(TupleElement node, BodyView view)
    {
        return TestsOrBinds(node.Tuple.Elements[node.Index]) ? Made(Takes.Location(Operand(node, view), UseAction.Read, node, view)) : [];
    }

    private static ImmutableArray<Call> Counting(ListPattern node, BodyView view)
    {
        var holder = Reached(node, view);

        if((node.Reads?.Count ?? node.Slice?.Count) is not { } count)
        {
            Unrecorded(holder, node, "count");

            return [];
        }

        return Counted(new CallReceiver(holder.Stands, holder.At, node.NarrowedType), count, null, [], node, view);
    }

    private static object? ItemMember(ListPatternElement node, ListPattern list)
    {
        return node.IsSlice ? (object?)list.Slice?.Indexer ?? list.Slice?.Method : list.Reads?.Indexer;
    }

    private static Stands ItemOf(ListPatternElement node, BodyView view)
    {
        if(view.Taker(node) is not ListPattern list)
        {
            return Stands.Nothing;
        }

        if(ItemMember(node, list) is null)
        {
            Unrecorded(Reached(list, view), list, node.IsSlice ? "slicing member" : "indexer");

            return Stands.Copy;
        }

        return node.ScrutineeType is { } type && view.IsOwnedValue(type) ? Stands.Temporary(node) : Stands.Copy;
    }

    private static ImmutableArray<Call> ReadingItem(ListPatternElement node, BodyView view)
    {
        if(node.Subpattern is not { } subpattern || !TestsOrBinds(subpattern) || view.Taker(node) is not ListPattern list)
        {
            return [];
        }

        var holder = Reached(list, view);

        if(ItemMember(node, list) is not { } member)
        {
            Unrecorded(holder, list, node.IsSlice ? "slicing member" : "indexer");

            return [];
        }

        var result = new CallResult(node, node.ScrutineeType ?? subpattern.NarrowedType);

        return Counted(new CallReceiver(holder.Stands, holder.At, list.NarrowedType), null, member, [], node, view, result);
    }

    private static void Unrecorded(Matched holder, ListPattern list, string what)
    {
        if(!holder.Stands.Places.IsEmpty && (holder.Stands.As != StandsAs.Copy || RunsInPlace(list.NarrowedType)))
        {
            throw new NotSupportedException($"The uses table cannot read a list pattern over {list.NarrowedType.Name}: the model records no {what} for it.");
        }
    }

    private static bool TestsOrBinds(Pattern pattern)
    {
        return pattern switch
        {
            CatchAllPattern { Binding: null } => false,
            TuplePattern { TestedType: null, OpenPack: null, Binding: null, MovesScrutinee: false } tuple => tuple.Elements.Any(TestsOrBinds),
            ConjunctionPattern conjunction => conjunction.Operands.Any(TestsOrBinds),
            _ => true,
        };
    }

    private static ImmutableArray<Call> Made(ImmutableArray<Use> uses)
    {
        return uses.IsEmpty ? [] : [new Call { Uses = uses }];
    }
}