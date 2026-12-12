using System.Globalization;
using System.Numerics;
using Mist.ProgramAnalysis.Facts;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Rules;

internal enum UnprovenKind
{
    Slot,
    Ambiguous,
    NeedsExactClass,
    Widens,
}

internal sealed record UnprovenSlot(IMistType Source, IMistType Target, string Left, string Right, Proof? Proof = null, string? Refinement = null)
{
    public UnprovenKind Kind { get; init; } = UnprovenKind.Slot;

    public IReadOnlyList<ConstructedType> Closings { get; init; } = [];

    public string? Suggestion { get; init; }

    public NestedHolding? Holding { get; init; }
}

/// <summary>
/// How a site meets the slots of the type it expects. By default a slot is met by refinement. A site
/// whose capture stands for one value, a call's own or a creation's own, meets it by equality (<see cref="Exact"/>),
/// and a site the other side can write through, a <c>ref</c> or <c>out</c> argument or a <c>ref</c> local,
/// by refinement equality (<see cref="Alike"/>), and by equality as well where the slot is exact. A member
/// reached through a value the binder gave no read of its own slot still stands for that value's slot
/// (Requirement 7.6), so a slot the <see cref="Receiver"/>'s type closes it with is met by equality with the
/// read through the receiver as evaluated. A slot nested in a type argument meets by refinement equality, and
/// by equality as well where it is exact, unless its capture was written inside a type the site states
/// (<see cref="Inner"/>), as <c>First&lt;Ring&lt;n&gt;&gt;</c> writes <c>n</c>, which stands for the refinement.
/// </summary>
internal sealed record SlotMeeting(IReadOnlyCollection<SlotCapture> Exact, bool Alike = false, Expression? Receiver = null)
{
    private static readonly HashSet<SlotCapture> NoValues = new(ReferenceEqualityComparer.Instance);

    private static readonly Dictionary<SlotCapture, TypeParameter> NoneOwned = new(ReferenceEqualityComparer.Instance);

    private static readonly Dictionary<Expression, FactState> NoneEvaluated = new(ReferenceEqualityComparer.Instance);

    private static readonly HashSet<Expression> NoneRefused = new(ReferenceEqualityComparer.Instance);

    public static readonly SlotMeeting Fit = new([]);

    public static readonly SlotMeeting Equal = new([], Alike: true);

    public IReadOnlyCollection<SlotCapture> Inner { get; init; } = [];

    public IReadOnlySet<SlotCapture> Values { get; init; } = NoValues;

    public IMistType? Declared { get; init; }

    public IReadOnlyList<ConstructedType>? Path { get; init; }

    public IReadOnlyDictionary<SlotCapture, TypeParameter> Owned { get; init; } = NoneOwned;

    public IReadOnlyDictionary<SlotCapture, TypeParameter> Reached { get; init; } = NoneOwned;

    public IReadOnlyDictionary<Expression, FactState> Evaluated { get; init; } = NoneEvaluated;

    public IReadOnlySet<Expression> Refused { get; init; } = NoneRefused;

    public Func<Expression, FactState?>? Continuing { get; init; }

    public bool OneValue(IMistType argument)
    {
        return SlotReads.StandsForOneValue(argument) || (argument is CapturedValue captured && (Values.Contains(captured.Capture) || Reached.ContainsKey(captured.Capture)));
    }

    public static IReadOnlyCollection<SlotCapture> Inside(IReadOnlyCollection<SlotCapture> exact, IEnumerable<IMistType>? stated)
    {
        var written = stated?.Where(argument => argument is not CapturedValue).ToList() ?? [];

        return written.Count == 0 ? [] : [.. exact.Where(capture => written.Exists(argument => CaptureScope.Mentions(argument, capture)))];
    }

    public bool IsExact(IMistType slot)
    {
        return (slot is CapturedValue captured && Exact.Any(capture => ReferenceEquals(capture, captured.Capture))) || ReceiverSlot(slot) is not null;
    }

    public bool HoldsNested(IMistType slot)
    {
        return IsExact(slot) && !(slot is CapturedValue captured && Inner.Any(capture => ReferenceEquals(capture, captured.Capture)));
    }

