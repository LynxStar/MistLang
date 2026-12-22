using System.Collections.Immutable;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Ownership;

/// <summary>
/// The rows of a pattern. What a pattern is matched against is found once, by <see cref="Scrutinee"/>, from
/// what takes the pattern: the test's or the switch's operand, or the member its parent read. That operand's
/// deferred calls ran with the test's own Read, so every read a pattern makes takes it again with none.
/// </summary>
internal static partial class UsesTable
{
    private readonly record struct Matched(Stands Stands, object At, IMistType Type, object? Member);

    private const string ClrRoot = "System.Object";

    private static Row[] Patterns()
    {
        return
        [
            Row.For<IsPatternExpression>((_, _) => Stands.Copy, (node, step, view) => step.Kind == FlowStepKind.Run ? Testing(view, node.Scrutinee) : []),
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

        var at = ArmOf(pattern, view) is { Guard: not null } arm ? arm : matched.At;
        var stands = matched.At is MemberAccessExpression { MemberName: "Value" } payload && ResultTypes.Of(payload.Receiver.Type) is not null
            ? Operand(payload.Receiver, view) with { First = [] }
            : matched.At is PropertySubpattern member && ResultPayloadOf(member, view) is { } holder
            ? Reached(holder, view).Stands with { First = [] }
            : matched.Stands;

        return BindsMember(pattern, matched, view) ? [] : Made(Takes.By(stands, UseAction.Move, at, view));
    }

    private static SwitchArm? ArmOf(Pattern pattern, BodyView view)
    {
        return view.Taker(pattern) switch
        {
            SwitchArm arm => arm,
            Pattern outer when outer is ConjunctionPattern or DisjunctionPattern or NegatedPattern => ArmOf(outer, view),
            _ => null,
        };
    }

    private static ImmutableArray<Call> Binding(Pattern pattern, LocalVariable name, BodyView view)
    {
        var matched = Scrutinee(pattern, view);
        var named = Named(pattern, new Place(name), view);

        if(BindsMember(pattern, matched, view))
        {
            return [new Call { Starts = [named], Refused = [new RowRefusal(RowReason.MemberBoundByPattern, pattern, matched.Member)] }];
        }

        var stands = FreshResult(matched, view) ?? matched.Stands;

        if(SharedBy(pattern, name, matched, stands, view) is { } owned)
        {
            var handed = ReportOperand.Name(matched.At);

            return [new Call { Starts = [named], Refused = [new RowRefusal(RowReason.Shared, pattern, name, owned, name.Type, handed, ValueRole: handed is null ? "the matched value" : null)] }];
        }

        var uses = Moves(pattern) ? []
            : stands.As is StandsAs.Copy or StandsAs.Places && LentInPlace(name.Type, stands, view)
                ? For(Takes.Location(stands, LentAs(view.TierOf(name)), matched.At, view, until: name), name)
            : !view.IsOwnedValue(name.Type) ? Takes.By(stands, UseAction.Read, matched.At, view)
            : stands.As == StandsAs.Temporary ? MoveTo(stands, matched.At, view, "store", $"in '{name.Name}'")
            : For(Takes.By(stands, LentAs(view.TierOf(name)), matched.At, view, until: name), name);

        var arm = ArmOf(pattern, view);
        var choice = arm is null ? null : view.Taker(arm) as SwitchExpression;
        var handoff = !Moves(pattern) && stands.As == StandsAs.Temporary && arm?.Guard is not null && choice is not null
            ? new ArmHandoff(choice, named)
            : null;

        var limit = !Moves(pattern) && LendingConvention.LocatedStruct(name.Type) && choice is not null && ReadonlySwitchField(choice, view)
            ? Holder.Frozen : (Holder?)null;

        return [new Call { Uses = uses, Starts = [named], Handoff = handoff, BindingTierLimit = limit }];
    }

    // What a name is handed is asked of every value its position can hold: the scrutinee's own type and, for each leaf a
    // selecting scrutinee yields, as <see cref="HandedType"/> reads one, that leaf's type at the name's tuple position. A
    // union's test names one of the union's members, so there the name's own type says whether an Owned_Value is bound; an
    // optional binds what it holds. A pattern written 'owned' is the Tier rule's to refuse. <see cref="CanBe"/> answers by
    // what the emitted test can pass. MIST0553 lets an Owned_Type name no ordinary base, so the classes above an Owned_Value
    // that keep no ownership are the ones .NET supplies unnamed, and no Owned_Value is a function, an enum or a delegate.
    // A tuple's test is exact, so a tuple name holds only a tuple converted to it element by element, and what a type
    // parameter stands for only where the name has a type parameter of its own; an array's test is covariant in an element
    // held by reference. An abstract name takes the MIST0193 answer for a type declared owned and
    // <see cref="PatternAnalyzer.Underived"/> for a tuple or an array. A type parameter is closed with any of these, and a
    // newtype's conformances are not its source's, so each of those two is taken to be whatever its storage allows.
    private static IMistType? SharedBy(Pattern pattern, LocalVariable name, Matched matched, Stands stands, BodyView view)
    {
        if(Moves(pattern) || name.Type is ErrorType || OwnedTypes.IsOwnedType(name.Type, view.Clones))
        {
            return null;
        }

        var held = stands.As is StandsAs.Places or StandsAs.Temporary;
        var handed = held || matched.Member is TupleElement ? Leaves(pattern, view) : [];

        return (held ? handed.Prepend(matched.Type) : handed)
            .FirstOrDefault(type => Inner(type) is var bound and not UnionType && view.IsOwnedValue(bound) && CanBe(type, name.Type, view)) is { } owned
                ? Inner(owned)
                : null;
    }

    private static IEnumerable<IMistType> Leaves(Pattern pattern, BodyView view)
    {
        return view.Taker(pattern) switch
        {
            IsPatternExpression test => Operands.Selected(test.Scrutinee).Select(leaf => leaf.Type),
            SwitchArm arm when view.Taker(arm) is SwitchExpression switched => Operands.Selected(switched.Scrutinee).Select(leaf => leaf.Type),
            PropertySubpattern or ListPatternElement => [],
            TuplePattern tuple when PositionOf(tuple, pattern) is { } element => Leaves(tuple, view).Select(Inner).OfType<ITupleType>()
                .Where(yielded => element.Index < yielded.ElementTypes.Count).Select(yielded => yielded.ElementTypes[element.Index]),
            Pattern outer => Leaves(outer, view),
            _ => [],
        };
    }

    private static bool CanBe(IMistType handed, IMistType name, BodyView view)
    {
        var bound = Inner(handed);
        var named = Inner(name);
        var shaped = ReferenceEquals(Ancestry.Unwrap(OptionalUnion.InnerType(handed) ?? handed), bound);

        return named switch
        {
            _ when bound is UnionType => true,
            UnionType union => union.Constituents.Any(member => CanBe(handed, member, view)),
            IFunctionType => false,
            ITupleType tuple => !shaped || bound switch
            {
                ITupleType held => held.ElementTypes.Count == tuple.ElementTypes.Count
                    && held.ElementTypes.Zip(tuple.ElementTypes).All(pair => CanBeAt(pair.First, pair.Second, view)),
                TypeParameter => !OwnedTypes.IsReferenceStorage(bound) && CastAnalyzer.TypeParameters(tuple).Any(),
                _ => false,
            },
            _ when Indexability.ArrayElement(named) is { } item => shaped && bound switch
            {
                TypeParameter => !OwnedTypes.IsStructStorage(bound) && CanBe(bound, item, view),
                _ => Indexability.ArrayElement(bound) is { } held && (!view.IsOwnedValue(held) || (!OwnedTypes.IsStructStorage(Inner(held)) && CanBe(held, item, view))),
            },
            _ => (named is ConstructedType constructed ? constructed.Definition : named) switch
            {
                ClassType { IsSealed: false, DeclarationNode: null } supplied => supplied.FullyQualifiedName switch
                {
                    ClrRoot => true,
                    "System.ValueType" => !shaped || !OwnedTypes.IsReferenceStorage(bound),
                    "System.Array" => !shaped || bound is TypeParameter || Indexability.ArrayElement(bound) is not null,
                    _ => false,
                },
                ConcreteType => false,
                AbstractType contract => !shaped || bound is TypeParameter
                    || (OwnedDeclarations.IsOwned(bound) ? PatternAnalyzer.CanMatch(bound, named, interner: null) : PatternAnalyzer.Underived(bound, contract)),
                _ => true,
            },
        };
    }

    private static bool CanBeAt(IMistType held, IMistType named, BodyView view)
    {
        return view.IsOwnedValue(held) ? CanBe(held, named, view) : PatternAnalyzer.CanMatch(held, named, interner: null);
    }

    private static Stands? FreshResult(Matched matched, BodyView view)
    {
        return matched.At is MemberAccessExpression { MemberName: "Value" } payload && ResultTypes.Of(payload.Receiver.Type) is not null
            && Operand(payload.Receiver, view) is { As: StandsAs.Temporary } fresh
                ? fresh with { First = [] }
                : null;
    }

    private static bool LentInPlace(IMistType type, Stands stands, BodyView view)
    {
        return LendingConvention.LocatedStruct(type)
            || (LendingConvention.Located(type) && stands.Places.Any(place => HoldsLease(place.Root, view)));
    }

    internal static Expression? PatternLender(LocalVariable name, BodyView view)
    {
        if(view.DeclarationOf(name) is not Pattern pattern || Moves(pattern) || view.TierOf(name) != Holder.Borrowed)
        {
            return null;
        }

        var matched = Scrutinee(pattern, view);
        return matched is { Member: null, At: Expression source } && !matched.Stands.Places.IsEmpty && LentInPlace(name.Type, matched.Stands, view)
            ? source
            : null;
    }

    private static UseAction LentAs(Holder tier)
    {
        return Lends(tier is Holder.Frozen or Holder.ReadonlyRef ? tier : Holder.Borrowed) ?? UseAction.Borrow;
    }

    private static bool Moves(Pattern pattern)
    {
        return pattern is TypeTestPattern { MovesScrutinee: true } or TuplePattern { MovesScrutinee: true };
    }

    private static bool IsInstalledValue(Place place, BodyView view)
    {
        return !place.IsField && place.Root switch
        {
            Installed { Scope: WithBlockStatement } => true,
            LocalVariable local => view.DeclarationOf(local) switch
            {
                WithBlockStatement => true,
                Pattern pattern => !Moves(pattern) && Scrutinee(pattern, view).Stands.Places.Any(source => IsInstalledValue(source, view)),
                _ => false,
            },
            _ => false,
        };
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
            PropertySubpattern member when ResultPayloadOf(member, view) is not null => new Matched(Operand(member, view), member, member.MemberType, null),
            PropertySubpattern member => new Matched(Operand(member, view), member, member.MemberType, member),
            ListPatternElement item => new Matched(Operand(item, view), item, item.ScrutineeType ?? pattern.NarrowedType, item),
            TuplePattern tuple when PositionOf(tuple, pattern) is { } element => new Matched(Operand(element, view), element, ElementType(element), element),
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
            PropertyResult { Property: var property } when ResultPayloadOf(node, view) is not null => Field(node, holder, [property], node.MemberType, view),
            PropertyResult or ExtensionPropertyResult => view.IsOwnedValue(node.MemberType) ? Stands.Temporary(node) : Stands.Copy,
            _ => Stands.Nothing,
        };
    }

