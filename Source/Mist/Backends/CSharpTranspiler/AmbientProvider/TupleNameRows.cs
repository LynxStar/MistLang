using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;

namespace Mist.Backends.CSharpTranspiler.AmbientProvider;

/// <summary>
/// The tuple names C# records in custom attributes on InterfaceImpl and GenericParamConstraint rows, which
/// reflection does not surface, read from the defining assembly's own metadata. Reflection keeps no link from
/// an interface or constraint back to its row, so a row is matched by its signature; an unreadable file, a
/// signature two rows share, or a name count that disagrees leaves the tuple structural.
/// </summary>
internal sealed class TupleNameRows(ClrMetadataRows metadata)
{
    private const string AttributeNamespace = "System.Runtime.CompilerServices";
    private const string AttributeName = "TupleElementNamesAttribute";

    public TupleNameRows() : this(new ClrMetadataRows())
    {
    }

    public TupleElementNames? OfInterface(Type implementer, Type iface)
    {
        return Match(implementer, iface, reader => ClrMetadataRows.Definition(reader, implementer) is { } definition
            ? reader.GetTypeDefinition(definition).GetInterfaceImplementations()
                .Select(reader.GetInterfaceImplementation)
                .Select(row => (row.Interface, row.GetCustomAttributes()))
            : []);
    }

    public TupleElementNames? OfConstraint(Type parameter, Type constraint)
    {
        return Match(parameter, constraint, reader => Parameters(reader, parameter) is { } parameters
            && parameter.GenericParameterPosition < parameters.Count
            ? reader.GetGenericParameter(parameters[parameter.GenericParameterPosition]).GetConstraints()
                .Select(reader.GetGenericParameterConstraint)
                .Select(row => (row.Type, row.GetCustomAttributes()))
            : []);
    }

    internal static string?[]? Matching(
        string key, IEnumerable<(string Key, string?[]? Names)> rows)
    {
        var matches = rows.Where(row => row.Key == key).Take(2).ToList();
        return matches.Count == 1 ? matches[0].Names : null;
    }

    internal static string Key(Type type)
    {
        return ClrSignatureKey.Of(type);
    }

    internal static string?[]? Names(BlobReader value)
    {
        try
        {
            if(value.Length < 2 || value.ReadUInt16() != 1)
            {
                return null;
            }

            var count = value.ReadInt32();
            if(count < 0 || count > value.RemainingBytes)
            {
                return null;
            }

            var names = new string?[count];
            for(var i = 0; i < count; i++)
            {
                names[i] = value.ReadSerializedString();
            }

            return names;
        }
        catch(BadImageFormatException)
        {
            return null;
        }
    }

    private TupleElementNames? Match(
        Type owner, Type target, Func<MetadataReader, IEnumerable<(EntityHandle Type, CustomAttributeHandleCollection Attributes)>> rows)
    {
        try
        {
            if(ClrValueTuple.NameSlots(target) == 0 || metadata.Reader(owner.Module) is not { } reader)
            {
                return null;
            }

            var found = Matching(Key(target), rows(reader).Select(row => (ClrSignatureKey.Of(reader, row.Type), Names(reader, row.Attributes))));
            return TupleElementNames.OfNames(found, target);
        }
        catch(Exception exception) when(GenericConstraintProjector.IsMetadataFailure(exception)
            || exception is InvalidOperationException or ArgumentException)
        {
            return null;
        }
    }

    private static GenericParameterHandleCollection? Parameters(MetadataReader reader, Type parameter)
    {
        if(parameter.DeclaringMethod is not { } method)
        {
            return parameter.DeclaringType is { } type && ClrMetadataRows.Definition(reader, type) is { } definition
                ? reader.GetTypeDefinition(definition).GetGenericParameters()
                : null;
        }

        var handle = MetadataTokens.EntityHandle(method.MetadataToken);
        if(handle.Kind != HandleKind.MethodDefinition || MetadataTokens.GetRowNumber(handle) > reader.MethodDefinitions.Count)
        {
            return null;
        }

        var definitionOfMethod = reader.GetMethodDefinition((MethodDefinitionHandle)handle);
        return reader.StringComparer.Equals(definitionOfMethod.Name, method.Name) ? definitionOfMethod.GetGenericParameters() : null;
    }

    private static string?[]? Names(MetadataReader reader, CustomAttributeHandleCollection attributes)
    {
        foreach(var handle in attributes)
        {
            var attribute = reader.GetCustomAttribute(handle);
            if(IsTupleElementNames(reader, attribute.Constructor))
            {
                return Names(reader.GetBlobReader(attribute.Value));
            }
        }

        return null;
    }

    private static bool IsTupleElementNames(MetadataReader reader, EntityHandle constructor)
    {
        var owner = constructor.Kind switch
        {
            HandleKind.MemberReference => reader.GetMemberReference((MemberReferenceHandle)constructor).Parent,
            HandleKind.MethodDefinition => reader.GetMethodDefinition((MethodDefinitionHandle)constructor).GetDeclaringType(),
            _ => default,
        };

        return owner.Kind switch
        {
            HandleKind.TypeReference when reader.GetTypeReference((TypeReferenceHandle)owner) is var reference
                => reader.StringComparer.Equals(reference.Namespace, AttributeNamespace) && reader.StringComparer.Equals(reference.Name, AttributeName),
            HandleKind.TypeDefinition when reader.GetTypeDefinition((TypeDefinitionHandle)owner) is var definition
                => reader.StringComparer.Equals(definition.Namespace, AttributeNamespace) && reader.StringComparer.Equals(definition.Name, AttributeName),
            _ => false,
        };
    }

}