    public TypeParameter? ReceiverSlot(IMistType slot)
    {
        if(slot is CapturedValue marked && Owned.TryGetValue(marked.Capture, out var owned))
        {
            return owned;
        }

        if(Receiver is null or TypeReferenceExpression or ThisExpression || slot is not (CapturedValue or RefinementArgument))
        {
            return null;
        }

        return SlotReads.Holdings(Receiver.Type).SelectMany(closing => closing.Definition is (ClassType or StructType or AbstractType) and IHasTypeParameters declared
            ? declared.TypeParametersList.Where(parameter => parameter is { IsDependent: true, IsPack: false }
                && parameter.Ordinal < closing.TypeArguments.Count && ReferenceEquals(closing.TypeArguments[parameter.Ordinal], slot))
            : []).FirstOrDefault();
    }
}

/// <summary>
/// Whether a value's type fits the type it meets where they differ only in dependent slots, which
/// <see cref="ConversionClassifier.AgreesUpToProof"/> admits and leaves to be proven here
/// (runtime-dependent-values Requirements 2 and 8.4). The source's slot is read through
/// <see cref="SlotReads"/>, through the value's own holder where there is a value, and the chain is asked
/// whether it lies inside the target slot's refinement: a capture's kept refinement or a refinement
/// argument's predicate. A literal, a dependent parameter and a capture <see cref="SlotMeeting.Exact"/>
/// stand for one value and are met by equality. A pair nested in a type argument, and every pair of an
/// <see cref="SlotMeeting.Alike"/> site, is met by refinement equality, since a type argument never
/// widens. Without a value the source slot is only what its type admits; without a reading there are no
/// facts and only the same slot argument fits. A slot the target leaves <c>unknown</c> owes nothing, unless it
/// is nested or the site is alike, where it is the slot's whole domain and fits only the whole domain.
/// </summary>
internal static partial class SlotIdentity
{
    public static UnprovenSlot? Judge(FactState state, Expression value, IMistType target, FactReading? reading = null, Budget? budget = null, SlotMeeting? meeting = null)
    {
        if(Operands(value, held: false) is not { } operands)
        {
            return Judge(state, SlotReads.Written(value).Type, target, value, reading, budget, meeting);
        }

        foreach(var (operand, source) in operands.Where(operand => meeting?.Refused.Contains(operand.Value) != true))
        {
            var facts = meeting?.Continuing is { } continueFrom ? continueFrom(operand) : meeting?.Evaluated.GetValueOrDefault(operand) ?? state;
            if(facts is not null && Judge(facts, source, target, operand, reading, budget, meeting) is { } unproven)
            {
                return unproven;
            }
        }

        return null;
    }

    public static bool OwesThroughOperands(Expression? value, IMistType? target)
    {
        return Owes(value, target)
            || (value is not null && Operands(value, held: false) is { } operands
                && operands.Exists(operand => Owes(operand.Source, target, SlotReads.Written(operand.Value) is NewExpression)));
    }

    public static IEnumerable<Expression> Parts(object node)
    {
        return node switch
        {
            CoalesceExpression coalesce => [coalesce.Left, coalesce.Right],
            SwitchExpression switched => switched.Arms.Select(arm => arm.Result),
            _ => [],
        };
    }

    // A ?? or a switch holds whichever operand or arm produced it, so its slot is that value's own, met as that value would be where it
    // was evaluated (SlotMeeting.Evaluated), and the left of ?? by the value it holds when present; one already refused there owes nothing more.
    private static List<(Expression Value, IMistType Source)>? Operands(Expression value, bool held)
    {
        IEnumerable<(Expression Part, bool Held)>? parts = SlotReads.Written(value) switch
        {
            CoalesceExpression coalesce => [(coalesce.Left, true), (coalesce.Right, held)],
            SwitchExpression switched => switched.Arms.Select(arm => (arm.Result, held)),
            _ => null,
        };

        if(parts is null)
        {
            return null;
        }

        var operands = new List<(Expression Value, IMistType Source)>();

        foreach(var (part, present) in parts)
        {
            var type = SlotReads.Written(part).Type;
            operands.AddRange(Operands(part, present) ?? [(part, present && OptionalUnion.InnerType(SlotReads.Plain(type)) is { } inner ? inner : type)]);
        }

        return operands;
    }