    /// <summary>
    /// The Result whose Value a mixed switch's payload arm tests. That member is the payload hook's scrutinee, so it
    /// is the Result's projected storage, lent or moved with the Result rather than bound as a member of it.
    /// </summary>
    private static PropertyPattern? ResultPayloadOf(PropertySubpattern member, BodyView view)
    {
        return member.Member is PropertyResult { Property: { Name: "Value", IsProjectedStorage: true } }
            && view.Taker(member) is PropertyPattern parent && ResultTypes.Of(parent.NarrowedType) is not null
                ? parent
                : null;
    }

    private static ImmutableArray<Call> ReadingMember(PropertySubpattern node, BodyView view)
    {
        if(!PatternCalls.TestsOrBinds(node.Pattern) || view.Taker(node) is not PropertyPattern parent)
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

        return CallOf(property, view.Signatures.OfGetter(property), new CallReceiver(holder.Stands, holder.At, parent.NarrowedType), [], node, view, ResultAt(node));
    }

    internal static Expression? WritablePatternReceiver(object node, BodyView view)
    {
        var parent = node switch
        {
            PropertySubpattern { IsMemberFailed: false, Member: PropertyResult or ExtensionPropertyResult } => view.Taker(node) as PropertyPattern,
            ListPattern list => (Pattern)list,
            ListPatternElement => view.Taker(node) as ListPattern,
            _ => null,
        };
        if(parent is null || !OwnedTypes.IsValue(Requirement.Unrefined(parent.NarrowedType)) || !view.IsOwnedValue(parent.NarrowedType))
        {
            return null;
        }

        var calls = Of(new FlowStep(FlowStepKind.Run, node), view);
        return calls.IsEmpty ? null : PatternLocation(calls[^1].Uses.FirstOrDefault(use => use is { Role: UseRole.Receiver, Action: UseAction.Borrow }).At, view);
    }

