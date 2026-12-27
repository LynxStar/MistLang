using System.Collections.Immutable;
using Mist.ProgramAnalysis.Facts;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Storm.Runtime;

namespace Mist.ProgramAnalysis.Rules;

/// <summary>
/// How a site meets the slots of the type it expects. By default a slot is met by refinement. A site
/// whose capture stands for one value, a call's own or a creation's own, meets it by equality (<see cref="Exact"/>),
/// and a site the other side can write through, a <c>ref</c> or <c>out</c> argument or a <c>ref</c> local,
/// by refinement equality (<see cref="Alike"/>), and by equality as well where the slot is exact. A member
/// reached through a value the binder gave no read of its own slot still stands for that value's slot
/// (runtime-dependent-values Requirement 7.6), so a slot the <see cref="Receiver"/>'s type closes it with is met by
/// equality with the read through the receiver as evaluated. A slot nested in a type argument, which never widens,
/// meets by refinement equality, and by equality as well where it is exact, unless its capture was written inside a
/// type the site states (<see cref="Inner"/>), which stands for the refinement.
/// </summary>
internal sealed record SlotMeeting(IReadOnlyCollection<SlotCapture> Exact, bool Alike = false, Expression? Receiver = null)
{
    private static readonly ImmutableHashSet<SlotCapture> NoValues = ImmutableHashSet.Create<SlotCapture>(ReferenceEqualityComparer.Instance);

    private static readonly ImmutableDictionary<SlotCapture, TypeParameter> NoneOwned = ImmutableDictionary.Create<SlotCapture, TypeParameter>(ReferenceEqualityComparer.Instance);

    private static readonly ImmutableDictionary<Expression, FactState> NoneEvaluated = ImmutableDictionary.Create<Expression, FactState>(ReferenceEqualityComparer.Instance);

    private static readonly ImmutableHashSet<Expression> NoneRefused = ImmutableHashSet.Create<Expression>(ReferenceEqualityComparer.Instance);

    public static readonly SlotMeeting Fit = new([]);

    public static readonly SlotMeeting Equal = new([], Alike: true);

    public IReadOnlyCollection<SlotCapture> Inner { get; init; } = [];

    public IReadOnlyCollection<SlotCapture> WrittenSignatureCaptures { get; init; } = [];

    public IReadOnlySet<SlotCapture> Values { get; init; } = NoValues;

    public IMistType? Declared { get; init; }

    public IReadOnlyList<ConstructedType>? Path { get; init; }

    public IReadOnlyDictionary<SlotCapture, TypeParameter> Owned { get; init; } = NoneOwned;

    public IReadOnlyDictionary<SlotCapture, TypeParameter> Reached { get; init; } = NoneOwned;

    public IReadOnlyDictionary<Expression, FactState> Evaluated { get; init; } = NoneEvaluated;

    public IReadOnlySet<Expression> Refused { get; init; } = NoneRefused;

    public SyntaxNode? TargetSite { get; init; }

    public IReadOnlyDictionary<SyntaxNode, List<TypeArgumentClosing>>? WrittenRefusals { get; init; }

    public Func<Expression, FactState?>? Continuing { get; init; }

    public FactState? AtOperand(FactState state, Expression operand)
    {
        if(Continuing is { } continueFrom)
        {
            return continueFrom(operand);
        }

        if(!Evaluated.TryGetValue(operand, out var earlier))
        {
            return state;
        }

        if(Receiver is not { } receiver || !state.Results.TryGetValue(receiver, out var current)
            || !earlier.Results.TryGetValue(receiver, out var previous) || current.Equals(previous))
        {
            return earlier;
        }

        // An operand can retain facts from its arm while the receiver's slot belongs to the later call.
        var bindings = earlier.Bindings;
        var kept = earlier.Kept;
        foreach(var capture in Exact.Where(capture => SlotReads.ReceiverRead(capture, receiver) is not null))
        {
            if(state.Bindings.Get(capture) is { } value)
            {
                bindings = bindings.Set(capture, value);
                kept = state.Kept.TryGetValue(capture, out var refinement) ? kept.SetItem(capture, refinement) : kept.Remove(capture);
            }
        }

        if(current is { Constant.IsZero: true, Variables: [var owner] } && current.Multipliers[0].IsOne)
        {
            foreach(var holder in state.Bindings.Order.OfType<MemberHolder>().Where(holder => ReferenceEquals(holder.Receiver, owner) && holder.Member is TypeParameter or AbstractSlot))
            {
                bindings = bindings.Set(holder, state.Bindings.Get(holder)!);
            }
        }

        return earlier with
        {
            Bindings = bindings,
            Kept = kept,
            Results = earlier.Results.SetItem(receiver, current),
            Bag = state.Bag.Common.Aggregate(earlier.Bag, (bag, fact) => bag.Add(fact)),
        };
    }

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

        var holdings = OwnSlots.Constraint(Receiver.Type, Path) is { } selected ? [selected] : SlotReads.Holdings(Receiver.Type);
        return holdings.SelectMany(closing => closing.Definition is (ClassType or StructType or AbstractType) and IHasTypeParameters declared
            ? declared.TypeParametersList.Where(parameter => parameter is { IsDependent: true, IsPack: false }
                && parameter.Ordinal < closing.TypeArguments.Count && ReferenceEquals(closing.TypeArguments[parameter.Ordinal], slot))
            : []).FirstOrDefault();
    }


    public MemberAccessExpression? ReadReceiverSlot(IMistType slot)
    {
        if(ReceiverSlot(slot) is not { } own)
        {
            return null;
        }

        return slot is CapturedValue { Capture.Initializer: MemberAccessExpression read } marked && Owned.ContainsKey(marked.Capture)
            ? read
            : SlotReads.Read(Receiver!, own, OwnSlots.Constraint(Receiver!.Type, Path));
    }
}