    public static UnprovenSlot? Judge(
        FactState state, IMistType source, IMistType target, Expression? through, FactReading? reading = null, Budget? budget = null, SlotMeeting? meeting = null)
    {
        UnprovenSlot? first = null;
        var written = through is null ? null : SlotReads.Written(through);

        if(Absent(written))
        {
            return null;
        }

        (source, target, meeting) = Own(source, target, through, meeting ?? SlotMeeting.Fit);
        var held = Held(source, target);
        var fitting = new Fitting(held, written, reading, budget, meeting);

        foreach(var constituent in Constituents(target))
        {
            UnprovenSlot? unproven;

            if(Entered(held, target, constituent) is { } elements)
            {
                unproven = elements.Select(pair => Unwidened(state, pair.First, pair.Second, reading, budget, meeting)).FirstOrDefault(each => each is not null);
            }
            else if(SlotReads.Plain(constituent) is not ConstructedType closing)
            {
                continue;
            }
            else if(ConversionClassifier.IntoAbstract(held, closing, written is NewExpression) is { } into)
            {
                unproven = Abstract(ref state, into, constituent, fitting);
            }
            else if(SlotReads.Closing(held, closing.Definition) is { } reaching && reaching.TypeArguments.Count == closing.TypeArguments.Count)
            {
                unproven = Fit(ref state, reaching, closing, open: null, constituent, fitting);
            }
            else
            {
                continue;
            }

            if(unproven is null)
            {
                return null;
            }

            first ??= unproven;
        }

        return first;
    }

    private sealed record Fitting(IMistType Held, Expression? Written, FactReading? Reading, Budget? Budget, SlotMeeting Meeting);

    private static UnprovenSlot? Fit(ref FactState state, ConstructedType reaching, ConstructedType closing, ConstructedType? open, IMistType constituent, Fitting fitting)
    {
        var meeting = fitting.Meeting;

        foreach(var pair in Pairs(reaching, closing, meeting, open))
        {
            var exact = !pair.Nested && ReceiverRead(state, pair.Slot, fitting.Written, (pair.Read ?? pair.Parameter).Ordinal) is { } capture
                ? meeting with { Exact = [.. meeting.Exact, capture] }
                : meeting;
            var via = pair.Nested || (exact.Alike && !exact.IsExact(pair.Slot)) ? null : fitting.Written;
            var (proof, refinement) = Prove(ref state, pair, via, fitting.Reading, fitting.Budget, exact);

            if(proof is not Proven)
            {
                // A value the flow records no facts for has no ordering, so the chain's failing case would describe one.
                proof = SlotReads.IsStamped(pair.Parameter) ? null : proof;

                return new UnprovenSlot(
                    Spelled(state, fitting.Held), Spelled(state, constituent),
                    Shown(state, pair.Argument, pair.Parameter, via),
                    meeting.ReceiverSlot(pair.Slot) is { } own ? RefinementFindings.Display(SlotReads.Read(meeting.Receiver!, own)) : Shown(state, pair.Slot, pair.Parameter, null),
                    proof, refinement)
                {
                    Holding = Holding(pair, meeting, closing),
                };
            }
        }

        return null;
    }

    private static SlotCapture? ReceiverRead(FactState state, IMistType slot, Expression? value, int ordinal)
    {
        return slot is CapturedValue captured && SlotReads.Written(captured.Capture.Initializer) is MemberAccessExpression read
            && SlotReads.Parameter(read) is not null && value is not null
            && (SlotReads.MemberResultSlots(state, value).Contains(ordinal) || OwnSlots.Slot(value, ordinal) is not null)
            ? captured.Capture
            : null;
    }

