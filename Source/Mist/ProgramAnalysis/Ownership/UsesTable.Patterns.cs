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

    private readonly record struct Leaf(IMistType Type, IMistType As, bool Boxed = false);

    private const string ClrRoot = "System.Object";

    private static readonly HashSet<string> TupleContracts =
    [
        "System.IComparable", "System.IComparable<>", "System.IEquatable<>", "System.Collections.IStructuralComparable",
        "System.Collections.IStructuralEquatable", "System.Runtime.CompilerServices.ITuple",
    ];

    private static readonly HashSet<string> ArrayContracts =
    [
        "System.ICloneable", "System.Collections.IList", "System.Collections.ICollection", "System.Collections.IEnumerable",
        "System.Collections.IStructuralComparable", "System.Collections.IStructuralEquatable", "System.Collections.Generic.IList<>",
        "System.Collections.Generic.ICollection<>", "System.Collections.Generic.IEnumerable<>",
        "System.Collections.Generic.IReadOnlyList<>", "System.Collections.Generic.IReadOnlyCollection<>",
    ];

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

    // What a name is handed is asked of every value its position can hold: the scrutinee's own type and each leaf a
    // selecting scrutinee yields, as <see cref="HandedType"/> reads one. A union's test names one of the union's members,
    // so there the name's own type says whether an Owned_Value is bound; an optional binds what it holds. A pattern written
    // 'owned' is the Tier rule's to refuse. <see cref="CanBe"/> answers by what the emitted test can pass, which is asked
    // of the value as the conversions on its way left it: a tuple is rebuilt as each tuple it is converted to, and a union
    // converted to anything else stays the union, which no member's test reaches. Into a union a tuple becomes the member
    // the C# conversion selects, the identical one or else the one that converts to every other it reaches, and where
    // none is singled out it is taken to be any of them. A tuple's test and a value-held array element's are exact; an
    // array's is covariant in an element held by reference, by that element's own declaration.
    // Where the test's own input is a closed tuple the C# compiler decides it, so there a tuple name is answered element
    // by element. MIST0553 lets an Owned_Type name no ordinary base, so the classes above an Owned_Value are the ones .NET
    // supplies unnamed, and MIST0536 keeps every type parameter <see cref="OwnedTypeArguments.NeverOwned"/> admits off an
    // Owned_Value, so such a name is whatever its constraints leave. A newtype's conformances are not its source's, and a
    // type parameter that holds the value is closed with any Owned_Type, so each is taken to be whatever its storage allows.
    private static IMistType? SharedBy(Pattern pattern, LocalVariable name, Matched matched, Stands stands, BodyView view)
    {
        if(Moves(pattern) || name.Type is ErrorType || OwnedTypes.IsOwnedType(name.Type, view.Clones))
        {
            return null;
        }

        var held = stands.As is StandsAs.Places or StandsAs.Temporary;
        var handed = held || matched.Member is TupleElement ? Leaves(pattern, view) : [];

        return (held ? handed.Prepend(new Leaf(matched.Type, matched.Type)) : handed)
            .Where(leaf => (leaf.Boxed || Inner(leaf.Type) is not UnionType) && view.IsOwnedValue(Inner(leaf.Type)) && CanBe(leaf, name.Type, matched.Type, view))
            .Select(leaf => Inner(leaf.Type))
            .FirstOrDefault();
    }

    private static IEnumerable<Leaf> Leaves(Pattern pattern, BodyView view)
    {
        return view.Taker(pattern) switch
        {
            IsPatternExpression test => Yielded(test.Scrutinee),
            SwitchArm arm when view.Taker(arm) is SwitchExpression switched => Yielded(switched.Scrutinee),
            PropertySubpattern or ListPatternElement => [],
            TuplePattern tuple when PositionOf(tuple, pattern) is { } element => Leaves(tuple, view).SelectMany(leaf => At(leaf, element.Index)),
            Pattern outer => Leaves(outer, view),
            _ => [],
        };
    }

    private static IEnumerable<Leaf> Yielded(Expression expression)
    {
        IReadOnlyList<Expression> sources = expression switch
        {
            ImplicitConversionExpression { Operator: null } conversion => [conversion.Operand],
            CastExpression { Operator: null } cast => [cast.Operand],
            AsExpression converted => [converted.Operand],
            SwitchExpression choice => [.. choice.Arms.Select(arm => arm.Result)],
            CoalesceExpression coalesce => [coalesce.Left, coalesce.Right],
            _ => [],
        };

        return sources.Count == 0
            ? [new Leaf(expression.Type, expression.Type)]
            : sources.SelectMany(source => Yielded(source).SelectMany(leaf => Carried(leaf, source.Type, expression.Type)));
    }

    private static IEnumerable<Leaf> Carried(Leaf leaf, IMistType from, IMistType to)
    {
        return leaf.Boxed ? [leaf]
            : Inner(from) is UnionType && Inner(to) is not UnionType ? [leaf with { As = from, Boxed = true }]
            : Entered(leaf.As, to).Select(met => leaf with { As = met });
    }

    private static IReadOnlyList<IMistType> Entered(IMistType met, IMistType target)
    {
        if(Inner(met) is not ITupleType held)
        {
            return [met];
        }

        var tuples = Inner(target) switch
        {
            ITupleType tuple => [tuple],
            UnionType union => union.Constituents.Select(Inner).OfType<ITupleType>().Where(member => Converts(held, member)),
            _ => [],
        };
        var reached = tuples.Where(tuple => tuple.ElementTypes.Count == held.ElementTypes.Count).ToList();

        var chosen = reached.FindAll(member => ConversionClassifier.Classify(held, member) is ConversionKind.Identity) is [var same] ? [same]
            : reached.FindAll(member => reached.TrueForAll(other => Converts(member, other))) is [var narrowest] ? [narrowest]
            : reached;

        return chosen.Count == 0 ? [met] : chosen;
    }

    private static bool Converts(IMistType from, IMistType to)
    {
        return ConversionClassifier.Classify(from, to) is ConversionKind.Identity or ConversionKind.Implicit;
    }

    private static IEnumerable<Leaf> At(Leaf leaf, int index)
    {
        if(Inner(leaf.Type) is not ITupleType held || index >= held.ElementTypes.Count)
        {
            return [];
        }

        var element = held.ElementTypes[index];

        return !leaf.Boxed && ElementAt(leaf.As, held, index) is { } met ? Carried(new Leaf(element, element), element, met) : [new Leaf(element, element)];
    }

    private static IMistType? ElementAt(IMistType type, ITupleType like, int index)
    {
        return Inner(type) is ITupleType tuple && tuple.ElementTypes.Count == like.ElementTypes.Count ? tuple.ElementTypes[index] : null;
    }

    private static bool CanBe(Leaf handed, IMistType name, IMistType tested, BodyView view)
    {
        var bound = Inner(handed.Type);
        var named = Inner(name);
        var shaped = ReferenceEquals(Ancestry.Unwrap(OptionalUnion.InnerType(handed.Type) ?? handed.Type), bound);

        return named switch
        {
            _ when bound is UnionType && !handed.Boxed => true,
            UnionType union => (handed.Boxed && Exactly(handed.As, union, view)) || union.Constituents.Any(member => CanBe(handed, member, tested, view)),
            IFunctionType => false,
            TypeParameter open when shaped && OwnedTypeArguments.NeverOwned(open, view.Clones)
                => (!Bounding(open).Exists(OwnedTypes.IsStructStorage) || (Inner(handed.As) is ITupleType or UnionType && !view.IsOwnedValue(handed.As)))
                    && Bounds(open).All(limit => CanBe(handed, limit, tested, view)),
            ITupleType tuple => !shaped || (!handed.Boxed && Inner(handed.As) is ITupleType
                && (Exactly(handed.As, tuple, view) || (Decided(tested, tuple) && ElementsCanBe(handed, tuple, tested, view)))),
            _ when Indexability.ArrayElement(named) is { } item => shaped && !handed.Boxed && bound switch
            {
                TypeParameter => !OwnedTypes.IsStructStorage(bound) && Covers(bound, item, view),
                _ => Indexability.ArrayElement(bound) is { } held && Covers(held, item, view),
            },
            _ => Generic(named) switch
            {
                ClassType { IsSealed: false, DeclarationNode: null } supplied => supplied.FullyQualifiedName switch
                {
                    ClrRoot => true,
                    "System.ValueType" => !shaped || handed.Boxed || !OwnedTypes.IsReferenceStorage(bound),
                    "System.Array" => !shaped || (!handed.Boxed && (bound is TypeParameter || Indexability.ArrayElement(bound) is not null)),
                    _ => false,
                },
                ConcreteType => false,
                AbstractType contract => !shaped || (!handed.Boxed && bound switch
                {
                    TypeParameter => true,
                    ITupleType => Supplies(TupleContracts, bound, contract) && Arguments(named).All(argument => Exactly(handed.As, argument, view)),
                    _ when Indexability.ArrayElement(bound) is { } held
                        => Supplies(ArrayContracts, bound, contract) && Arguments(named).All(argument => Covers(held, argument, view)),
                    _ => OwnedDeclarations.IsOwned(bound) ? PatternAnalyzer.CanMatch(bound, named, interner: null) : PatternAnalyzer.Underived(bound, contract),
                }),
                _ => true,
            },
        };
    }

    private static bool Decided(IMistType tested, ITupleType name)
    {
        return Inner(tested) is ITupleType && !CastAnalyzer.TypeParameters(tested).Concat(CastAnalyzer.TypeParameters(name)).Any();
    }

    private static bool ElementsCanBe(Leaf handed, ITupleType name, IMistType tested, BodyView view)
    {
        return Inner(handed.Type) is ITupleType held && held.ElementTypes.Count == name.ElementTypes.Count
            && Enumerable.Range(0, held.ElementTypes.Count).All(index => view.IsOwnedValue(held.ElementTypes[index])
                ? At(handed, index).Any(leaf => CanBe(leaf, name.ElementTypes[index], ElementAt(tested, held, index) ?? name.ElementTypes[index], view))
                : PatternAnalyzer.CanMatch(held.ElementTypes[index], name.ElementTypes[index], interner: null));
    }

    private static bool Exactly(IMistType met, IMistType name, BodyView view)
    {
        return (Inner(met), Inner(name)) switch
        {
            (ITupleType left, ITupleType right) => left.ElementTypes.Count == right.ElementTypes.Count
                && left.ElementTypes.Zip(right.ElementTypes).All(pair => Exactly(pair.First, pair.Second, view)),
            var (left, right) => !view.IsOwnedValue(met) && (Unsettled(left) || Unsettled(right) || ConversionRelation.IsIdentity(left, right)
                || ConversionClassifier.AgreesUpToUnknownValues(left, right) || ConversionClassifier.AgreesUpToUnknownValues(right, left)),
        };
    }

    private static bool Unsettled(IMistType type)
    {
        return Comparability.IsIndeterminate(type) || CastAnalyzer.TypeParameters(type).Any();
    }

    private static bool Covers(IMistType element, IMistType name, BodyView view)
    {
        var held = Inner(element);
        var named = Inner(name);

        if(!view.IsOwnedValue(element) || ConversionRelation.IsIdentity(held, named) || (named is TypeParameter free && !OwnedTypeArguments.NeverOwned(free, view.Clones)))
        {
            return true;
        }

        if(held is UnionType || OwnedTypes.IsStructStorage(held))
        {
            return false;
        }

        return named switch
        {
            UnionType or ITupleType or IFunctionType => false,
            TypeParameter open => !Bounding(open).Exists(OwnedTypes.IsStructStorage) && Bounds(open).All(limit => Covers(element, limit, view)),
            _ when Indexability.ArrayElement(named) is { } item
                => held is TypeParameter ? Covers(element, item, view) : Indexability.ArrayElement(held) is { } inner && Covers(inner, item, view),
            _ => Generic(named) switch
            {
                ClassType { IsSealed: false, DeclarationNode: null } supplied
                    => supplied.FullyQualifiedName == ClrRoot
                        || (supplied.FullyQualifiedName == "System.Array" && (held is TypeParameter || Indexability.ArrayElement(held) is not null)),
                ConcreteType => false,
                AbstractType contract => held is TypeParameter || (Indexability.ArrayElement(held) is { } inner
                    ? Supplies(ArrayContracts, held, contract) && Arguments(named).All(argument => Covers(inner, argument, view))
                    : PatternAnalyzer.IsAlways(held, named)),
                _ => true,
            },
        };
    }

    private static List<TypeParameter> Bounding(TypeParameter open)
    {
        List<TypeParameter> chain = [open];

        for(var next = 0; next < chain.Count; next++)
        {
            chain.AddRange(Limits(chain[next]).OfType<TypeParameter>().Where(bound => !chain.Contains(bound)));
        }

        return chain;
    }

    private static IEnumerable<IMistType> Limits(TypeParameter open)
    {
        return open.ConstraintsList.OfType<TypeConstraint>().Select(bounded => Inner(bounded.ConstraintType));
    }

    private static IEnumerable<IMistType> Bounds(TypeParameter open)
    {
        return Bounding(open).SelectMany(Limits).Where(bound => Indexability.ArrayElement(bound) is null && Generic(bound) is ConcreteType or AbstractType);
    }

    private static bool Supplies(HashSet<string> contracts, IMistType held, AbstractType contract)
    {
        return contract.DeclarationNode is null ? contracts.Contains(contract.FullyQualifiedName) : PatternAnalyzer.Underived(held, contract);
    }

    private static IReadOnlyList<IMistType> Arguments(IMistType type)
    {
        return type is ConstructedType constructed ? constructed.TypeArguments : [];
    }

    private static IMistType Generic(IMistType type)
    {
        return type is ConstructedType constructed ? constructed.Definition : type;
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