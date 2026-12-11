using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Binding;

/// <summary>
/// A dependent parameter read through a value, <c>ring.Capacity</c>: the value the receiver's type was
/// closed with, met through the closing of the slot's declaring type that the receiver reaches with its
/// own arguments applied along the lookup's path. The read is typed by the domain written after the slot's
/// colon whatever the closing holds and whatever <c>where</c> the slot declares, so <c>a.Length</c> is a
/// <c>ZeroOrPositiveInt</c> and <c>ring.Capacity</c> an <c>int</c> where a type belongs; what the read holds,
/// the <c>where</c> included, is known through the receiver's type, which Stage 5 reads
/// (runtime-dependent-values Requirement 7). Every read has an answer: a value held as an abstract's
/// closing holds exactly one of its object's closings of that abstract (Requirement 11.2).
/// </summary>
internal static class InstanceSlotRead
{
    public static TypeParameter? Parameter(LookupResult found)
    {
        return found is TypeResult { Type: TypeParameter { IsDependent: true, IsPack: false } slot } ? slot : null;
    }

    public static IMistType? TypeOf(TypeParameter slot, ConstructedType? closing)
    {
        if(closing is null || slot.Ordinal >= closing.TypeArguments.Count)
        {
            return null;
        }

        var argument = closing.TypeArguments[slot.Ordinal];
        return argument is ErrorType ? argument : slot.Domain ?? argument;
    }

    public static IMistType? Contract(TypeParameter slot)
    {
        return slot switch
        {
            { Domain: { } domain, RefinementNode: { } predicateNode, Refinement: { } predicate } => new RefinedType(domain, predicateNode) { Predicate = predicate },
            { Domain: { } domain } => domain,
            _ => null,
        };
    }

    public static TypeResult ThroughReceiver(TypeResult found, ConstructedType? receiver, TypeInterner interner)
    {
        return receiver is { Definition: AbstractType definition }
            && found is { Type: TypeParameter slot, BaseConstructions.Count: > 0 }
            && TypeSubstitution.ForPath(null, found.BaseConstructions, interner).Apply(slot, interner) is TypeParameter { IsDependent: true } own
            && ReferenceEquals(own.DeclaringType, definition)
                ? new TypeResult(own)
                : found;
    }

    public static ConstructedType? Closing(TypeResult found, ConstructedType? receiver, TypeInterner? interner)
    {
        if(found.Type is not TypeParameter { DeclaringType: IHasTypeParameters declaring and MistType definition })
        {
            return null;
        }

        return TypeSubstitution
            .ForPath(receiver, found.BaseConstructions, interner)
            .Apply(new ConstructedType(definition, declaring.TypeParametersList), interner) as ConstructedType;
    }
}