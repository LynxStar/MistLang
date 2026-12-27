using System.Collections.Immutable;
using Mist.Backends.CSharpTranspiler.Staged.Facts;
using Mist.Generated;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Staged.Data;

internal sealed class ValueClosings(ImmutableHashSet<AbstractType>? forwarded = null)
{
    private readonly TypeInterner types = new();

    private readonly Dictionary<ConcreteType, Constructor> implicitConstructors = [];

    private readonly Dictionary<IMistType, ClosedField> exceptions = [];

    public Field ExceptionSlot(IMistType key, IMistType type)
    {
        if(!exceptions.TryGetValue(key, out var storage))
        {
            var field = new Field("OriginalException", type, OwnershipKind.Unrestricted, new MemberModifiers { Accessibility = Accessibility.Internal })
            {
                DeclaringType = (MemberType)key,
            };
            storage = new ClosedField(field, type, null);
            exceptions.Add(key, storage);
        }

        return storage.Declaration;
    }

    public MemberTable WithAssociations(MemberTable table)
    {
        return exceptions.TryGetValue(table.Owner, out var field) ? table with { Fields = table.Fields.Add(field) } : table;
    }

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
        if(type is UnionType union)
        {
            var parts = union.Constituents.Select(Canonical).ToArray();
            if(parts.SequenceEqual(union.Constituents))
            {
                return type;
            }

            var result = types.GetOrCreateUnionType(parts);
            return result is UnionType closed && closed.Constituents.Count == parts.Length ? result
                : throw new UnsupportedConstructException("union alternatives sharing a value closing");
        }

        if(type is ITupleType tuple)
        {
            var parts = tuple.ElementTypes.Select(Canonical).ToArray();
            if(parts.SequenceEqual(tuple.ElementTypes))
            {
                return type;
            }

            var result = types.GetOrCreateTupleType(parts);
            return tuple is NamedTupleType named ? new NamedTupleType(result, named.ElementNames) : result;
        }

        if(type is QualifiedType qualified)
        {
            var referent = Canonical(qualified.ReferentType);
            return referent == qualified.ReferentType ? type : types.GetOrCreateQualifiedType(referent, qualified.Ownership);
        }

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
            var keyed = (construction.Definition is AbstractType contract && forwarded?.Contains(contract) == true)
                || (construction.Definition is ConcreteType { IsSupplied: false } declared
                && (declared is ClassType || declared.FieldsList.Exists(field => field.Modifiers.IsStatic)
                    || declared.PropertiesList.Exists(property => property.Modifiers.IsStatic && property.HasBackingStorage)));
            var arguments = construction.TypeArguments.Select((argument, i) =>
            {
                var parameter = parameters?.ElementAtOrDefault(i);
                return keyed && parameter is { IsDependent: true, IsPack: false }
                    && (argument is LiftedType || ProgramFacts.RuntimeDomain(argument, parameter) is not null)
                    ? types.GetOrCreateUnknownValue(ProgramFacts.Domain(parameter)) : Canonical(argument, parameter);
            }).ToArray();
            var enclosing = construction.Enclosing is { } outer ? (ConstructedType)Canonical(outer) : null;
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
            if(slot.DeclaringType is not { } declaring)
            {
                continue;
            }

            var name = $"__value_{declaring.Name.Split('<')[0]}_{slot.Name}";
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