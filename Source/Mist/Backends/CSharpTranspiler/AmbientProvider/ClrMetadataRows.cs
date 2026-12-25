using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;

namespace Mist.Backends.CSharpTranspiler.AmbientProvider;

internal sealed class ClrMetadataRows
{
    private readonly Dictionary<string, MetadataReader?> readers = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<PEReader> images = [];
    private readonly Lock gate = new();

    public MetadataReader? Reader(Module module)
    {
        var path = module.FullyQualifiedName;
        lock(gate)
        {
            if(!readers.TryGetValue(path, out var reader))
            {
                reader = Open(path);
                readers[path] = reader;
            }

            return reader;
        }
    }

    private MetadataReader? Open(string path)
    {
        try
        {
            using var stream = File.OpenRead(path);
            var image = new PEReader(stream, PEStreamOptions.PrefetchMetadata | PEStreamOptions.LeaveOpen);
            if(!image.HasMetadata)
            {
                image.Dispose();
                return null;
            }

            images.Add(image);
            return image.GetMetadataReader();
        }
        catch(Exception exception) when(exception is IOException or UnauthorizedAccessException
            or BadImageFormatException or ArgumentException or NotSupportedException)
        {
            return null;
        }
    }

    /// <summary>
    /// Reflection answers this too, but allocates a member cache for every type it is asked of.
    /// </summary>
    public bool DeclaresNestedTypes(Type type)
    {
        return Reader(type.Module) is not { } reader || Definition(reader, type) is not { } definition
            || reader.GetTypeDefinition(definition).GetNestedTypes().Length > 0;
    }

    public static TypeDefinitionHandle? Definition(MetadataReader reader, Type type)
    {
        var handle = MetadataTokens.EntityHandle(type.MetadataToken);
        if(handle.Kind != HandleKind.TypeDefinition || MetadataTokens.GetRowNumber(handle) > reader.TypeDefinitions.Count)
        {
            return null;
        }

        var definition = (TypeDefinitionHandle)handle;
        return reader.StringComparer.Equals(reader.GetTypeDefinition(definition).Name, type.Name) ? definition : null;
    }
}