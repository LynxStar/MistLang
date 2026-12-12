namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static class NullableLocations
{
    [field: ThreadStatic]
    public static bool Used { get; private set; }

    [field: ThreadStatic]
    public static bool StorageUsed { get; private set; }

    public static void Reset()
    {
        Used = false;
        StorageUsed = false;
    }

    public static string Value(string local, bool suspended = false)
    {
        if(suspended)
        {
            return $"{local}.Checked().Item";
        }

        Used = true;
        return $"(global::MistNullable.Value(ref {local}))";
    }

    public static string Storage(string payload)
    {
        StorageUsed = true;
        return $"global::MistNullableStorage<{payload}>";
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

    public static void EmitStorage(CSharpWriter writer)
    {
        writer.WriteLine("[System.Runtime.CompilerServices.CompilerGenerated]");
        writer.WriteLine("internal sealed class MistNullableStorage<T>(T? optional) where T : struct");

        using(writer.Block())
        {
            // C# can keep an object and retake its field's address after an await.
            writer.WriteLine("public T Item = optional.GetValueOrDefault();");
            writer.WriteLine("private bool present = optional.HasValue;");
            writer.WriteLine("public T Value => Optional.Value;");
            writer.WriteLine("public T? Optional");

            using(writer.Block())
            {
                writer.WriteLine("get => present ? Item : null;");
                writer.WriteLine("set");

                using(writer.Block())
                {
                    writer.WriteLine("Item = value.GetValueOrDefault();");
                    writer.WriteLine("present = value.HasValue;");
                }
            }

            writer.WriteLine("public MistNullableStorage<T> Checked()");

            using(writer.Block())
            {
                writer.WriteLine("_ = Value;");
                writer.WriteLine("return this;");
            }
        }
    }
}