    private static NestedHolding? Holding(Pair pair, SlotMeeting meeting, ConstructedType closing)
    {
        if(!pair.Nested || pair.Parameter.DeclaringType is not { } element)
        {
            return null;
        }

        var container = OwnedTypeArguments.IsArray(closing.Definition) ? null : TypeDisplay.Mist(closing.Definition);

        return (CallsOwn(meeting, pair.Argument), CallsOwn(meeting, pair.Slot)) switch
        {
            ({ } own, null) when WrittenRefinement(meeting, pair.Slot) is { } written => new NestedHolding(own, Returned: true, TypeDisplay.Mist(element), written, container),
            (null, { } own) when WrittenRefinement(meeting, pair.Argument) is { } written => new NestedHolding(own, Returned: false, TypeDisplay.Mist(element), written, container),
            _ => null,
        };
    }

    private static SlotCapture? CallsOwn(SlotMeeting meeting, IMistType slot)
    {
        return slot is CapturedValue captured && meeting.Values.Contains(captured.Capture) ? captured.Capture : null;
    }

    private static string? WrittenRefinement(SlotMeeting meeting, IMistType slot)
    {
        return slot switch
        {
            RefinementArgument => TypeDisplay.Mist(slot),
            CapturedValue captured when !meeting.IsExact(slot) && SlotReads.Written(captured.Capture.Initializer) is LocalReferenceExpression read => TypeDisplay.Mist(read.Type),
            _ => null,
        };
    }

    public static bool Compares(IMistType source, IMistType tested)
    {
        return SlotReads.Plain(tested) is ConstructedType closing && SlotReads.Closing(source, closing.Definition) is { } reaching
            && reaching.TypeArguments.Count == closing.TypeArguments.Count
            && Pairs(reaching, closing).Any(pair => !Same(pair.Argument, pair.Slot));
    }

    public static bool OwesThrough(Expression? receiver, IMistType? target, IMistType? declared = null, IReadOnlyList<ConstructedType>? path = null)
    {
        if(target is null)
        {
            return false;
        }

        var (_, marked, meeting) = Own(target, target, null, new SlotMeeting([], Receiver: receiver) { Declared = declared, Path = path });

        return Constituents(marked).Any(constituent => Reaches(meeting, constituent));
    }

    public static Expression? Closer(BinaryExpression operation)
    {
        return operation is { Operator: { Modifiers.IsIntrinsic: false } declared, ParameterTypes: { } types }
            ? new[] { operation.Left, operation.Right }.FirstOrDefault(operand => types.Where((type, i) => OwesThrough(operand, type, Declared(declared, i))).Any())
            : null;
    }

    public static IMistType? Declared(Method? member, int ordinal)
    {
        var declared = member?.SourceDeclaration ?? member;

        return declared is not null && ordinal < declared.ParametersList.Count ? declared.ParametersList[ordinal].Type : null;
    }

    // A value reached through a member is given its receiver's own slots only where the site meets one, so every other site reads it as before.
    private static (IMistType Source, IMistType Target, SlotMeeting Meeting) Own(IMistType source, IMistType target, Expression? through, SlotMeeting meeting)
    {
        var owned = new Dictionary<SlotCapture, TypeParameter>(ReferenceEqualityComparer.Instance);

        if(meeting is { Declared: { } written, Receiver: { } holder })
        {
            target = OwnSlots.Mark(holder, written, target, owned, meeting.Path);
        }

        if(owned.Count == 0 && !meeting.Alike)
        {
            return (source, target, meeting);
        }

        var reached = new Dictionary<SlotCapture, TypeParameter>(ReferenceEqualityComparer.Instance);

        if(through is not null && OwnSlots.Reached(through) is var (receiver, declared, path))
        {
            source = OwnSlots.Mark(receiver, declared, source, reached, path);
        }

        return owned.Count == 0 && reached.Count == 0 ? (source, target, meeting) : (source, target, meeting with { Owned = owned, Reached = reached });
    }

    private static bool Reaches(SlotMeeting meeting, IMistType type)
    {
        return SlotReads.Plain(type) is ConstructedType closing && closing.TypeArguments.Any(argument => meeting.ReceiverSlot(argument) is not null || Reaches(meeting, argument));
    }

    public static bool Owes(Expression? value, IMistType? target)
    {
        return value is not null && Owes(SlotReads.Written(value).Type, target, SlotReads.Written(value) is NewExpression);
    }

