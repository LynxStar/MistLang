using Mist.Backends.CSharpTranspiler.Emitter;

namespace Mist.Backends.CSharpTranspiler.Naming;

/// <summary>
/// How the emitter writes the name of a namespace-level type. While a program is being emitted the name
/// is a marker that <see cref="NameResolution"/> replaces once every file is written, because the
/// shortest name that binds depends on what the file that finally holds it declares and imports, and a
/// name is often spelled before that file exists or carried into another file. Outside emission, a
/// fragment emitted on its own gets the full name.
/// </summary>
internal static class TypeNames
{
    [ThreadStatic]
    private static bool deferring;

    public static IDisposable Defer()
    {
        var outer = deferring;
        deferring = true;
        return new Deferral(outer);
    }

    public static string Of(string namespaceName, string typeName)
    {
        return Written(new TypeReference(namespaceName, typeName));
    }

    public static string Of(string fullName)
    {
        var dot = fullName.LastIndexOf('.');
        return dot < 0 ? Of("", fullName) : Of(fullName[..dot], fullName[(dot + 1)..]);
    }

    public static string Attribute(string fullName)
    {
        var dot = fullName.LastIndexOf('.');
        return Written(new TypeReference(dot < 0 ? "" : fullName[..dot], fullName[(dot + 1)..], AttributeForm.Short));
    }

    public static string AttributeType(string namespaceName, string typeName)
    {
        return Written(new TypeReference(namespaceName, typeName, AttributeForm.Full));
    }

    private static string Written(TypeReference reference)
    {
        var spelled = reference with { NamespaceName = IdentifierSpelling.Namespace(reference.NamespaceName) };
        return deferring ? spelled.Encoded() : spelled.FullName;
    }

    private sealed class Deferral(bool outer) : IDisposable
    {
        public void Dispose()
        {
            deferring = outer;
        }
    }
}