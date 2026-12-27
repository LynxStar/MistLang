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
        return Required(declaration.TypeParametersList, TypeSubstitution.ForReceiver(construction));
    }

    private static IEnumerable<TypeParameter> Required(IEnumerable<TypeParameter> parameters, TypeSubstitution closing)
    {
        return parameters.Where(slot => slot.IsDependent && !slot.IsPack && RuntimeDomain(closing.Apply(slot, null), slot) is not null);
    }

    public static (bool Length, LiftedType? Literal) Carrier(IMistType owner, TypeParameter slot)
    {
        if(Requirement.Unrefined(owner) is not ConstructedType construction)
        {
            return default;
        }

        if(slot.Ordinal == 1 && Lengths.IsIndexable(construction.Definition))
        {
            return (true, null);
        }

        var literal = construction.Definition == slot.DeclaringType ? construction.TypeArguments.ElementAtOrDefault(slot.Ordinal) as LiftedType : null;
        return (false, literal);
    }
}