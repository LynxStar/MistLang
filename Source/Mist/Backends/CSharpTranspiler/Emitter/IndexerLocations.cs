using Mist.Backends.CSharpTranspiler.Naming;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static class IndexerLocations
{
    [field: ThreadStatic]
    public static bool Used { get; private set; }

    public static void Reset()
    {
        Used = false;
    }

    public static string Carrier(string type)
    {
        Used = true;
        return $"{TypeNames.Of("MistIndexLocation")}<{type}>";
    }

    public static void EmitRuntime(CSharpWriter writer)
    {
        writer.WriteLine($"[{TypeNames.Attribute("System.Runtime.CompilerServices.CompilerGenerated")}]");
        writer.WriteLine("public readonly ref struct MistIndexLocation<T> where T : allows ref struct");
        using(writer.Block())
        {
            // C# cannot store a ref field of ref-struct type. A managed byte reference carries the same location for every T.
            writer.WriteLine("private readonly ref byte slot;");
            writer.WriteBlankLine();
            writer.WriteLine("internal MistIndexLocation(ref T slot)");
            using(writer.Block())
            {
                writer.WriteLine($"this.slot = ref {TypeNames.Of("System.Runtime.CompilerServices.Unsafe")}.As<T, byte>(ref slot);");
            }

            writer.WriteBlankLine();
            writer.WriteLine("internal ref T Value => ref Reference(this);");
            writer.WriteBlankLine();
            writer.WriteLine($"internal static ref T Reference(MistIndexLocation<T> location) => ref {TypeNames.Of("System.Runtime.CompilerServices.Unsafe")}.As<byte, T>(ref location.slot);");
        }
    }
}