using Mist.Backends.CSharpTranspiler.Staged.Data;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Staged.Facts.Provisional;

internal static class RuntimeValues
{
    public static IMistType? RuntimeDomain(IMistType type)
    {
        var domain = type switch
        {
            CapturedValue capture => capture.Domain,
            UnknownValueType unknown => unknown.Domain,
            ParameterValue parameter => parameter.Domain,
            _ => null,
        };
        return domain is null ? null : ConversionRelation.Unrefined(domain);
    }

    public static bool NeedsDomain(IMistType argument, TypeParameter? slot)
    {
        return argument is UnknownType && slot is { IsDependent: true, IsPack: false };
    }

    public static IEnumerable<TypeParameter> Parameters(Method method, TypeSubstitution closing)
    {
        return method.TypeParametersList.Where(slot => slot.IsDependent && !slot.IsPack && closing.Apply(slot, null) is UnknownValueType);
    }

    public static IMistType Domain(TypeParameter slot)
    {
        return ConversionRelation.Unrefined(slot.Domain ?? throw new UnsupportedConstructException($"value domain of {slot.Name}"));
    }

    public static IEnumerable<TypeParameter> StoredSlots(ConcreteType declaration, ConstructedType construction)
    {
        return declaration.TypeParametersList.Where(slot => slot.IsDependent && !slot.IsPack
            && construction.TypeArguments.ElementAtOrDefault(slot.Ordinal) is UnknownValueType);
    }

    public static int? CarrierIndex(InvocationExpression call, Expression receiver)
    {
        for(var i = 0; i < call.Arguments.Count; i++)
        {
            var argument = call.Arguments[i];
            if(ReferenceEquals(argument, receiver) || (argument is ImplicitConversionExpression conversion && ReferenceEquals(conversion.Operand, receiver)))
            {
                return i;
            }
        }

        return null;
    }

    public static bool IsLength(IMistType owner, TypeParameter slot)
    {
        return (TypeClasses.ArrayElement(owner) ?? TypeClasses.SpanElement(owner)) is not null && slot.Ordinal == 1;
    }

    public static LiftedType? Literal(IMistType owner, TypeParameter slot)
    {
        return owner is ConstructedType construction && construction.Definition == slot.DeclaringType
            ? construction.TypeArguments[slot.Ordinal] as LiftedType : null;
    }
}