    public static bool Owes(IMistType? source, IMistType? target, bool created = false)
    {
        return source is not null && target is not null
            && Constituents(target).Any(constituent => Entered(source, target, constituent) is { } elements
                ? elements.Any(pair => Owes(pair.First, pair.Second) || Owes(pair.Second, pair.First))
                : SlotReads.Plain(constituent) is ConstructedType closing
                && (ConversionClassifier.IntoAbstract(source, closing, created) is { } into
                    ? OwesAbstract(source, closing, into)
                    : SlotReads.Closing(source, closing.Definition) is { } reaching && reaching.TypeArguments.Count == closing.TypeArguments.Count
                        && Pairs(reaching, closing).Any()));
    }

    // A tuple value enters a union's tuple element by element (ConversionClassifier.EnteredTuple), read through no value: an element of
    // a tuple value is only what its type admits. Each slot fits as a tuple literal's element does and the expected slot fits it back,
    // so no slot widens: whether a tuple value takes a wider closing is undecided (runtime-dependent-values Requirement 2.8).
    private static IEnumerable<(IMistType First, IMistType Second)>? Entered(IMistType source, IMistType target, IMistType constituent)
    {
        return SlotReads.Plain(target) is UnionType union && ConversionClassifier.Normalized(source, null) is ITupleType tuple
            && ConversionClassifier.EnteredTuple(tuple, union) is { } expected && ReferenceEquals(expected, ConversionClassifier.Normalized(constituent, null))
                ? Elements(tuple, expected)
                : null;
    }

    private static IEnumerable<(IMistType First, IMistType Second)> Elements(ITupleType tuple, ITupleType expected)
    {
        return tuple.ElementTypes.Zip(expected.ElementTypes).SelectMany(pair =>
            (ConversionClassifier.Normalized(pair.First, null), ConversionClassifier.Normalized(pair.Second, null)) is (ITupleType inner, ITupleType outer)
                ? Elements(inner, outer)
                : ConversionRelation.IsWithin(pair.First, pair.Second) ? [] : [pair]);
    }

    private static UnprovenSlot? Unwidened(FactState state, IMistType element, IMistType expected, FactReading? reading, Budget? budget, SlotMeeting? meeting)
    {
        if(Judge(state, element, expected, through: null, reading, budget, meeting) is { } unfit)
        {
            return unfit;
        }

        var back = SlotMeeting.Fit with { Values = meeting?.Values ?? SlotMeeting.Fit.Values };

        return Judge(state, expected, element, through: null, reading, budget, back) is { } wider
            ? wider with { Source = wider.Target, Target = wider.Source, Left = wider.Right, Right = wider.Left, Proof = null, Refinement = null, Holding = null }
            : null;
    }

