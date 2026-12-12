using System.Collections.Immutable;
using System.Numerics;
using Mist.ProgramAnalysis.Facts;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Rules;

/// <summary>
/// What a dependent slot read through a value is, <c>a.Length</c> or <c>ring.Capacity</c>, and what a slot
/// argument admits (runtime-dependent-values Requirements 1, 7 and 9). A literal is its constant and a
/// dependent parameter the value bound under it. Any other slot of a class or a struct, a capture, a
/// refinement or <c>unknown</c>, is the value under the member holder of the receiver, which an object
/// keeps for life: a creation records it equal to the value it closed the object with, a copy or a cast
/// carries it, a write to the variable ends it, and the receiver type's refinement is a fact on it. A capture
/// admits the refinement <see cref="Keep"/> fixes at its Declare step, never its value. The slot of an
/// abstract is keyed by the object together with the closing the receiver's type names, since two types over
/// one object may hold two of its closings (Requirement 11.7).
/// </summary>
internal static class SlotReads
{
    public static TypeParameter? Parameter(MemberAccessExpression access)
    {
        return access is { IsConditional: false, IsFailed: false, Receiver: not TypeReferenceExpression, Member: TypeResult { Type: TypeParameter { IsDependent: true, IsPack: false } parameter } }
            ? parameter
            : null;
    }

    public static MemberAccessExpression? ReceiverRead(SlotCapture capture, Expression receiver)
    {
        return Written(capture.Initializer) is MemberAccessExpression read && ReferenceEquals(read.Receiver, receiver) && Parameter(read) is not null ? read : null;
    }

    public static object? Member(MemberAccessExpression access)
    {
        return Parameter(access) switch
        {
            { DeclaringType: AbstractType } parameter => new AbstractSlot(parameter, Reaching(access, parameter)?.FullyQualifiedName ?? ""),
            { } parameter => parameter,
            null => IsStringLength(access) ? "Length" : null,
        };
    }

    public static bool IsLength(MemberAccessExpression access)
    {
        return Lengths.IsSized(access.Receiver.Type) && (Parameter(access) is { Ordinal: 1 } || IsStringLength(access));
    }

    public static MemberAccessExpression? LengthOf(Expression receiver)
    {
        return Requirement.Unrefined(receiver.Type) is ConstructedType { Definition: ConcreteType { TypeParametersList: [_, { IsDependent: true } length, ..] } definition }
            && Lengths.IsIndexable(definition)
                ? Read(receiver, length)
                : null;
    }

    public static MemberAccessExpression Read(Expression receiver, TypeParameter parameter, ConstructedType? closing = null)
    {
        if(closing is not null && parameter.Ordinal < closing.TypeArguments.Count
            && closing.TypeArguments[parameter.Ordinal] is CapturedValue { Capture.Initializer: MemberAccessExpression own }
            && ReferenceEquals(own.Receiver, receiver) && ReferenceEquals(Parameter(own), parameter))
        {
            return own;
        }

        return new MemberAccessExpression(receiver.Node, receiver, parameter.Name, parameter.Domain ?? receiver.Type,
            member: new TypeResult(parameter, closing is null ? null : [closing]));
    }

    public static IMistType? Contract(Expression expression)
    {
        return expression switch
        {
            MemberAccessExpression access when Parameter(access) is { } parameter => InstanceSlotRead.Contract(parameter),
            TypeReferenceExpression { ReferencedType: TypeParameter { IsDependent: true, IsPack: false } parameter } => InstanceSlotRead.Contract(parameter),
            _ => null,
        };
    }

    public static IMistType? Argument(MemberAccessExpression access, TypeParameter parameter)
    {
        return Reaching(access, parameter) is { } closing && parameter.Ordinal < closing.TypeArguments.Count
            ? closing.TypeArguments[parameter.Ordinal]
            : null;
    }

    private static ConstructedType? Reaching(MemberAccessExpression access, TypeParameter parameter)
    {
        var receiver = Receiving(access.Receiver.Type);
        return access.Member is TypeResult { BaseConstructions.Count: > 0 } found
            ? InstanceSlotRead.Closing(found, receiver as ConstructedType, interner: null)
            : parameter.DeclaringType is { } definition ? Reaching(receiver, definition) : null;
    }

