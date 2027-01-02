using System.Collections.Immutable;
using Mist.Backends.CSharpTranspiler.Emitter.Data;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter.Storage;

internal static class SuppliedTypes
{
    public static bool NeedsExchangeBridge(MethodKey key)
    {
        if(key is not { Owner.FullyQualifiedName: "System.Threading.Interlocked", Declaration.Name: "Exchange" or "CompareExchange", Arguments: [var type] })
        {
            return false;
        }

        return (TypeClasses.Payload(type) is not null && Representation.Holds(type) == Held.ByValue)
            || (type is EnumType { Assembly.HasMistSource: true } enumeration && !TypeLayout.Native(Facts.EnumFacts.Definition(enumeration)))
            || (key.Declaration.ParametersList.Count == 3 && type.FullyQualifiedName == "System.Object");
    }

    public static bool ArrayCursor(IMistType type)
    {
        return type is ConstructedType { Definition.Name: "Enumerator", Enclosing: { } owner } && TypeClasses.ArrayElement(owner) is not null;
    }

    public static CsNested? Nested(IMistType type, Func<IMistType, CsType> represent)
    {
        return type is DeclaredType { Assembly.Kind: MistAssemblyKind.Ambient, DeclaringType: { } outer } declared
            and (EnumType or MemberType { TypeParametersList.Count: 0 })
            ? new CsNested(represent(outer), declared.Name, [])
            : null;
    }

    public static CsType Closed(ConstructedType type, Func<IMistType, CsType> represent)
    {
        if(type.Definition is DeclaredType declared)
        {
            var name = declared.Name.Split('<')[0];
            var arguments = type.TypeArguments.Select(represent).Select(Representation.Stored).ToImmutableArray();
            if(type.Enclosing is { } parent && declared is MemberType { IsSupplied: true } or { Assembly.Kind: MistAssemblyKind.Ambient })
            {
                var owner = represent(parent);
                if(owner is CsArray array && ArrayCursor(type))
                {
                    owner = new CsConstructed(new CsNamed("System", "ReadOnlySpan"), [array.Element]);
                }

                return new CsNested(owner, name, arguments);
            }

            if(ClrSpelling.MetadataName(declared) is { } metadata)
            {
                var separator = metadata.LastIndexOf('.');
                return new CsConstructed(new CsNamed(metadata[..separator], metadata[(separator + 1)..].Split('`')[0]), arguments);
            }

            if(declared is MemberType { Assembly.Kind: MistAssemblyKind.Ambient, DeclaringType: null })
            {
                return new CsConstructed(new CsNamed(declared.NamespaceName, name), arguments);
            }
        }

        throw new UnsupportedConstructException($"representation of {type.FullyQualifiedName}");
    }
}