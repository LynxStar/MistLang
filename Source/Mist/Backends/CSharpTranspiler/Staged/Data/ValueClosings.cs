using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Staged.Data;

internal sealed class ValueClosings
{
    private readonly TypeInterner types = new();

    public IMistType Canonical(IMistType type)
    {
        if(type is FunctionType function)
        {
            var parameters = function.ParameterTypes.Select(Canonical).ToArray();
            var result = Canonical(function.ReturnType);
            return result == function.ReturnType && parameters.SequenceEqual(function.ParameterTypes) ? type
                : new FunctionType(parameters, result, function.IsPure, function.ClrDelegateType);
        }

        if(type is ConstructedType construction)
        {
            var parameters = (construction.Definition as MemberType)?.TypeParametersList;
            var arguments = construction.TypeArguments.Select((argument, i) =>
                argument is UnknownType && parameters?.ElementAtOrDefault(i) is { IsDependent: true, IsPack: false } slot
                    ? types.GetOrCreateUnknownValue(Domain(slot)) : Canonical(argument)).ToArray();
            return arguments.SequenceEqual(construction.TypeArguments) ? type
                : new ConstructedType(construction.Definition, arguments, construction.Enclosing, construction.ClrNonVectorArrayRank);
        }

        var domain = type switch
        {
            CapturedValue capture => capture.Domain,
            UnknownValueType unknown => unknown.Domain,
            ParameterValue parameter => parameter.Domain,
            _ => null,
        };
        return domain is null ? type : types.GetOrCreateUnknownValue(ConversionRelation.Unrefined(domain));
    }

    public static IEnumerable<TypeParameter> Parameters(Method method, TypeSubstitution closing)
    {
        return method.TypeParametersList.Where(slot => slot.IsDependent && !slot.IsPack && closing.Apply(slot, null) is UnknownValueType);
    }

    public static IMistType Domain(TypeParameter slot)
    {
        return ConversionRelation.Unrefined(slot.Domain ?? throw new UnsupportedConstructException($"value domain of {slot.Name}"));
    }

    public static IEnumerable<ClosedField> Fields(IMistType owner)
    {
        if(owner is not ConstructedType { Definition: ConcreteType declaration } construction)
        {
            yield break;
        }

        foreach(var slot in declaration.TypeParametersList)
        {
            if(slot.IsDependent && !slot.IsPack && construction.TypeArguments.ElementAtOrDefault(slot.Ordinal) is UnknownValueType)
            {
                var name = $"__value_{slot.Name}";
                while(declaration.FieldsList.Exists(field => field.Name == name) || declaration.MethodsList.Exists(method => method.Name == name)
                    || declaration.PropertiesList.Exists(property => property.Name == name))
                {
                    name += "_";
                }

                var type = Domain(slot);
                var field = new Field(name, type, OwnershipKind.Unrestricted, new MemberModifiers { Accessibility = Accessibility.Internal })
                {
                    DeclaringType = declaration,
                };
                yield return new ClosedField(field, type, null, slot);
            }
        }
    }
}