    private static Expression? PatternLocation(object? reached, BodyView view)
    {
        return reached switch
        {
            Expression source => source,
            PropertySubpattern { Member: FieldResult { Field.Modifiers.IsStatic: false } field, IsMemberFailed: false } part
                when view.Taker(part) is PropertyPattern parent && PatternLocation(Reached(parent, view).At, view) is { } holder
                => new MemberAccessExpression(part.Node, holder, part.MemberName, part.MemberType, member: field),
            _ => null,
        };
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
        return PatternCalls.TestsOrBinds(node.Tuple.Elements[node.Index]) ? Made(Takes.Location(Operand(node, view), UseAction.Read, node, view)) : [];
    }

    private static ImmutableArray<Call> Counting(ListPattern node, BodyView view)
    {
        if(node.Elements is [{ IsSlice: true, Subpattern: null }])
        {
            return [];
        }

        var holder = Reached(node, view);

        return PatternCalls.CountOf(node) is { } count
            ? Counted(new CallReceiver(holder.Stands, holder.At, node.NarrowedType), count, null, [], node, view)
            : node.Indexer is null ? Supplied(holder, node, view) : [];
    }

    private static object? ItemMember(ListPatternElement node, ListPattern list)
    {
        return node.IsSlice ? (object?)list.Slice?.Indexer ?? list.Slice?.Method : list.Reads?.Indexer ?? list.Indexer;
    }

