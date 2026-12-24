using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    internal static bool Compared(IMistType tested)
    {
        return Compared(tested, patternSubject);
    }

    internal static bool Compared(IMistType tested, IMistType? subject)
    {
        var shared = SharesUnionEntry(subject, tested);
        return (NeedsClosingComparison(tested, shared) || WitnessAsked(tested))
            && (shared || !SlotSensitivity.AdmitsOnly(subject, tested) || CrossedBack(subject, tested));
    }

    private static bool SharesUnionEntry(IMistType? subject, IMistType tested)
    {
        var closing = Unaliased(TypeNameEmitter.Closed(tested));
        return closing is ConstructedType or ITupleType
            && subject is not null && Unaliased(TypeNameEmitter.Closed(subject)) is UnionType union
            && !OptionalUnion.IsOptional(union) && UnionStorage.Shared(union, closing);
    }

    private static bool NeedsClosingComparison(IMistType tested, bool checksTupleSlots)
    {
        return RuntimeSlots(tested).Count > 0 || UnknownClosings.Of(tested) is not null || AbstractClosingEmitter.Closing(tested) is not null
            || (SlotBases.Answered(tested) is { } based && SlotBases.Counts(based))
            || (checksTupleSlots && Unaliased(TypeNameEmitter.Closed(tested)) is ITupleType tuple
                && TypeNameEmitter.Expand(tuple.ElementTypes).Any(element => NeedsClosingComparison(element, checksTupleSlots)));
    }

    private static bool CrossedBack(IMistType? subject, IMistType tested)
    {
        return subject is UnionType union && OptionalUnion.ContainsVoid(union) && RunTimeClosings.Qualifies(tested);
    }

    internal static List<(TypeParameter Slot, IMistType Argument)> RuntimeSlots(IMistType tested)
    {
        var slots = new List<(TypeParameter, IMistType)>();

        if(SlotBases.Answered(tested) is { } based)
        {
            if(based.Definition is AbstractType)
            {
                return slots;
            }

            slots.AddRange(SlotBases.Getters((MemberType)based.Definition)
                .Where(slot => TypeNameEmitter.Closed(based.TypeArguments[slot.Ordinal]) is TypeParameter)
                .Select(slot => (slot, based.TypeArguments[slot.Ordinal])));
            return slots;
        }

        if(Unaliased(TypeNameEmitter.Closed(tested)) is ConstructedType sized && LengthErasure.IsLengthIndexed(sized))
        {
            if(LengthErasure.RuntimeLength(sized) is { } length)
            {
                slots.Add(length);
            }

            return slots;
        }

        if(SlotRoutes.Closing(Unaliased(TypeNameEmitter.Closed(tested))) is not { } constructed || AbstractClosingEmitter.Closing(constructed) is not null)
        {
            return slots;
        }

        foreach(var slot in SlotRoutes.ValueRouted(constructed.Definition))
        {
            if(SlotRoutes.Argument(constructed, slot) is { } argument && (argument is CapturedValue or TypeParameter || SlotPredicates.Refines(slot, argument)))
            {
                slots.Add((slot, argument));
            }
        }

        return slots;
    }

    private static List<string> RuntimeComparisons(IMistType tested, string bound, DiagnosticBag diagnostics)
    {
        return ClosingComparisons(tested, bound, diagnostics, SharesUnionEntry(patternSubject, tested));
    }

    internal static List<string> SharedEntryComparisons(IMistType constituent, string payload)
    {
        var tests = ClosingComparisons(constituent, payload, EmissionDiagnostics.Ambient, checksTupleSlots: true);
        var shape = ErasedShape.Members(constituent);
        if(shape.Count > 0)
        {
            tests.Insert(0, $"{payload} is {ErasedShape.Clause(shape)}");
        }
        else if(tests.Count > 0 && !TypeNameEmitter.IsValueKind(constituent))
        {
            tests.Insert(0, $"{payload} is not null");
        }

        return tests;
    }

    private static List<string> ClosingComparisons(IMistType tested, string bound, DiagnosticBag diagnostics, bool checksTupleSlots)
    {
        using var leaving = SlotReach.OfTested(tested);
        var comparisons = new List<string>();
        var based = SlotBases.Answered(tested);

        if(checksTupleSlots && Unaliased(TypeNameEmitter.Closed(tested)) is ITupleType tuple)
        {
            var elements = TypeNameEmitter.Expand(tuple.ElementTypes);

            for(var i = 0; i < elements.Count; i++)
            {
                var element = elements[i];
                var read = $"{bound}.{ValueTupleNesting.Path(i)}";
                var nested = ClosingComparisons(element, read, diagnostics, checksTupleSlots);
                if(nested.Count > 0 && !TypeNameEmitter.IsValueKind(TypeNameEmitter.Closed(element)))
                {
                    comparisons.Add($"{read} is not null");
                }

                comparisons.AddRange(nested);
            }

            return comparisons;
        }

        var unknown = UnknownClosings.Of(tested);
        if(unknown is not null)
        {
            comparisons.Add(UnknownClosings.Test(unknown, checksTupleSlots ? $"(object){bound}" : bound));
            bound = $"(({TypeNameEmitter.Dynamic}){bound})";
            comparisons.AddRange(ErasedShape.LiteralSlots(unknown).Select(slot => $"{bound}.{slot.Member} == {slot.Literal}"));
        }

        foreach(var (slot, argument) in RuntimeSlots(tested))
        {
            var member = based is not null ? SlotBases.Getter(slot) : LengthErasure.IsLengthSlot(slot) ? "Length" : SlotRoutes.Hidden(slot);
            var read = $"{bound}.{member}";

            if(!SlotPredicates.Refines(slot, argument))
            {
                comparisons.Add($"{read} == {SlotValue(argument, diagnostics)}");
            }
            else if(SlotPredicates.Condition(read, slot, argument) is { } condition)
            {
                comparisons.Add(condition);
            }
        }

        if(AbstractClosingEmitter.Closing(tested) is { } held)
        {
            comparisons.Add(AbstractClosingEmitter.Test(held, bound, diagnostics));
        }

        comparisons.AddRange(WitnessComparisons(tested, bound, diagnostics));

        if(based is not null && SlotBases.Counts(based))
        {
            comparisons.Add(SlotBaseEmitter.Counted(based, bound, argument => SlotValue(argument, diagnostics)));
        }

        // A comparison read through dynamic is dynamic itself, and C# proves no pattern variable assigned across one.
        return unknown is null ? comparisons : [comparisons[0], .. comparisons.Skip(1).Select(comparison => $"(bool)({comparison})")];
    }
}