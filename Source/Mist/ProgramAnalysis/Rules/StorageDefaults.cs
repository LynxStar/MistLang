using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;
using Storm.Runtime;

namespace Mist.ProgramAnalysis.Rules;

/// <summary>
/// Construction uses the slot initializer or type default, independently of the owner's default block.
/// </summary>
internal static class StorageDefaults
{
    public static bool HasConstructorDefault(InstanceStorage slot)
    {
        return slot.TypeIsFailed || slot.Initializer is not null
            || (Defaultability.HasDefault(Requirement.Unrefined(slot.Type)) && RefinedZero.IsAdmitted(slot.Type));
    }

    public static bool Fills(RefinedType type)
    {
        return Defaultability.HasDefault(Requirement.Unrefined(type)) && RefinedZero.IsAdmitted(type);
    }

    public static bool ZeroRefused(ConcreteType owner, InstanceStorage slot)
    {
        return !slot.TypeIsFailed && Defaultability.StartsFromZero(owner, slot) && !RefinedZero.IsAdmitted(slot.Type);
    }

    public static IEnumerable<(object Member, IMistType Type, SyntaxNode? Node)> StaticWithoutRefinementValue(ConcreteType owner)
    {
        foreach(var field in owner.FieldsList)
        {
            if(field is { Modifiers: { IsStatic: true, IsIntrinsic: false }, Initializer: null }
                && RefinementClosings.StorageNeedsValue(field.Type))
            {
                yield return (field, field.Type, field.DeclarationNode);
            }
        }

        foreach(var property in owner.PropertiesList)
        {
            if(property is { Modifiers: { IsStatic: true, IsIntrinsic: false }, HasBackingStorage: true, Initializer: null }
                && RefinementClosings.StorageNeedsValue(property.Type))
            {
                yield return (property, property.Type, property.DeclarationNode);
            }
        }
    }
}