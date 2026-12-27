using Mist.Backends.CSharpTranspiler.Staged.Facts;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Staged.Data;

internal sealed class ValueClosings
{
    private readonly TypeInterner types = new();

    public ExtensionCarriers Carriers { get; } = new();

    public IMistType Canonical(IMistType type)
    {
        return Canonical(type, null);
    }

    private IMistType Canonical(IMistType type, TypeParameter? slot)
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
            var arguments = construction.TypeArguments.Select((argument, i) => Canonical(argument, parameters?.ElementAtOrDefault(i))).ToArray();
            return arguments.SequenceEqual(construction.TypeArguments) ? type
                : new ConstructedType(construction.Definition, arguments, construction.Enclosing, construction.ClrNonVectorArrayRank);
        }

        return ProgramFacts.RuntimeDomain(type, slot) is { } domain ? types.GetOrCreateUnknownValue(domain) : type;
    }

    public static IEnumerable<ClosedField> Fields(IMistType owner)
    {
        if(owner is not ConstructedType { Definition: ConcreteType declaration } construction)
        {
            yield break;
        }

        foreach(var slot in ProgramFacts.StoredSlots(declaration, construction))
        {
            var name = $"__value_{slot.Name}";
            while(declaration.FieldsList.Exists(field => field.Name == name) || declaration.MethodsList.Exists(method => method.Name == name)
                || declaration.PropertiesList.Exists(property => property.Name == name))
            {
                name += "_";
            }

            var type = ProgramFacts.Domain(slot);
            var field = new Field(name, type, OwnershipKind.Unrestricted, new MemberModifiers { Accessibility = Accessibility.Internal })
            {
                DeclaringType = declaration,
            };
            yield return new ClosedField(field, type, null, slot);
        }
    }
}