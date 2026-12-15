using Mist.Backends.CSharpTranspiler.Naming;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static class IndexerLocations
{
    [ThreadStatic]
    private static bool usedReference;

    [ThreadStatic]
    private static bool usedArray;

    public static bool Used => usedReference || usedArray;

    public static void Reset()
    {
        usedReference = false;
        usedArray = false;
    }

    public static string Carrier(string type)
    {
        usedReference = true;
        return $"{TypeNames.Of("MistIndexLocation")}<{type}>";
    }

    public static string CaptureArray()
    {
        usedArray = true;
        return $"{TypeNames.Of("MistArrayLocation")}.Capture";
    }

    public static void EmitRuntime(CSharpWriter writer)
    {
        if(usedReference)
        {
            EmitReference(writer);
        }

        if(usedArray)
        {
            EmitArray(writer);
        }
    }

    private static void EmitArray(CSharpWriter writer)
    {
        writer.WriteLine($"[{TypeNames.Attribute("System.Runtime.CompilerServices.CompilerGenerated")}]");
        writer.WriteLine("internal static class MistArrayLocation");
        using(writer.Block())
        {
            writer.WriteLine("internal static (T[] Array, int Index) Capture<T>(T[] array, int index, bool readOnly = false)");
            using(writer.Block())
            {
                // Check the original access before an argument can run or suspend.
                writer.WriteLine("if (readOnly)");
                using(writer.Block())
                {
                    writer.WriteLine($"_ = {TypeNames.Of("System.Runtime.CompilerServices.Unsafe")}.IsNullRef(in array[index]);");
                }

                writer.WriteLine("else");
                using(writer.Block())
                {
                    writer.WriteLine("ref var element = ref array[index];");
                    writer.WriteLine($"_ = {TypeNames.Of("System.Runtime.CompilerServices.Unsafe")}.IsNullRef(in element);");
                }

                writer.WriteLine("return (array, index);");
            }

            writer.WriteBlankLine();
            writer.WriteLine($"internal static (T[] Array, int Index) Capture<T>(T[] array, {TypeNames.Of("System.Index")} index, bool readOnly = false) => Capture(array, index.GetOffset(array.Length), readOnly);");
        }
    }

    private static void EmitReference(CSharpWriter writer)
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
            writer.WriteBlankLine();
            writer.WriteLine("internal static ref readonly T ReadonlyReference(MistIndexLocation<T> location) => ref Reference(location);");
        }
    }
}