    // A value typed by a type parameter is a value of each of its constraints, and a member reached through it is found
    // through one of them, so that constraint's closing is the one the value holds of the member's type (Requirement 7.6).
    public static IEnumerable<ConstructedType> Holdings(IMistType type)
    {
        return Holdings(Receiving(type), []);
    }

    private static IEnumerable<ConstructedType> Holdings(IMistType receiving, HashSet<TypeParameter> visited)
    {
        return receiving switch
        {
            ConstructedType closing => [closing],
            TypeParameter parameter when visited.Add(parameter) => parameter.ConstraintsList.OfType<TypeConstraint>()
                .SelectMany(constraint => Holdings(Receiving(constraint.ConstraintType), visited)).ToList(),
            _ => [],
        };
    }

    public static ConstructedType? Holding(IMistType type, IMistType definition)
    {
        return Holdings(type).FirstOrDefault(closing => Closing(closing, definition) is not null);
    }

    public static ConstructedType? Reaching(IMistType type, IMistType definition)
    {
        return Closing(Receiving(type), definition) ?? (Holding(type, definition) is { } holding ? Closing(holding, definition) : null);
    }

    public static ConstructedType? Closing(IMistType source, IMistType definition)
    {
        return Closing(source, definition, []);
    }

    private static ConstructedType? Closing(IMistType source, IMistType definition, HashSet<string> visited)
    {
        var from = Plain(source);

        if(from is ConstructedType constructed && (ReferenceEquals(constructed.Definition, definition) || ConversionRelation.IsIdentity(constructed.Definition, definition)))
        {
            return constructed;
        }

        return ConversionRelation.Bases(from)
            .Where(wider => visited.Add(wider.FullyQualifiedName))
            .Select(wider => Closing(wider, definition, visited))
            .FirstOrDefault(found => found is not null);
    }

    public static Term? Value(ref FactState state, FactReading reading, IMistType argument, Expression? through, TypeParameter parameter, bool evaluated = false)
    {
        return argument switch
        {
            LiftedType lifted when Constant(lifted) is { } constant => new Term(constant),
            CapturedValue captured when through is not null && Creates(through, captured.Capture)
                => reading.Read(ref state, new LocalReferenceExpression(captured.Capture.Initializer.Node, captured.Capture)),
            CapturedValue or UnknownType or UnknownValueType when through is not null && parameter.DeclaringType is ClassType or StructType or AbstractType
                => evaluated ? reading.Own(ref state, Read(through, parameter)) : reading.Read(ref state, Read(through, parameter)),
            CapturedValue captured => reading.Read(ref state, new LocalReferenceExpression(captured.Capture.Initializer.Node, captured.Capture)),
            TypeParameter { IsDependent: true } dependent => reading.Symbol(ref state, new SymbolicBound(dependent.Name, ComparisonKind.Equal) { Named = dependent }),
            ParameterValue held => reading.Symbol(ref state, new SymbolicBound(held.Parameter.Name, ComparisonKind.Equal) { Named = held.Parameter }),
            _ => null,
        };
    }

    private static bool Creates(Expression through, SlotCapture capture)
    {
        return Written(through) is NewExpression or ArrayCreationExpression or StackallocExpression or DefaultExpression or InvocationExpression
            && SlotCapture.Of(Written(through)).Contains(capture);
    }

    public static bool StandsForOneValue(IMistType argument)
    {
        return argument is LiftedType or ParameterValue or TypeParameter { IsDependent: true };
    }

    public static FactState Keep(FactState state, SlotCapture capture)
    {
        return state.Bindings.Get(capture) is { } value && IntegralTypes.Range(capture.Type) is not null
            ? state with { Kept = state.Kept.SetItem(capture, state.Bag.Intervals(value).And(IntegralSet.Of(Typed(capture.Type)))) }
            : state;
    }

    public static IntegralSet? Handed(FactState state, SlotCapture capture)
    {
        if(state.Kept.TryGetValue(capture, out var kept))
        {
            return kept;
        }

        return Requirement.Unrefined(capture.Type).FullyQualifiedName == WellKnownTypes.Boolean.FullyQualifiedName && state.Bindings.Get(capture) is { } value
            ? state.Bag.Intervals(value).And(new IntegralSet([new IntegralInterval(BigInteger.Zero, BigInteger.One)]))
            : null;
    }

