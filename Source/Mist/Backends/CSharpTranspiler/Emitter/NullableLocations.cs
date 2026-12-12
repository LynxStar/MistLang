namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static class NullableLocations
{
    [field: ThreadStatic]
    public static bool Used { get; private set; }

    public static void Reset()
    {
        Used = false;
    }

    public static string Value(string local)
    {
        Used = true;
        return $"(global::MistNullable.Value(ref {local}))";
    }

    public static void EmitRuntime(CSharpWriter writer)
    {
        writer.WriteLine("[System.Runtime.CompilerServices.CompilerGenerated]");
        writer.WriteLine("internal static class MistNullable");

        using(writer.Block())
        {
            writer.WriteLine("public static ref T Value<T>(ref T? optional) where T : struct");

            using(writer.Block())
            {
                // The location must fail on an empty optional just as a read through Nullable.Value does.
                writer.WriteLine("_ = optional.Value;");
                writer.WriteLine("return ref System.Runtime.CompilerServices.Unsafe.AsRef(in System.Nullable.GetValueRefOrDefaultRef(ref optional));");
            }
        }
    }
}