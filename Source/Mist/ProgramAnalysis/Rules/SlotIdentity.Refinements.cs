using Mist.ProgramAnalysis.Facts;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Rules;

/// <summary>
/// The slots of a parameterized refinement held inside another type, <c>N</c> of <c>Below</c> in an array of them. The
/// binder tells two of them apart only where both are literals (dependent-types Requirement 8.1), and a predicate is
/// fixed by the one value its slot was given, so any other two are proven equal here. A refinement standing alone owes
/// nothing, since the prover judges the value against its predicate. Neither do two captures written alike where an
/// enclosing body made one, since a nested body starts from no facts and could never prove them.
/// </summary>
internal static partial class SlotIdentity
{
    private readonly record struct RefinementSlot(TypeParameter Parameter, IMistType Argument, IMistType Slot);

    private static bool OwesSlots(ConstructedType source, ConstructedType target)
    {
        return Pairs(source, target).Any() || RefinementSlots(source, target).Any();
    }

    private static UnprovenSlot? UnprovenRefinement(ref FactState state, IEnumerable<RefinementSlot> slots, IMistType target, Fitting fitting)
    {
        var entry = state;

        foreach(var (parameter, argument, slot) in slots.Where(slot => !CapturedOutside(entry, slot.Argument, slot.Slot)))
        {
            var left = fitting.Reading is null ? null : SlotReads.Value(ref state, fitting.Reading, argument, null, parameter);
            var right = fitting.Reading is null ? null : SlotReads.Value(ref state, fitting.Reading, slot, null, parameter);
            var proof = left is null || right is null ? null : Equal(state, left, right, fitting.Budget);

            if(proof is not Proven)
            {
                var (held, required) = (SingleValue(left), SingleValue(right));
                var refuted = proof as Refuted;
                var values = new[] { held, required }.OfType<Value>()
                    .Concat(refuted?.FailingCase.Facts.SelectMany(fact => fact.Term.Variables) ?? []).Distinct().ToArray();
                var names = HeldNames.ForSlot(state.Bindings, values, required, []);

                return new UnprovenSlot(
                    Spelled(state, fitting.Held), Spelled(state, target), Spelling(held, Shown(state, argument, parameter, null), names),
                    Spelling(required, Shown(state, slot, parameter, null), names), refuted is not null && names.Count > 0 ? refuted with { Names = names } : proof);
            }
        }

        return null;
    }

    private static bool CapturedOutside(FactState state, IMistType argument, IMistType slot)
    {
        return argument is CapturedValue left && slot is CapturedValue right && left.WrittenName == right.WrittenName
            && (state.Bindings.Get(left.Capture) is null || state.Bindings.Get(right.Capture) is null);
    }

    private static IEnumerable<RefinementSlot> StructuralSlots(IMistType source, IMistType target)
    {
        return ConversionClassifier.Normalized(source, null) is ITupleType or FunctionType or UnionType ? RefinementSlots(source, target) : [];
    }

    private static IEnumerable<RefinementSlot> RefinementSlots(IMistType source, IMistType target)
    {
        return ReferenceEquals(source, target) ? [] : (ConversionClassifier.Normalized(source, null), ConversionClassifier.Normalized(target, null)) switch
        {
            (RefinedType first, RefinedType second) => first.SlotsApartFrom(second)
                .Where(apart => apart is not { Argument: LiftedType, Slot: LiftedType })
                .Select(apart => new RefinementSlot(apart.Parameter, apart.Argument, apart.Slot)),
            (ConstructedType first, ConstructedType second) when ConversionRelation.IsIdentity(first.Definition, second.Definition) =>
                RefinementSlots(first.TypeArguments, second.TypeArguments),
            (ITupleType first, ITupleType second) => RefinementSlots(first.ElementTypes, second.ElementTypes),
            (FunctionType first, FunctionType second) =>
                RefinementSlots([first.ReturnType, .. first.ParameterTypes], [second.ReturnType, .. second.ParameterTypes]),
            (UnionType first, UnionType second) => first.Constituents.SelectMany(constituent => Closest(constituent, second)),
            (var held, UnionType union) => Closest(held, union),
            _ => [],
        };
    }

    private static IEnumerable<RefinementSlot> RefinementSlots(IReadOnlyList<IMistType> source, IReadOnlyList<IMistType> target)
    {
        return source.Zip(target).SelectMany(pair => RefinementSlots(pair.First, pair.Second));
    }

    private static IReadOnlyList<RefinementSlot> Closest(IMistType held, UnionType union)
    {
        return union.Constituents.Where(constituent => constituent.Name == held.Name && !DistinctDeclarations.Among(held, constituent))
            .Select(constituent => RefinementSlots(held, constituent).ToList()).MinBy(slots => slots.Count) ?? [];
    }
}