    public static Admitted? Refinement(FactState state, IMistType argument)
    {
        return argument switch
        {
            CapturedValue captured when IntegralTypes.Range(captured.Capture.Type) is not null => state.Kept.TryGetValue(captured.Capture, out var kept)
                ? FactState.AdmittedValues(kept)
                : Typed(captured.Capture.Type).And(Typed(Written(captured.Capture.Initializer).Type)),
            RefinementArgument refinement when IntegralTypes.Range(refinement.Domain) is not null
                => Typed(refinement.Refinement).And(refinement.Contract is { } contract ? Typed(contract) : Admitted.Everything).And(Typed(refinement.Domain)),
            LiftedType lifted when Constant(lifted) is { } constant && constant >= long.MinValue && constant <= long.MaxValue => Admitted.Exactly((long)constant),
            _ => null,
        };
    }

    public static bool IsStamped(TypeParameter parameter)
    {
        return parameter.Domain is { } domain && DependentDomains.Primitive(domain) is { } primitive
            && DependentDomains.KindOf(primitive) == DependentKind.ReadonlyStampable;
    }

    /// <summary>
    /// Whether every value <paramref name="argument"/> may hold lies in what <paramref name="slot"/> admits, for a slot
    /// whose domain the flow spec records no facts for (runtime-dependent-values Requirement 6). Each side lies in the
    /// types it was written with, so the judgement is containment between those types.
    /// </summary>
    public static bool StampedWithin(IMistType argument, IMistType slot, TypeParameter parameter, bool admitForwarded = false)
    {
        var holds = admitForwarded && argument is TypeParameter { IsDependent: true, Domain: { } domain }
            ? [domain]
            : StampedTypes(argument, parameter);

        return holds is not null && StampedTypes(slot, parameter) is { } admits
            && admits.All(admitted => holds.Exists(held => RefinementClosings.StampedTypeFits(held, admitted)));
    }

    public static IEnumerable<IMistType> StampedRefinements(IMistType argument, TypeParameter parameter)
    {
        return parameter.Domain is { } domain && StampedTypes(argument, parameter) is { } types
            ? types.Where(type => !ConversionRelation.IsWithinAsItself(domain, type))
            : [];
    }

    public static FactState LearnStamped(FactState state, Term term, IMistType argument, TypeParameter parameter)
    {
        return LearnStamped(state, term, StampedTypes(argument, parameter) ?? []);
    }

    private static FactState LearnStamped(FactState state, Term term, IEnumerable<IMistType> types)
    {
        if(term is not { Constant.IsZero: true, Variables: [var value] } || !term.Multipliers[0].IsOne)
        {
            return state;
        }

        var known = state.Details.GetValueOrDefault(value) ?? Knowledge.Unknown;
        return WithStamped(state, value, types.Aggregate(known.StampedRefinements, AddRefinements), known);
    }

    private static FactState WithStamped(FactState state, Value value, ImmutableHashSet<RefinedType> refinements, Knowledge known)
    {
        return ReferenceEquals(refinements, known.StampedRefinements)
            ? state : state with { Details = state.Details.SetItem(value, known with { StampedRefinements = refinements }) };
    }

    private static ImmutableHashSet<RefinedType> AddRefinements(ImmutableHashSet<RefinedType> known, IMistType type)
    {
        while(Requirement.Refined(type) is RefinedType refinement)
        {
            if(!refinement.IsAnonymous)
            {
                known = known.Add(refinement);
            }

            type = refinement.BaseType;
        }

        return known;
    }

    public static bool ProvesStamped(FactState state, Term? term, IMistType target)
    {
        if(Requirement.Refined(target) is not RefinedType refinement
            || term is not { Constant.IsZero: true, Variables: [var value] } || !term.Multipliers[0].IsOne)
        {
            return false;
        }

        bool proven(Value candidate)
        {
            return state.Details.GetValueOrDefault(candidate)?.StampedRefinements.Any(known => ContractImplication.IncludesRefinement(known, refinement)) == true;
        }

        return proven(value) || state.Bag.Alternatives.All(path => state.Bag.EqualValues(value, path).Any(proven));
    }

    private static List<IMistType>? StampedTypes(IMistType argument, TypeParameter parameter)
    {
        return argument switch
        {
            CapturedValue captured => [captured.Capture.Type, Written(captured.Capture.Initializer).Type],
            RefinementArgument refinement => [refinement.Refinement, .. refinement.Contract is { } contract ? [contract] : Array.Empty<IMistType>()],
            UnknownType or UnknownValueType => parameter.Domain is { } domain ? [domain] : null,
            _ => null,
        };
    }