    private static (Proof? Proof, string? Refinement) Prove(ref FactState state, Pair pair, Expression? through, FactReading? reading, Budget? budget, SlotMeeting meeting)
    {
        if(ReadsItself(pair, through) || Refused(pair.Argument, pair.Parameter) || Refused(pair.Slot, pair.Parameter)
            || (Same(pair.Argument, pair.Slot) && meeting.ReceiverSlot(pair.Slot) is null))
        {
            return (new Proven(), null);
        }

        if(reading is null)
        {
            return (null, null);
        }

        var held = pair.Nested ? meeting.HoldsNested(pair.Slot) : meeting.IsExact(pair.Slot);
        var stamped = SlotReads.IsStamped(pair.Parameter);

        if(stamped && !held && meeting.ReceiverSlot(pair.Slot) is null && !SlotReads.StandsForOneValue(pair.Slot))
        {
            var invariant = pair.Nested || meeting.Alike;
            if(SlotReads.StampedWithin(pair.Argument, pair.Slot, pair.Parameter, admitForwarded: !invariant)
                && (!invariant || SlotReads.StampedWithin(pair.Slot, pair.Argument, pair.Parameter)))
            {
                return (new Proven(), null);
            }

            if(!invariant && pair.Slot is RefinementArgument refinement)
            {
                if(through is not null)
                {
                    var stored = SlotReads.Value(ref state, reading, pair.Argument, through, pair.Read ?? pair.Parameter);
                    if(SlotReads.ProvesStamped(state, stored, refinement.Refinement))
                    {
                        return (new Proven(), null);
                    }
                }

                return (null, TypeDisplay.Mist(refinement.Refinement));
            }
        }

        if(!stamped && (pair.Nested || meeting.Alike) && Alike(ref state, pair, reading, budget, meeting) is var alike && (!held || alike is not Proven))
        {
            return (alike, null);
        }

        var read = pair.Read ?? pair.Parameter;
        var left = pair.Argument is CapturedValue { Capture.Initializer: MemberAccessExpression { Receiver: var from } } reached && meeting.Reached.TryGetValue(reached.Capture, out var reaching)
            ? reading.Own(ref state, from, reaching)
            : through is not null && OwnSlots.Slot(through, read.Ordinal) is { } member
                ? reading.Own(ref state, member.Receiver, member.Own)
                : ReadSlot(ref state, pair, through, reading, meeting, read);

        if(SlotReads.StandsForOneValue(pair.Slot) || meeting.IsExact(pair.Slot) || SlotReads.Refinement(state, pair.Slot) is not { } admitted)
        {
            var right = meeting.ReceiverSlot(pair.Slot) is { } own
                ? reading.Own(ref state, meeting.Receiver!, own)
                : SlotReads.Value(ref state, reading, pair.Slot, null, pair.Parameter);

            return (right is null ? null : left is not null ? Equal(state, left, right, budget) : Single(ref state, Admits(state, pair.Argument, pair.Parameter), right, budget), null);
        }

        var shown = Describe(Domain(pair.Parameter, pair.Slot), admitted);

        if(left is null)
        {
            return (Admits(state, pair.Argument, pair.Parameter).IsSubsetOf(admitted) ? new Proven() : null, shown);
        }

        if(left.Variables.IsEmpty)
        {
            return (left.Constant >= long.MinValue && left.Constant <= long.MaxValue && admitted.Contains((long)left.Constant) ? new Proven() : new Refuted(Alternative.Empty, false), shown);
        }

        return (Chain.Prove(state.Bag, [.. ContractReader.Intervals(admitted.Not(), left)], left.Variables.ToHashSet(), budget), shown);
    }

    private static Term? ReadSlot(ref FactState state, Pair pair, Expression? through, FactReading reading, SlotMeeting meeting, TypeParameter parameter)
    {
        if(through is not null && meeting.IsExact(pair.Slot) && SlotReads.MemberResultSlots(state, through).Contains(parameter.Ordinal))
        {
            return reading.Own(ref state, through, parameter);
        }

        return through is null && !meeting.OneValue(pair.Argument) ? null : SlotReads.Value(ref state, reading, pair.Argument, through, parameter, evaluated: meeting.Continuing is not null);
    }

    private static string Describe(IMistType domain, Admitted admitted)
    {
        var whole = SlotReads.Typed(domain);
        var (floor, ceiling) = (whole.Low ?? long.MinValue, whole.High ?? long.MaxValue);
        var parts = admitted.Intervals.Select(interval => interval.Low == interval.High
            ? string.Create(CultureInfo.InvariantCulture, $"== {interval.Low}")
            : string.Join(" and ", new[]
            {
                interval.Low > floor ? string.Create(CultureInfo.InvariantCulture, $">= {interval.Low}") : null,
                interval.High < ceiling ? string.Create(CultureInfo.InvariantCulture, $"<= {interval.High}") : null,
            }.OfType<string>())).ToList();

        return parts.All(part => part.Length > 0) && parts.Count > 0 ? $"{TypeDisplay.Mist(domain)} {string.Join(" or ", parts)}" : TypeDisplay.Mist(domain);
    }

    private static Proof Equal(FactState state, Term left, Term right, Budget? budget)
    {
        var difference = left.Subtract(right);

        if(difference.Variables.IsEmpty)
        {
            return difference.Constant.IsZero ? new Proven() : new Refuted(Alternative.Empty, false);
        }

        return Chain.Prove(state.Bag, new Fact(difference, Relation.Equal).Denial(), difference.Variables.ToHashSet(), budget);
    }

