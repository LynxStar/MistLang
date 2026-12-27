using Mist.Backends.CSharpTranspiler.Staged.Facts;
using Mist.Generated;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Staged.Data;

internal sealed class ValueClosings
{
    private readonly TypeInterner types = new();

    private readonly Dictionary<ConcreteType, Constructor> implicitConstructors = [];

    public Constructor Implicit(ConcreteType owner)
    {
        if(!implicitConstructors.TryGetValue(owner, out var constructor))
        {
            constructor = new Constructor(owner.Name, owner, [], new MemberModifiers { Accessibility = Accessibility.Public })
            {
                DeclaringType = owner,
                Body = new Block(new BlockNode()),
            };
            implicitConstructors.Add(owner, constructor);
        }

        return constructor;
    }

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
            var keyed = construction.Definition is ConcreteType { IsSupplied: false } declared
                && (declared.FieldsList.Exists(field => field.Modifiers.IsStatic)
                    || declared.PropertiesList.Exists(property => property.Modifiers.IsStatic && property.HasBackingStorage));
            var arguments = construction.TypeArguments.Select((argument, i) =>
            {
                var parameter = parameters?.ElementAtOrDefault(i);
                return keyed && argument is LiftedType && parameter is { IsDependent: true, IsPack: false }
                    ? types.GetOrCreateUnknownValue(ProgramFacts.Domain(parameter)) : Canonical(argument, parameter);
            }).ToArray();
            var enclosing = construction.Enclosing is null ? null : (ConstructedType)Canonical(construction.Enclosing);
            return enclosing == construction.Enclosing && arguments.SequenceEqual(construction.TypeArguments) ? type
                : new ConstructedType(construction.Definition, arguments, enclosing, construction.ClrNonVectorArrayRank);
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
            var name = $"__value_{slot.DeclaringType!.Name.Split('<')[0]}_{slot.Name}";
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