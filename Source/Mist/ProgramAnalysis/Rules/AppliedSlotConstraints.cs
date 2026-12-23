using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Rules;

/// <summary>
/// A constructor constraint that takes a slot with type parameters, as <c>new(H of int)</c>, closed on what the conformer
/// fills that slot with, which <see cref="TypeSlots.Closing"/> does not bind. C# spells the slot as its bound, in one
/// public interface the filler answers, so the constraint is closed only where that spelling still names the filler's
/// constructor: not where an input is less accessible than the interface, where a type parameter promises its
/// constructor over the filler rather than the bound, or where the bound reaches a second constructor. Left open, no
/// filler satisfies it.
/// </summary>
internal static class AppliedSlotConstraints
{
    public static TypeParameterConstraint Closed(
        TypeParameterConstraint constraint, IMistType filler, IMistType closing, TypeSubstitution substitution, ConcreteType conformer, TypeInterner interner)
    {
        if(constraint is not ConstructorConstraint { ParameterTypes: var written } || !written.Any(AppliesSlot))
        {
            return constraint;
        }

        var filled = written.Select(type => AppliesSlot(type)
            ? TypeSlots.Applied(substitution.Apply(type, interner), closing, conformer) : substitution.Apply(type, interner)).ToList();
        var spelled = written.Select(type => TypeSlots.Bound(type) ?? type).ToList();
        var isAnswered = spelled.TrueForAll(IsNameable) && (filler is TypeParameter
            ? spelled.Zip(filled).All(pair => ConversionRelation.IsIdentity(pair.First, pair.Second))
            : HasOneConstructor(filler, [.. spelled.Select(type => substitution.Apply(type, interner))], filled, [.. written.Select(AppliesSlot)], interner));

        return isAnswered ? new ConstructorConstraint(filled) : constraint;
    }

    private static bool AppliesSlot(IMistType type)
    {
        return type is ConstructedType { Definition: TypeSlot };
    }

    private static bool IsNameable(IMistType spelled)
    {
        return TypeParameterOccurrences.In(spelled).Count > 0
            || Declarations.Effective(spelled) == Accessibility.Public;
    }

    private static bool HasOneConstructor(
        IMistType filler, List<IMistType> spelled, List<IMistType> filled, List<bool> applied, TypeInterner interner)
    {
        var closing = TypeSubstitution.ForReceiver(filler as ConstructedType);

        return ((filler as ConstructedType)?.Definition ?? filler) is not ConcreteType concrete || concrete.ConstructorsList.Count(isReached) <= 1;

        bool isReached(Constructor constructor)
        {
            return constructor.Modifiers is { IsStatic: false, Accessibility: Accessibility.Public }
                && constructor.ParametersList.Count == spelled.Count
                && constructor.ParametersList.Select(parameter => closing.Apply(parameter.Type, interner)).Select((input, i) => applied[i]
                    ? ConversionRelation.IsImplicit(input, spelled[i]) : ConstructorConstraintSelection.IsSameInput(input, filled[i])).All(same => same);
        }
    }
}
