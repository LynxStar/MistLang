using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;

namespace Mist.Backends.CSharpTranspiler.AmbientProvider;

internal static class NativeMethodImplementations
{
    public static (Type Owner, int Token)? ClassOverride(MethodInfo method, ClrMetadataRows metadata)
    {
        try
        {
            if(method.DeclaringType is not { BaseType: not null } owner
                || metadata.Reader(owner.Module) is not { } reader
                || ClrMetadataRows.Definition(reader, owner) is not { } definition)
            {
                return null;
            }

            // CLR covariant overrides have NewSlot set. The MethodImpl row identifies the class slot they also override.
            foreach(var declaration in Declarations(reader, definition, method))
            {
                if(ClassDeclaration(owner, reader, declaration, metadata) is { } target)
                {
                    return target;
                }
            }
        }
        catch(Exception exception) when(GenericConstraintProjector.IsMetadataFailure(exception)
            || exception is InvalidOperationException or ArgumentException)
        {
            return null;
        }

        return null;
    }

    public static IReadOnlyList<(string OwnerKey, string Name)> Implemented(MethodInfo method, ClrMetadataRows metadata)
    {
        try
        {
            return method.DeclaringType is { } owner
                && metadata.Reader(owner.Module) is { } reader
                && ClrMetadataRows.Definition(reader, owner) is { } definition
                ? [.. Declarations(reader, definition, method).Select(declaration => Named(reader, declaration))]
                : [];
        }
        catch(Exception exception) when(GenericConstraintProjector.IsMetadataFailure(exception)
            || exception is InvalidOperationException or ArgumentException)
        {
            return [];
        }
    }

    private static IEnumerable<EntityHandle> Declarations(MetadataReader reader, TypeDefinitionHandle owner, MethodInfo method)
    {
        var body = MetadataTokens.EntityHandle(method.MetadataToken);

        return reader.GetTypeDefinition(owner).GetMethodImplementations()
            .Select(reader.GetMethodImplementation)
            .Where(row => row.MethodBody == body)
            .Select(row => row.MethodDeclaration);
    }

    private static (string OwnerKey, string Name) Named(MetadataReader reader, EntityHandle declaration)
    {
        if(declaration.Kind == HandleKind.MethodDefinition)
        {
            var definition = reader.GetMethodDefinition((MethodDefinitionHandle)declaration);
            return (ClrSignatureKey.Of(reader, definition.GetDeclaringType()), reader.GetString(definition.Name));
        }

        var reference = reader.GetMemberReference((MemberReferenceHandle)declaration);
        return (ClrSignatureKey.Of(reader, reference.Parent), reader.GetString(reference.Name));
    }

    private static (Type Owner, int Token)? ClassDeclaration(
        Type owner, MetadataReader reader, EntityHandle declaration, ClrMetadataRows metadata)
    {
        if(declaration.Kind == HandleKind.MethodDefinition)
        {
            var target = reader.GetMethodDefinition((MethodDefinitionHandle)declaration).GetDeclaringType();
            for(var ancestor = owner.BaseType; ancestor is not null; ancestor = ancestor.BaseType)
            {
                var definition = DefinitionOf(ancestor);
                if(definition.Module == owner.Module && definition.MetadataToken == MetadataTokens.GetToken(target))
                {
                    return (definition, MetadataTokens.GetToken(declaration));
                }
            }
        }

        if(declaration.Kind != HandleKind.MemberReference)
        {
            return null;
        }

        var reference = reader.GetMemberReference((MemberReferenceHandle)declaration);
        var parent = ClrSignatureKey.Of(reader, reference.Parent);
        for(var ancestor = owner.BaseType; ancestor is not null; ancestor = ancestor.BaseType)
        {
            var definition = DefinitionOf(ancestor);
            if(parent == ClrSignatureKey.Of(ancestor) || parent == ClrSignatureKey.Of(definition))
            {
                return MatchDeclaration(reader, reference, definition, metadata);
            }
        }

        return null;
    }

    private static (Type Owner, int Token)? MatchDeclaration(
        MetadataReader reader, MemberReference reference, Type owner, ClrMetadataRows metadata)
    {
        if(metadata.Reader(owner.Module) is not { } target
            || ClrMetadataRows.Definition(target, owner) is not { } definition)
        {
            return null;
        }

        var name = reader.GetString(reference.Name);
        var signature = reference.DecodeMethodSignature(ClrSignatureKey.Exact, genericContext: null);
        var matches = target.GetTypeDefinition(definition).GetMethods().Where(handle =>
        {
            var candidate = target.GetMethodDefinition(handle);
            return target.StringComparer.Equals(candidate.Name, name)
                && SameSignature(signature, candidate.DecodeSignature(ClrSignatureKey.Exact, genericContext: null));
        }).Take(2).ToList();

        return matches is [var match] ? (owner, MetadataTokens.GetToken(match)) : null;
    }

    private static bool SameSignature(MethodSignature<string> left, MethodSignature<string> right)
    {
        return left.Header == right.Header && left.GenericParameterCount == right.GenericParameterCount
            && left.RequiredParameterCount == right.RequiredParameterCount && left.ReturnType == right.ReturnType
            && left.ParameterTypes.SequenceEqual(right.ParameterTypes);
    }

    private static Type DefinitionOf(Type type)
    {
        return type.IsGenericType ? type.GetGenericTypeDefinition() : type;
    }
}