    public static Admitted Typed(IMistType type)
    {
        var values = Requirement.ValuesOf(type) ?? Admitted.Everything;

        return IntegralTypes.Range(type) is { } range ? values.And(FactState.AdmittedValues(new IntegralSet([range]))) : values;
    }

    public static FactState Created(FactState state, Expression expression, Term term, FactReading reading)
    {
        if(term is not { Constant.IsZero: true, Variables: [var made] } || !term.Multipliers[0].IsOne)
        {
            return state;
        }

        if(expression is BinaryExpression { Operator: { } called } operation && SlotIdentity.Closer(operation) is { } closer
            && state.Results.GetValueOrDefault(closer) is { Constant.IsZero: true, Variables: [var from] } closed && closed.Multipliers[0].IsOne)
        {
            return Returned(state, called.ReturnType, expression.Type, from, made);
        }

        var cast = expression switch
        {
            CastExpression { Operator: null } converted => converted.Operand,
            AsExpression converted => converted.Operand,
            _ => null,
        };

        if(cast is not null)
        {
            return state.Results.GetValueOrDefault(cast) is { Constant.IsZero: true, Variables: [var operand] } read && read.Multipliers[0].IsOne ? Carry(state, operand, made) : state;
        }

        state = Reached(state, expression, made, reading);

        var owned = SlotCapture.Of(expression).Concat(expression is InvocationExpression { Receiver: MemberAccessExpression receiver } ? receiver.Captures : []).ToList();

        if(owned.Count == 0 || Receiving(expression.Type) is not ConstructedType { Definition: IHasTypeParameters declared } closing || closing.Definition is not (ClassType or StructType or AbstractType))
        {
            return state;
        }

        foreach(var parameter in declared.TypeParametersList.Where(parameter => parameter is { IsDependent: true, IsPack: false } && parameter.Ordinal < closing.TypeArguments.Count))
        {
            if(closing.TypeArguments[parameter.Ordinal] is CapturedValue captured && owned.Exists(capture => ReferenceEquals(capture, captured.Capture))
                && state.Bindings.Get(captured.Capture) is { } value)
            {
                state = state with { Bindings = state.Bindings.Set(new MemberHolder(made, Member(Read(expression, parameter)) ?? parameter), value) };
            }
        }

        return state;
    }

    private static FactState Reached(FactState state, Expression expression, Value made, FactReading reading)
    {
        if(Receiving(expression.Type) is not ConstructedType { Definition: ClassType or StructType or AbstractType, Definition: IHasTypeParameters closing }
            || OwnSlots.Reached(expression) is not var (_, declared, _) || Receiving(declared) is not ConstructedType { Definition: var written } || !ReferenceEquals(written, closing))
        {
            return state;
        }

        foreach(var parameter in closing.TypeParametersList.Where(parameter => parameter is { IsDependent: true, IsPack: false }))
        {
            if(OwnSlots.Read(expression, parameter.Ordinal) is not { } access)
            {
                continue;
            }

            var known = state.Details.GetValueOrDefault(made) ?? Knowledge.Unknown;
            state = state with { Details = state.Details.SetItem(made, known with { MemberResultSlots = known.MemberResultSlots.Add(parameter.Ordinal) }) };
            if(state.Results.GetValueOrDefault(access.Receiver) is { Constant.IsZero: true, Variables: [_] } read && read.Multipliers[0].IsOne)
            {
                var slot = reading.Own(ref state, access);
                var value = HeldValue(ref state, parameter, expression, slot);
                state = state with { Bindings = state.Bindings.Set(new MemberHolder(made, Member(Read(expression, parameter)) ?? parameter), value) };
            }
        }

        return state;
    }

    public static ImmutableHashSet<int> MemberResultSlots(FactState state, Expression expression, IMistType? target = null)
    {
        var source = Written(expression);
        if(target is not null && (Receiving(source.Type) is not ConstructedType from || Receiving(target) is not ConstructedType to
            || !ReferenceEquals(from.Definition, to.Definition)))
        {
            return [];
        }

        var evaluated = state.Results.GetValueOrDefault(source);
        var value = evaluated is { Constant.IsZero: true, Variables: [var result] } && evaluated.Multipliers[0].IsOne
            ? result
            : state.Bindings.Get(FactFlow.Holder(source) ?? source);

        return value is not null && state.Details.GetValueOrDefault(value) is { } known ? known.MemberResultSlots : [];
    }

