using System.Reflection;

namespace Mist.Backends.CSharpTranspiler.AmbientProvider;

internal sealed class RuntimeStorageMetadata : IDisposable
{
    private MetadataLoadContext? context;

    public Type? Implementation(Type reference)
    {
        if(reference.FullName is not { } name)
        {
            return null;
        }

        var directory = Path.GetDirectoryName(typeof(object).Assembly.Location);
        if(directory is null || !Directory.Exists(directory))
        {
            return null;
        }

        try
        {
            context ??= new MetadataLoadContext(new PathAssemblyResolver(Directory.GetFiles(directory, "*.dll")), "System.Private.CoreLib");
            var assembly = context.LoadFromAssemblyName(reference.Assembly.GetName());
            return assembly.GetType(name);
        }
        catch(Exception exception) when(exception is IOException or BadImageFormatException or TypeLoadException or FileNotFoundException)
        {
            return null;
        }
    }

    public void Dispose()
    {
        context?.Dispose();
    }
}