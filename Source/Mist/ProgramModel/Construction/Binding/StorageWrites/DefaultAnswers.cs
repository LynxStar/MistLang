using Mist.ProgramAnalysis;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Binding.StorageWrites;

/// <summary>
/// Who answers a call that selected an abstract type's default. A default runs only where nothing fills its
/// slot, so its body answers for a call only on a receiver whose class is known. A member that class
/// qualifies by the selected closing is selected as the default and runs in its place. A call that selected
/// one of several closings is dispatched through it, so a known class settles the call only where no subclass
/// can reimplement that closing (<see cref="Reimplementable"/>).
/// </summary>
internal static class DefaultAnswers
{
    public static AbstractType? SlotOwner(Method selected)
    {
        var slot = selected.SourceDeclaration ?? selected;

        return slot is { Body: not null, Modifiers.IsStatic: false } ? slot.DeclaringType as AbstractType : null;
    }

    public static IMistType? ClassAnswering(IMistType receiverType, AbstractType slotOwner, TypeInterner interner)
    {
        return ClassAnswering(receiverType, slotOwner, interner, new HashSet<MistType>(ReferenceEqualityComparer.Instance));
    }

    public static IEnumerable<(Method Filler, TypeSubstitution Closing)> Qualified(
        IMistType answering, Method selected, IMistType? selectedClosing, TypeInterner interner)
    {
        foreach(var answer in QualifiedAnswers.Call(CloneDerivation.Empty, answering, selected, selectedClosing) ?? [])
        {
            if(answer is { Qualified: true, Member: Method { DeclaringType: { } declaring } filler }
                && Ancestry.SubstitutionTo(answering, declaring, interner) is { } closing)
            {
                yield return (filler, closing);
            }
        }
    }

    public static bool Reimplementable(IMistType answering, Method selected, IMistType? selectedClosing)
    {
        return selectedClosing is not null
            && ((answering as ConstructedType)?.Definition ?? answering) is ClassType { IsSealed: false }
            && QualifiedAnswers.At(CloneDerivation.Empty, answering, selectedClosing, selected) is not { Qualified: true };
    }

    private static IMistType? ClassAnswering(IMistType receiverType, AbstractType slotOwner, TypeInterner interner, HashSet<MistType> seen)
    {
        var receiver = Ancestry.Unwrap(receiverType);
        var constructed = receiver as ConstructedType;

        return (constructed?.Definition ?? receiver) switch
        {
            ConcreteType concrete => Ancestry.PathTo(concrete, slotOwner) is null ? null : receiver,
            Newtype { SourceType: { } source } clone when seen.Add(clone) =>
                ClassAnswering(TypeSubstitution.ForReceiver(constructed).Apply(source, interner), slotOwner, interner, seen),
            TypeParameter parameter when seen.Add(parameter) => parameter.ConstraintsList.OfType<TypeConstraint>()
                .Select(constraint => ClassAnswering(constraint.ConstraintType, slotOwner, interner, seen))
                .FirstOrDefault(answering => answering is not null),
            _ => null,
        };
    }
}