    private static Value HeldValue(ref FactState state, TypeParameter parameter, Expression expression, Term term)
    {
        if(term is { Constant.IsZero: true, Variables: [var held] } && term.Multipliers[0].IsOne)
        {
            return held;
        }

        var read = Read(expression, parameter);
        var value = FactReading.Fresh(ref state, read.Type, RefinementFindings.Display(read), read.Node);
        state = state with { Bag = state.Bag.Add(new Fact(new Term(value).Subtract(term), Relation.Equal)) };
        return value;
    }

    private static FactState Returned(FactState state, IMistType declared, IMistType result, Value from, Value made)
    {
        if(Receiving(declared) is not ConstructedType written || Receiving(result) is not ConstructedType { Definition: ClassType or StructType, Definition: IHasTypeParameters closing })
        {
            return state;
        }

        foreach(var parameter in closing.TypeParametersList.Where(parameter => parameter is { IsDependent: true, IsPack: false } && parameter.Ordinal < written.TypeArguments.Count))
        {
            if(written.TypeArguments[parameter.Ordinal] is TypeParameter { IsDependent: true } owner && state.Bindings.Get(new MemberHolder(from, owner)) is { } value)
            {
                state = state with { Bindings = state.Bindings.Set(new MemberHolder(made, parameter), value) };
            }
        }

        return state;
    }

    public static bool HasSlots(IMistType type)
    {
        return Holdings(type).Any(closing => closing.Definition is IHasTypeParameters declared && declared.TypeParametersList.Exists(parameter => parameter.IsDependent));
    }

    public static bool ChangesAbstractClosing(IMistType from, IMistType to)
    {
        return Receiving(from) is ConstructedType { Definition: AbstractType definition } source
            && Receiving(to) is ConstructedType target && ReferenceEquals(definition, target.Definition) && HasSlots(target)
            && source.FullyQualifiedName != target.FullyQualifiedName;
    }

    public static bool HasTupleSlots(IMistType type)
    {
        return Plain(type) is ITupleType tuple && tuple.ElementTypes.Any(element => HasSlots(element) || HasTupleSlots(element));
    }

    public static FactState Copy(FactState state, FactReading reading, Value from, Value to, Expression value, IMistType type)
    {
        if(!ReferenceEquals(from, to))
        {
            // Materialize the source's immutable slots against its current value before either storage location changes.
            foreach(var (closing, parameter) in DependentSlots(value.Type))
            {
                var read = Read(value, parameter, closing);
                if(Argument(read, parameter) is { } argument && !StandsForOneValue(argument))
                {
                    _ = reading.HoldSlot(ref state, from, read, parameter);
                }
            }
        }

        return Carry(state, from, to, value, type);
    }