    private static Proof? Single(ref FactState state, Admitted refinement, Term value, Budget? budget)
    {
        return refinement.Intervals is [var only] && only.Low == only.High ? Equal(state, new Term(only.Low), value, budget) : null;
    }

    private static Proof? Alike(ref FactState state, Pair pair, FactReading reading, Budget? budget, SlotMeeting meeting)
    {
        var argument = pair.Argument is CapturedValue { Capture.Initializer: MemberAccessExpression { Receiver: var from } } reached && meeting.Reached.TryGetValue(reached.Capture, out var reaching)
            ? reading.Own(ref state, from, reaching)
            : meeting.OneValue(pair.Argument) && pair.Argument is not LiftedType ? SlotReads.Value(ref state, reading, pair.Argument, null, pair.Read ?? pair.Parameter) : null;
        var slot = meeting.ReceiverSlot(pair.Slot) is { } own
            ? reading.Own(ref state, meeting.Receiver!, own)
            : meeting.OneValue(pair.Slot) && pair.Slot is not LiftedType ? SlotReads.Value(ref state, reading, pair.Slot, null, pair.Parameter) : null;

        return (argument, slot) switch
        {
            ({ } left, { } right) => Equal(state, left, right, budget),
            ({ } left, null) => Single(ref state, Admits(state, pair.Slot, pair.Parameter), left, budget),
            (null, { } right) => Single(ref state, Admits(state, pair.Argument, pair.Parameter), right, budget),
            _ => Admits(state, pair.Argument, pair.Parameter) is var mine && Admits(state, pair.Slot, pair.Parameter) is var theirs
                && mine.IsSubsetOf(theirs) && theirs.IsSubsetOf(mine) ? new Proven() : null,
        };
    }

    private static Admitted Admits(FactState state, IMistType argument, TypeParameter parameter)
    {
        return SlotReads.Refinement(state, argument) ?? SlotReads.Typed(Domain(parameter, argument));
    }

    private static IMistType Domain(TypeParameter parameter, IMistType argument)
    {
        return argument switch
        {
            CapturedValue captured => captured.Domain,
            RefinementArgument refined => refined.Domain,
            UnknownValueType unknown => parameter.Domain ?? unknown.Domain,
            _ => parameter.Domain ?? argument,
        };
    }

    // A slot inferred from an argument's unknown one is a capture of that argument's own read, the same value
    // however often the argument would run if read again.
    private static bool ReadsItself(Pair pair, Expression? through)
    {
        return pair is { Argument: UnknownType or UnknownValueType, Slot: CapturedValue captured }
            && through is not null
            && SlotReads.Written(captured.Capture.Initializer) is MemberAccessExpression { Member: TypeResult { Type: TypeParameter read }, Receiver: { } receiver }
            && ReferenceEquals(read, pair.Read ?? pair.Parameter)
            && ReferenceEquals(SlotReads.Written(receiver), through);
    }

    private static bool Same(IMistType argument, IMistType slot)
    {
        return (argument, slot) switch
        {
            (CapturedValue left, CapturedValue right) => ReferenceEquals(left.Capture, right.Capture),
            (LiftedType left, LiftedType right) => SlotReads.Constant(left) is { } mine && mine == SlotReads.Constant(right),
            (RefinementArgument left, RefinementArgument right) => ConversionRelation.IsIdentity(left.Refinement, right.Refinement)
                && (left.Contract is null) == (right.Contract is null) && (left.Contract is null || ConversionRelation.IsIdentity(left.Contract, right.Contract!)),
            _ => ReferenceEquals(argument, slot),
        };
    }

    // A slot argument its parameter refuses is reported once, where its closing is written, and owes no fit.
    private static bool Refused(IMistType closing, TypeParameter parameter)
    {
        return RefinementAnalyzer.DependentFinding(parameter, closing) is not null;
    }

    private sealed record Pair(IMistType Argument, IMistType Slot, TypeParameter Parameter, TypeParameter? Read, bool Nested = false);

