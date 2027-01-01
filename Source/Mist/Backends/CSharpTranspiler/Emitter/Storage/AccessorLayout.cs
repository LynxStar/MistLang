using System.Collections.Immutable;
using Mist.Backends.CSharpTranspiler.Emitter.Data;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter.Storage;

internal sealed record AccessorLayout(string Name, Accessibility Access, Accessibility? Get, Accessibility? Set, bool Init)
{
    public bool WriteOnly { get; init; }

    public bool ReadonlyGetter { get; init; }

    public bool HasSetter { get; init; }

    public bool Automatic { get; init; }

    public string? Storage { get; init; }

    public string? IndexerName { get; init; }

    public bool Indexed { get; init; }

    public CsSignature? Setter { get; init; }

    public MethodKey? SetterKey { get; init; }

    public bool SetterHelper { get; init; }

    public string WriteName => Automatic && Storage is not null && (Init || Access is Accessibility.Private or Accessibility.Protected
        || Set is Accessibility.Private or Accessibility.Protected) ? Storage : Name;

    public ImmutableArray<CsAttribute> Attributes { get; init; } = [];

    public static ImmutableDictionary<object, AccessorLayout> Choose(ClosedType type,
        IReadOnlyDictionary<MethodKey, CsSignature> signatures, Func<IMistType, CsType> represent, IReadOnlySet<MethodKey> outsideConstructors)
    {
        if(type.Declaration is not MemberType declaration || type.Companion || (type.IsView && !type.InstantiatedView))
        {
            return ImmutableDictionary<object, AccessorLayout>.Empty;
        }

        var members = type.Table.Methods.Concat(type.Members.Select(member => member.Signature.Key))
            .Concat(type.Bodyless.Select(item => item.Signature.Key))
            .Where(key => !key.Qualified && key.Retained.IsEmpty && key.Declaration is MemberBody { DeclaringBlock: null } body
                && (!body.External || signatures.GetValueOrDefault(key) is { External: false }))
            .Distinct().ToArray();
        var setters = members.Where(key => key.Declaration is MemberBody { SetterFor: not null } && signatures.ContainsKey(key))
            .ToDictionary(key => ((MemberBody)key.Declaration).SetterFor!);
        var result = ImmutableDictionary.CreateBuilder<object, AccessorLayout>();
        var fields = type.Fields.ToLookup(field => (field.Declaration.DeclaringType, field.Declaration.Name));
        var taken = type.Fields.Select(field => field.Declaration.Name).Concat(declaration.PropertiesList.Select(property => property.Name))
            .Concat(declaration.MethodsList.Select(method => method.Name)).Concat(declaration.NestedTypes.Select(child => child.Name))
            .Append(declaration.Name).ToHashSet(StringComparer.Ordinal);
        var indexName = "Item";
        while(taken.Contains(indexName))
        {
            indexName = "_" + indexName;
        }

        var indices = new List<ImmutableArray<CsType>>();
        foreach(var key in members)
        {
            var body = (MemberBody)key.Declaration;
            var member = body.SetterFor ?? body.Origin;
            if(member is not (Property or Indexer))
            {
                continue;
            }

            var property = member as Property;
            var indexer = member as Indexer;
            var writeOnly = property is { Getter: null } || indexer is { Getter: null };
            if(writeOnly != (body.SetterFor is not null))
            {
                continue;
            }

            var getter = writeOnly ? null : signatures.GetValueOrDefault(key);
            var setterKey = setters.GetValueOrDefault(member);
            var setter = setterKey is null ? null : signatures[setterKey];
            var automatic = declaration is ConcreteType && property is { IsSupplied: false, Getter: null or { IsAuto: true }, Setter: null or { IsAuto: true } }
                && !MemberBody.ReplacesStorage(property, type.Type);
            if((!automatic && (getter ?? setter) is null) || getter is { Async: true } || setter is { Async: true })
            {
                continue;
            }

            if(indexer is not null)
            {
                var parameters = getter?.Parameters ?? setter!.Parameters.RemoveAt(setter.Parameters.Length - 1);
                if(indexer.ParametersList.Any(parameter => parameter.Modifier.IsRef)
                    || parameters.Length != indexer.ParametersList.Count
                    || indices.Any(prior => Representation.SameParameters(prior, parameters)))
                {
                    continue;
                }

                indices.Add(parameters);
            }
            else if(body.Modifiers.IsStatic && ValueClosings.Fields(type.Type).Any())
            {
                continue;
            }

            var field = property is null ? null : fields[(property.DeclaringType, property.Name)].FirstOrDefault();
            if(field is null && (getter ?? setter) is null)
            {
                continue;
            }

            var visibility = field is null ? (getter ?? setter)!.Access
                : DeclarationAccess.Limit(DeclarationAccess.Member(type.Type, body.Modifiers.Accessibility), type.Type, [field.Type]);
            var get = property?.Getter ?? indexer?.Getter;
            var set = property?.Setter ?? indexer?.Setter;
            var init = !body.Modifiers.IsStatic && (set?.IsInit == true || body.Modifiers.IsReadonly || TypeLayout.ReadonlyType(declaration));
            Accessibility? modifier(PropertyAccessor? accessor)
            {
                if(accessor is null || accessor.Accessibility == Accessibility.Public)
                {
                    return null;
                }

                var limit = DeclarationAccess.Member(type.Type, accessor.Accessibility);
                return limit == visibility ? null : limit;
            }

            result[member] = new AccessorLayout(property?.Name ?? indexName, visibility, modifier(get), modifier(set), init)
            {
                WriteOnly = writeOnly,
                ReadonlyGetter = getter?.Readonly == true || (automatic && !body.Modifiers.IsStatic && declaration is StructType && !TypeLayout.ReadonlyType(declaration)),
                HasSetter = set is not null,
                Automatic = automatic,
                Storage = field is null ? null : BackingName(property!, type.Type),
                Indexed = indexer is not null,
                IndexerName = indexer is not null && indexName != "Item" ? indexName : null,
                Setter = setter,
                SetterKey = setterKey,
                SetterHelper = init && !automatic && setterKey is not null && outsideConstructors.Contains(setterKey),
                Attributes = CsAttribute.Project(property?.DeclaredAttributesList ?? indexer!.DeclaredAttributesList, represent),
            };
        }

        return result.ToImmutable();
    }

    public static string BackingName(Property property, IMistType closing)
    {
        if(!property.HasBackingStorage || property.DeclaringType is not ConcreteType owner
            || (property is
            {
                Getter.IsAuto: true, Setter: { IsAuto: true, IsInit: false, Accessibility: Accessibility.Public },
                Modifiers: { IsReadonly: false, Accessibility: Accessibility.Public }
            } && owner is ClassType && !MemberBody.ReplacesStorage(property, closing)))
        {
            return property.Name;
        }

        return StorageName(owner, "__storage_" + property.Name);
    }

    public static string StorageName(ConcreteType owner, string name)
    {
        while(owner.FieldsList.Any(field => field.Name == name) || owner.PropertiesList.Any(other => other.Name == name)
            || owner.MethodsList.Any(method => method.Name == name) || owner.NestedTypes.Any(child => child.Name == name))
        {
            name = "_" + name;
        }

        return name;
    }
}