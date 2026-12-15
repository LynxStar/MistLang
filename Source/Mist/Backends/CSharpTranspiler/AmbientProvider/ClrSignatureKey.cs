using System.Collections.Immutable;
using System.Reflection.Metadata;

namespace Mist.Backends.CSharpTranspiler.AmbientProvider;

internal sealed class ClrSignatureKey(bool keepsModifiers) : ISignatureTypeProvider<string, object?>
{
    private static ClrSignatureKey Structural { get; } = new(false);

    public static ClrSignatureKey Exact { get; } = new(true);

    public static string Of(MetadataReader reader, EntityHandle handle)
    {
        return handle.Kind switch
        {
            HandleKind.TypeDefinition => Structural.GetTypeFromDefinition(reader, (TypeDefinitionHandle)handle, 0),
            HandleKind.TypeReference => Structural.GetTypeFromReference(reader, (TypeReferenceHandle)handle, 0),
            HandleKind.TypeSpecification => Structural.GetTypeFromSpecification(reader, null, (TypeSpecificationHandle)handle, 0),
            _ => string.Empty,
        };
    }

    public string GetArrayType(string elementType, ArrayShape shape)
    {
        return elementType + "[" + new string(',', shape.Rank - 1) + "]";
    }

    public string GetByReferenceType(string elementType)
    {
        return elementType + "&";
    }

    public string GetFunctionPointerType(MethodSignature<string> signature)
    {
        return string.Empty;
    }

    public string GetGenericInstantiation(string genericType, ImmutableArray<string> typeArguments)
    {
        return genericType + "<" + string.Join(",", typeArguments) + ">";
    }

    public string GetGenericMethodParameter(object? genericContext, int index)
    {
        return "!!" + index;
    }

    public string GetGenericTypeParameter(object? genericContext, int index)
    {
        return "!" + index;
    }

    public string GetModifiedType(string modifier, string unmodifiedType, bool isRequired)
    {
        var kind = isRequired ? "modreq" : "modopt";
        return keepsModifiers ? $"{kind}({modifier}){unmodifiedType}" : unmodifiedType;
    }

    public string GetPinnedType(string elementType)
    {
        return elementType;
    }

    public string GetPointerType(string elementType)
    {
        return elementType + "*";
    }

    public string GetPrimitiveType(PrimitiveTypeCode typeCode)
    {
        return "System." + typeCode;
    }

    public string GetSZArrayType(string elementType)
    {
        return elementType + "[]";
    }

    public string GetTypeFromDefinition(MetadataReader reader, TypeDefinitionHandle handle, byte rawTypeKind)
    {
        var definition = reader.GetTypeDefinition(handle);
        var name = reader.GetString(definition.Name);
        var declaring = definition.GetDeclaringType();

        return declaring.IsNil
            ? Qualified(reader.GetString(definition.Namespace), name)
            : GetTypeFromDefinition(reader, declaring, rawTypeKind) + "+" + name;
    }

    public string GetTypeFromReference(MetadataReader reader, TypeReferenceHandle handle, byte rawTypeKind)
    {
        var reference = reader.GetTypeReference(handle);
        var name = reader.GetString(reference.Name);

        return reference.ResolutionScope.Kind == HandleKind.TypeReference
            ? GetTypeFromReference(reader, (TypeReferenceHandle)reference.ResolutionScope, rawTypeKind) + "+" + name
            : Qualified(reader.GetString(reference.Namespace), name);
    }

    public string GetTypeFromSpecification(MetadataReader reader, object? genericContext, TypeSpecificationHandle handle, byte rawTypeKind)
    {
        return reader.GetTypeSpecification(handle).DecodeSignature(this, genericContext);
    }

    public static string Of(Type type)
    {
        if(type.IsGenericParameter)
        {
            return (type.DeclaringMethod is null ? "!" : "!!") + type.GenericParameterPosition;
        }

        if(type.HasElementType)
        {
            var element = Of(type.GetElementType()!);
            return type.IsSZArray ? element + "[]"
                : type.IsArray ? element + "[" + new string(',', type.GetArrayRank() - 1) + "]"
                : type.IsByRef ? element + "&"
                : element + "*";
        }

        if(type.IsGenericType && !type.IsGenericTypeDefinition)
        {
            return Of(type.GetGenericTypeDefinition()) + "<" + string.Join(",", type.GetGenericArguments().Select(Of)) + ">";
        }

        return type.DeclaringType is { } declaring ? Of(declaring) + "+" + type.Name : Qualified(type.Namespace, type.Name);
    }

    private static string Qualified(string? namespaceName, string name)
    {
        return string.IsNullOrEmpty(namespaceName) ? name : namespaceName + "." + name;
    }
}