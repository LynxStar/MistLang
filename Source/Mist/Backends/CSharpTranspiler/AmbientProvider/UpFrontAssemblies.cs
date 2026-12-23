using System.Collections.Immutable;
using System.Reflection;
using System.Reflection.Metadata;
using Mist.Driver;

namespace Mist.Backends.CSharpTranspiler.AmbientProvider;

/// <summary>
/// The assemblies whose members are projected with their shells rather than when a program looks them up. A member
/// waits only where waiting cannot change what it projects to: every type its assembly can reach is registered, so
/// a reference nobody supplied is still reported by a program that never names the type holding it, and no name is
/// left to the Mist declarations that are still being built. A params collection <see cref="NamedCollections"/> does
/// not hold is judged by its own members, so one of those puts every assembly back in declaration order. A type an
/// assembly only forwards does not count as reached.
/// </summary>
internal static class UpFrontAssemblies
{
    private const string CompilerServices = "System.Runtime.CompilerServices";
    private const string ParamCollectionAttribute = "ParamCollectionAttribute";

    private static readonly string[] NamedCollections =
    [
        "System.ReadOnlySpan`1<",
        "System.Span`1<",
        "System.Collections.Generic.IEnumerable`1<",
        "System.Collections.Generic.IReadOnlyCollection`1<",
        "System.Collections.Generic.IReadOnlyList`1<",
        "System.Collections.Generic.ICollection`1<",
        "System.Collections.Generic.IList`1<",
    ];

    public static IReadOnlySet<Assembly> Of(
        ImmutableArray<LoadedAssemblyInfo> assemblies, MetadataLoadContext? context, ClrMetadataRows metadata)
    {
        var registered = assemblies.Select(assembly => assembly.MetadataAssembly).ToHashSet();
        var references = new Dictionary<Assembly, HashSet<Assembly>>();
        var upFront = new HashSet<Assembly>();

        foreach(var assembly in registered)
        {
            if(context is null || metadata.Reader(assembly.ManifestModule) is not { } reader || TakesUnnamedCollection(reader))
            {
                return registered;
            }

            if(References(reader, context, registered) is { } resolved)
            {
                references[assembly] = resolved;
            }
            else
            {
                _ = upFront.Add(assembly);
            }
        }

        while(references.Where(entry => entry.Value.Overlaps(upFront)).Select(entry => entry.Key).ToList() is { Count: > 0 } reaching)
        {
            foreach(var assembly in reaching)
            {
                _ = upFront.Add(assembly);
                _ = references.Remove(assembly);
            }
        }

        return upFront;
    }

    private static HashSet<Assembly>? References(MetadataReader reader, MetadataLoadContext context, HashSet<Assembly> registered)
    {
        var named = new Dictionary<AssemblyReferenceHandle, Assembly>();
        var defining = new HashSet<Assembly>();

        try
        {
            foreach(var handle in reader.TypeReferences)
            {
                var scope = Scope(reader, handle);

                if(scope.IsNil)
                {
                    return null;
                }

                if(!named.TryGetValue(scope, out var assembly))
                {
                    assembly = context.LoadFromAssemblyName(reader.GetAssemblyReference(scope).GetAssemblyName());
                    named[scope] = assembly;
                }

                if(assembly.GetType(ClrSignatureKey.Of(reader, handle)) is not { } type || !registered.Contains(type.Assembly))
                {
                    return null;
                }

                _ = defining.Add(type.Assembly);
            }

            return defining;
        }
        catch(Exception exception) when(GenericConstraintProjector.IsMetadataFailure(exception))
        {
            return null;
        }
    }

    private static AssemblyReferenceHandle Scope(MetadataReader reader, TypeReferenceHandle handle)
    {
        var scope = reader.GetTypeReference(handle).ResolutionScope;

        return scope.Kind switch
        {
            HandleKind.TypeReference => Scope(reader, (TypeReferenceHandle)scope),
            HandleKind.AssemblyReference => (AssemblyReferenceHandle)scope,
            _ => default,
        };
    }

    private static bool TakesUnnamedCollection(MetadataReader reader)
    {
        var constructors = ParamCollectionConstructors(reader);

        if(constructors.Count == 0)
        {
            return false;
        }

        var collections = reader.CustomAttributes.Select(reader.GetCustomAttribute)
            .Where(attribute => attribute.Parent.Kind == HandleKind.Parameter && constructors.Contains(attribute.Constructor))
            .Select(attribute => (ParameterHandle)attribute.Parent)
            .ToHashSet();

        return collections.Count > 0 && reader.MethodDefinitions.Select(reader.GetMethodDefinition)
            .Any(method => method.GetParameters().Where(collections.Contains).Any(parameter => !IsNamed(reader, method, parameter)));
    }

    private static HashSet<EntityHandle> ParamCollectionConstructors(MetadataReader reader)
    {
        var constructors = new HashSet<EntityHandle>();
        var referenced = reader.TypeReferences.Where(handle => reader.GetTypeReference(handle) is var type
            && reader.StringComparer.Equals(type.Name, ParamCollectionAttribute)
            && reader.StringComparer.Equals(type.Namespace, CompilerServices)).Select(handle => (EntityHandle)handle).ToHashSet();

        if(referenced.Count > 0)
        {
            constructors.UnionWith(reader.MemberReferences.Where(handle => referenced.Contains(reader.GetMemberReference(handle).Parent))
                .Select(handle => (EntityHandle)handle));
        }

        foreach(var type in reader.TypeDefinitions.Select(reader.GetTypeDefinition))
        {
            if(reader.StringComparer.Equals(type.Name, ParamCollectionAttribute) && reader.StringComparer.Equals(type.Namespace, CompilerServices))
            {
                constructors.UnionWith(type.GetMethods().Select(handle => (EntityHandle)handle));
            }
        }

        return constructors;
    }

    private static bool IsNamed(MetadataReader reader, MethodDefinition method, ParameterHandle parameter)
    {
        var position = reader.GetParameter(parameter).SequenceNumber - 1;
        var type = method.DecodeSignature(ClrSignatureKey.Structural, null).ParameterTypes[position];

        return type.EndsWith("[]", StringComparison.Ordinal) || Array.Exists(NamedCollections, name => type.StartsWith(name, StringComparison.Ordinal));
    }
}