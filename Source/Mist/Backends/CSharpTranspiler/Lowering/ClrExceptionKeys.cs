using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Naming;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// Standard's Error keeps a captured CLR exception through an opaque key, so the error stays Unchangeable while the
/// weak table retains the exact object for as long as any copy holds the key.
/// </summary>
internal static class ClrExceptionKeys
{
    [ThreadStatic]
    private static bool used;

    public static void Reset()
    {
        used = false;
    }

    public static bool Used()
    {
        return used;
    }

    public static string Rewrite(string name, IReadOnlyList<string> arguments)
    {
        used = true;
        return $"MistClrExceptions.{name}({string.Join(", ", arguments)})";
    }

    public static void Emit(CSharpWriter writer)
    {
        var exception = TypeNames.Of("System.Exception");
        writer.WriteLine("#nullable enable");
        writer.WriteLine($"[{TypeNames.Attribute("System.Runtime.CompilerServices.CompilerGenerated")}]");
        writer.WriteLine("internal static class MistClrExceptions");
        using(writer.Block())
        {
            writer.WriteLine($"private static readonly {TypeNames.Of("System.Runtime.CompilerServices.ConditionalWeakTable")}<object, {exception}> Originals = new();");
            writer.WriteBlankLine();
            writer.WriteLine($"public static void Associate(object key, {exception} exception) => Originals.AddOrUpdate(key, exception);");
            writer.WriteBlankLine();
            writer.WriteLine($"public static {exception}? Associated(object key) => Originals.TryGetValue(key, out var original) ? original : null;");
        }
    }
}