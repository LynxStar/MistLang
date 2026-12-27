using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis;

internal static class RuntimeValues
{
    public static IMistType? RuntimeDomain(IMistType argument, TypeParameter? slot = null)
    {
        var domain = argument switch
        {
            CapturedValue capture => capture.Domain,
            UnknownValueType unknown => unknown.Domain,
            ParameterValue parameter => parameter.Domain,
            UnknownType when slot is { IsDependent: true, IsPack: false } => slot.Domain,
            _ => null,
        };
        return domain is null ? null : ConversionRelation.Unrefined(domain);
    }

    public static IMistType? Domain(TypeParameter slot)
    {
        return slot.Domain is null ? null : ConversionRelation.Unrefined(slot.Domain);
    }

    public static IEnumerable<TypeParameter> Parameters(Method method, TypeSubstitution closing)
    {
        return Required(method.TypeParametersList, closing);
    }

    public static IEnumerable<TypeParameter> StoredSlots(ConcreteType declaration, ConstructedType construction)
    {
        return Required(declaration.TypeParametersList, TypeSubstitution.ForReceiver(construction))
            .Where(slot => !IsLength(construction, slot));
    }

    private static IEnumerable<TypeParameter> Required(IEnumerable<TypeParameter> parameters, TypeSubstitution closing)
    {
        return parameters.Where(slot => slot.IsDependent && !slot.IsPack && RuntimeDomain(closing.Apply(slot, null), slot) is not null);
    }

    public static bool IsLength(IMistType owner, TypeParameter slot)
    {
        return slot.Ordinal == 1 && Requirement.Unrefined(owner) is ConstructedType construction && Lengths.IsIndexable(construction.Definition);
    }

    public static LiftedType? Literal(IMistType owner, TypeParameter slot)
    {
        return Requirement.Unrefined(owner) is ConstructedType construction && construction.Definition == slot.DeclaringType
            ? construction.TypeArguments.ElementAtOrDefault(slot.Ordinal) as LiftedType : null;
    }
}