    private static IEnumerable<(ConstructedType Closing, TypeParameter Parameter)> DependentSlots(IMistType type)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var pending = new Queue<IMistType>(Holdings(type));
        while(pending.TryDequeue(out var reached))
        {
            if(!seen.Add(reached.FullyQualifiedName))
            {
                continue;
            }

            if(reached is ConstructedType { Definition: IHasTypeParameters generic } closing)
            {
                foreach(var parameter in generic.TypeParametersList.Where(parameter => parameter is { IsDependent: true, IsPack: false }))
                {
                    yield return (closing, parameter);
                }
            }

            foreach(var wider in ConversionRelation.Bases(reached))
            {
                pending.Enqueue(wider);
            }
        }
    }

    public static FactState Carry(FactState state, Value from, Value to, Expression value, IMistType type)
    {
        return Kept(Carry(state, from, to), from, to, Written(value), type);
    }

    private static FactState Kept(FactState state, Value from, Value to, Expression source, IMistType type)
    {
        if(ConversionClassifier.IntoAbstract(source.Type, type, source is NewExpression) is not { Closings: [var kept] } into
            || Closing(Receiving(type), into.Target.Definition) is not { Definition: IHasTypeParameters declared } target)
        {
            return state;
        }

        if(into.Kind == AbstractConversionKind.Same)
        {
            if(kept.Closing.FullyQualifiedName == target.FullyQualifiedName)
            {
                return state;
            }

            // A same-abstract conversion keeps the selected closing, which is now read through the target's spelling.
            foreach(var parameter in declared.TypeParametersList.Where(parameter => parameter is { IsDependent: true, IsPack: false }))
            {
                var original = new AbstractSlot(parameter, kept.Closing.FullyQualifiedName);
                if(state.Bindings.Get(new MemberHolder(from, original)) is { } held)
                {
                    state = state with { Bindings = state.Bindings.Set(new MemberHolder(to, new AbstractSlot(parameter, target.FullyQualifiedName)), held) };
                }
            }

            return state;
        }

        foreach(var parameter in declared.TypeParametersList.Where(parameter => parameter is { IsDependent: true, IsPack: false } && parameter.Ordinal < kept.Open.TypeArguments.Count))
        {
            if(kept.Open.TypeArguments[parameter.Ordinal] is TypeParameter { IsDependent: true, IsPack: false, DeclaringType: ClassType or StructType } own
                && state.Bindings.Get(new MemberHolder(from, own)) is { } value)
            {
                state = state with { Bindings = state.Bindings.Set(new MemberHolder(to, new AbstractSlot(parameter, target.FullyQualifiedName)), value) };
            }
        }

        return state;
    }

    public static FactState Carry(FactState state, Value from, Value to)
    {
        if(ReferenceEquals(from, to))
        {
            return state;
        }

        foreach(var holder in state.Bindings.Order.OfType<MemberHolder>().Where(holder => ReferenceEquals(holder.Receiver, from) && holder.Member is TypeParameter or AbstractSlot).ToList())
        {
            state = state with { Bindings = state.Bindings.Set(holder with { Receiver = to }, state.Bindings.Values[holder]) };
        }

        return state;
    }

    public static BigInteger? Constant(LiftedType lifted)
    {
        return lifted.Value switch
        {
            long value => value,
            int value => value,
            short value => value,
            sbyte value => value,
            byte value => value,
            ushort value => value,
            uint value => value,
            ulong value => value,
            char value => value,
            bool value => value ? 1 : 0,
            _ => null,
        };
    }

    public static BigInteger? Known(FactState state, CapturedValue captured)
    {
        var values = state.Kept.TryGetValue(captured.Capture, out var kept) ? kept
            : state.Bindings.Get(captured.Capture) is { } value ? state.Bag.Intervals(value) : IntegralSet.Everything;

        return values.Intervals is [var only] && only.Low is { } low && low == only.High ? low : null;
    }

    public static FactState LearnPattern(FactState state, FactReading reading, IsPatternExpression test, bool holds)
    {
        var scrutinee = test.Scrutinee;
        if(Plain(scrutinee.Type) is StructType structure && MatchedRefinements(test.Pattern, structure, holds) is { IsEmpty: false } refinements
            && DependentDomains.KindOf(structure) == DependentKind.ReadonlyStampable
            && reading.Evaluated(ref state, scrutinee) is { Constant.IsZero: true, Variables: [var value] } matched && matched.Multipliers[0].IsOne)
        {
            var bag = state.Bag;
            // Keeping proof on values equal on every path lets later joins retain it when different copies were tested.
            var copies = bag.Alternatives.Select(path => bag.EqualValues(value, path)).Aggregate((left, right) => left.Intersect(right));
            foreach(var copy in copies.Where(copy => ReferenceEquals(Plain(copy.Type), structure)))
            {
                var known = state.Details.GetValueOrDefault(copy) ?? Knowledge.Unknown;
                state = WithStamped(state, copy, known.StampedRefinements.Union(refinements), known);
            }
        }

        return holds && test.Pattern is TypeTestPattern typed ? Tested(state, reading, scrutinee, typed.NarrowedType) : state;
    }

    private static ImmutableHashSet<RefinedType> MatchedRefinements(Pattern pattern, StructType domain, bool holds)
    {
        return pattern switch
        {
            TypeTestPattern test when holds && ReferenceEquals(Plain(test.NarrowedType), domain) => AddRefinements([], test.NarrowedType),
            PropertyPattern { TypeTest: { } test } when holds => MatchedRefinements(test, domain, holds),
            NegatedPattern negated => MatchedRefinements(negated.Operand, domain, !holds),
            ConjunctionPattern conjunction => MatchedRefinements(conjunction.Operands, domain, holds, all: holds),
            DisjunctionPattern disjunction => MatchedRefinements(disjunction.Operands, domain, holds, all: !holds),
            _ => [],
        };
    }

    private static ImmutableHashSet<RefinedType> MatchedRefinements(IReadOnlyList<Pattern> operands, StructType domain, bool holds, bool all)
    {
        var proofs = operands.Select(operand => MatchedRefinements(operand, domain, holds));
        return all ? proofs.Aggregate(ImmutableHashSet<RefinedType>.Empty, (known, next) => known.Union(next))
            : proofs.DefaultIfEmpty(ImmutableHashSet<RefinedType>.Empty).Aggregate((known, next) => known.Intersect(next));
    }

    public static FactState Tested(FactState state, FactReading reading, Expression scrutinee, IMistType tested)
    {
        var value = Written(scrutinee);
        if(Plain(tested) is not ConstructedType { Definition: IHasTypeParameters declared } closing || Closing(value.Type, closing.Definition) is not { } source)
        {
            return state;
        }

        foreach(var parameter in declared.TypeParametersList.Where(parameter => parameter is { IsDependent: true, IsPack: false }))
        {
            if(parameter.Ordinal >= closing.TypeArguments.Count || parameter.Ordinal >= source.TypeArguments.Count)
            {
                continue;
            }

            var argument = source.TypeArguments[parameter.Ordinal];
            var slot = closing.TypeArguments[parameter.Ordinal];
            var own = (source.Definition as IHasTypeParameters)?.TypeParametersList.Find(candidate => candidate.Ordinal == parameter.Ordinal) ?? parameter;

            if((slot is UnknownType or UnknownValueType or ErrorType && slot is not RefinementArgument) || ReferenceEquals(argument, slot)
                || (source.Definition is not (ClassType or StructType) && argument is not TypeParameter { IsDependent: true }))
            {
                continue;
            }

            if(Value(ref state, reading, argument, value, own) is not { } read)
            {
                continue;
            }

            if(StandsForOneValue(slot) && Value(ref state, reading, slot, null, parameter) is { } held)
            {
                state = state with { Bag = state.Bag.Add(new Fact(read.Subtract(held), Relation.Equal)) };
            }
            else if(Refinement(state, slot) is { IsEverything: false } admitted)
            {
                state = state with { Bag = state.Bag.AddAlternatives(ContractReader.Intervals(admitted, read)) };
            }
            else if(slot is CapturedValue or RefinementArgument && IsStamped(parameter))
            {
                state = LearnStamped(state, read, slot, parameter);
            }
        }

        return state;
    }

    public static Expression Written(Expression value)
    {
        return value switch
        {
            ImplicitConversionExpression conversion => Written(conversion.Operand),
            CloneExpression clone => Written(clone.Source),
            _ => value,
        };
    }

    public static bool IsAbsent(Expression? value, FactState? state = null)
    {
        return value switch
        {
            VoidLiteralExpression { Reading: VoidReading.Absence } => true,
            DefaultExpression absent => OptionalUnion.IsOptional(Plain(absent.Type)),
            ImplicitConversionExpression { Operator: null, AmbiguousOperators.Count: 0 } conversion when OptionalUnion.IsOptional(Plain(conversion.Type))
                => IsAbsent(conversion.Operand, state),
            not null when state?.Results.GetValueOrDefault(value) is { Constant.IsZero: true, Variables: [var held] } term && term.Multipliers[0].IsOne
                => state.Details.GetValueOrDefault(held)?.IsAbsent == true,
            _ => false,
        };
    }

    public static IMistType Plain(IMistType type)
    {
        return Requirement.Unrefined(type);
    }

    public static IMistType Receiving(IMistType type)
    {
        return Plain(OptionalUnion.InnerType(Plain(type)) ?? type);
    }

    private static bool IsStringLength(MemberAccessExpression access)
    {
        var receiver = Requirement.Unrefined(access.Receiver.Type);

        return access.MemberName == "Length" && receiver.FullyQualifiedName == "Standard.String"
            && access.Member is PropertyResult { Property: { Modifiers.IsIntrinsic: true, DeclaringType: { } host } } && ReferenceEquals(host, receiver);
    }
}

internal sealed record AbstractSlot(TypeParameter Parameter, string Closing);