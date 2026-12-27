using System.Collections.Immutable;
using Mist.Backends.CSharpTranspiler.Staged.Data;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Staged.Storage;

internal static class SuppliedTypes
{
    public static CsType Closed(ConstructedType type, Func<IMistType, CsType> represent)
    {
        if(type.Definition is DeclaredType declared)
        {
            var name = declared.Name.Split('<')[0];
            var arguments = type.TypeArguments.Select(represent).Select(Representation.Stored).ToImmutableArray();
            if(type.Enclosing is { } parent && declared is { Assembly.Kind: MistAssemblyKind.Ambient } or ConcreteType { IsTargetStored: true })
            {
                return new CsNested(represent(parent), name, arguments);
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