    private static IEnumerable<Pair> Pairs(ConstructedType source, ConstructedType target, SlotMeeting? meeting = null, ConstructedType? open = null, bool nested = false)
    {
        for(var i = 0; i < source.TypeArguments.Count && i < target.TypeArguments.Count; i++)
        {
            var argument = source.TypeArguments[i];
            var slot = target.TypeArguments[i];
            var own = meeting?.ReceiverSlot(slot) is not null;

            if((ReferenceEquals(argument, slot) && !own && (meeting is null || !Reaches(meeting, slot))) || argument is ErrorType || slot is ErrorType)
            {
                continue;
            }

            var whole = slot is UnknownType or (UnknownValueType and not RefinementArgument);
            var both = nested || meeting is { Alike: true };

            if(own || ConversionClassifier.OwesProof(argument, slot, target.Definition, i)
                || (both && whole && target.Definition is IHasTypeParameters { TypeParametersList: var declared }
                    && declared.Exists(parameter => parameter is { IsDependent: true, IsPack: false } && parameter.Ordinal == i)))
            {
                if(both || !whole)
                {
                    var ordinal = i;
                    yield return new Pair(
                        argument, slot,
                        ((IHasTypeParameters)target.Definition).TypeParametersList.First(parameter => parameter.Ordinal == ordinal),
                        OwnSlot(open, ordinal) ?? (source.Definition as IHasTypeParameters)?.TypeParametersList.Find(parameter => parameter.Ordinal == ordinal));
                }
            }
            else if(SlotReads.Plain(argument) is ConstructedType inner && SlotReads.Plain(slot) is ConstructedType outer
                && SlotReads.Closing(inner, outer.Definition) is { } reaching && reaching.TypeArguments.Count == outer.TypeArguments.Count)
            {
                foreach(var deeper in Pairs(reaching, outer, meeting, nested: true))
                {
                    yield return deeper with { Nested = true };
                }
            }
        }
    }

    // An optional fits an optional through the value it holds, so that value's slots meet the target's; absence, a void or an optional's default, holds none.
    private static IMistType Held(IMistType source, IMistType target)
    {
        return OptionalUnion.IsOptional(SlotReads.Plain(target)) ? SlotReads.Receiving(source) : source;
    }

    private static bool Absent(Expression? written)
    {
        return written is VoidLiteralExpression { Reading: VoidReading.Absence }
            || (written is DefaultExpression absent && OptionalUnion.IsOptional(SlotReads.Plain(absent.Type)));
    }

    private static IReadOnlyList<IMistType> Constituents(IMistType target)
    {
        return SlotReads.Plain(target) is UnionType union ? union.Constituents : [target];
    }

    private static string Shown(FactState state, IMistType slot, TypeParameter parameter, Expression? through)
    {
        return slot switch
        {
            CapturedValue captured => SlotReads.Known(state, captured) is { } known ? Spell(captured.Domain, known) : captured.WrittenName,
            LiftedType lifted => lifted.Name,
            ParameterValue held => held.Parameter.Name,
            UnknownType or UnknownValueType when through is not null => RefinementFindings.Display(SlotReads.Read(through, parameter)),
            UnknownValueType and not RefinementArgument => "unknown",
            _ => TypeDisplay.Mist(slot),
        };
    }

    private static IMistType Spelled(FactState state, IMistType type)
    {
        return type switch
        {
            CapturedValue captured when SlotReads.Known(state, captured) is { } known => new LiftedType(captured.Domain, Literal(captured.Domain, known)),
            ConstructedType constructed when constructed.TypeArguments.Select(argument => Spelled(state, argument)).ToList() is var arguments
                && arguments.Where((argument, i) => !ReferenceEquals(argument, constructed.TypeArguments[i])).Any()
                => new ConstructedType(constructed.Definition, arguments, constructed.Enclosing),
            _ => type,
        };
    }

    private static string Spell(IMistType domain, BigInteger known)
    {
        return DependentDomains.Spell(Literal(domain, known));
    }

    private static object Literal(IMistType domain, BigInteger known)
    {
        return SlotReads.Plain(domain).FullyQualifiedName switch
        {
            "Standard.Boolean" => !known.IsZero,
            "Standard.Char" => (char)known,
            "Standard.UInt64" => (ulong)known,
            _ => (long)known,
        };
    }
}