    private static Stands ItemOf(ListPatternElement node, BodyView view)
    {
        if(view.Taker(node) is not ListPattern list)
        {
            return Stands.Nothing;
        }

        return ItemMember(node, list) is not null && Yields(node) is { } type && view.IsOwnedValue(type) ? Stands.Temporary(node) : Stands.Copy;
    }

    private static ImmutableArray<Call> ReadingItem(ListPatternElement node, BodyView view)
    {
        if(node.Subpattern is not { } subpattern || !PatternCalls.TestsOrBinds(subpattern) || view.Taker(node) is not ListPattern list)
        {
            return [];
        }

        var holder = Reached(list, view);

        if(ItemMember(node, list) is not { } member)
        {
            return Supplied(holder, list, view);
        }

        return Counted(new CallReceiver(holder.Stands, holder.At, list.NarrowedType), null, member, [], node, view, ResultAt(node));
    }

    /// <summary>
    /// A read the model records no member for is the target's own: an array's, a string's or a span's length,
    /// element or slice. On an Owned_Value that is a .NET member run on an owned receiver (ownership-v3
    /// Requirement 11.2); on a struct held in a field it reads that field in place; a copy was read where it was
    /// reached.
    /// </summary>
    private static ImmutableArray<Call> Supplied(Matched holder, ListPattern list, BodyView view)
    {
        var stands = holder.Stands;

        if(stands.Places.IsEmpty)
        {
            return [];
        }

        if(view.IsOwnedValue(list.NarrowedType))
        {
            return [new Call { Refused = [new RowRefusal(RowReason.ClrMemberOnOwnedValue, holder.At, ImplicitClrUse.ListPattern, list.NarrowedType, ValueName: ReportOperand.Name(holder.At))] }];
        }

        return RunsInPlace(list.NarrowedType) ? Made(Takes.Location(stands, UseAction.Read, holder.At, view, role: UseRole.Receiver)) : [];
    }

    private static ImmutableArray<Call> Made(ImmutableArray<Use> uses)
    {
        return uses.IsEmpty ? [] : [new Call { Uses = uses }];
    }
}