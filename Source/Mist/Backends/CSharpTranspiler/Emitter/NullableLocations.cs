using Mist.Backends.CSharpTranspiler.Naming;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static class NullableLocations
{
    [field: ThreadStatic]
    public static bool Used { get; private set; }

    [field: ThreadStatic]
    public static bool StorageUsed { get; private set; }

    [field: ThreadStatic]
    public static bool SharedStorageUsed { get; private set; }

    public static void Reset()
    {
        Used = false;
        StorageUsed = false;
        SharedStorageUsed = false;
    }

    public static string Value(string local, bool readOnly = false)
    {
        Used = true;
        var access = readOnly ? $"ReadonlyValue(in {local})" : $"Value(ref {local})";
        return $"({TypeNames.Of("MistNullable")}.{access})";
    }

    public static string StoredValue(string storage, bool canSuspend, bool hasLoans, bool usesNativeStorage, bool sharesNativeStorage)
    {
        if(sharesNativeStorage)
        {
            return $"{storage}.Checked().Slot.Item";
        }

        if(usesNativeStorage)
        {
            return $"{storage}.Borrow().Place()";
        }

        return canSuspend || !hasLoans ? $"{storage}.Checked().Item" : $"{storage}.Place()";
    }

    public static string Storage(string payload)
    {
        StorageUsed = true;
        return $"{TypeNames.Of("MistNullableStorage")}<{payload}>";
    }

    public static string SharedStorage(string payload)
    {
        SharedStorageUsed = true;
        return $"{TypeNames.Of("MistSharedNullableStorage")}<{payload}>";
    }

    public static void EmitRuntime(CSharpWriter writer)
    {
        writer.WriteLine($"[{TypeNames.Attribute("System.Runtime.CompilerServices.CompilerGenerated")}]");
        writer.WriteLine("internal static class MistNullable");

        using(writer.Block())
        {
            writer.WriteLine("public static ref T Value<T>(ref T? optional) where T : struct");

            using(writer.Block())
            {
                writer.WriteLine($"return ref {TypeNames.Of("System.Runtime.CompilerServices.Unsafe")}.AsRef(in ReadonlyValue(in optional));");
            }

            writer.WriteBlankLine();
            writer.WriteLine("public static ref readonly T ReadonlyValue<T>(in T? optional) where T : struct");
            using(writer.Block())
            {
                // The location must fail on an empty optional just as a read through Nullable.Value does.
                writer.WriteLine("_ = optional.Value;");
                writer.WriteLine($"return ref {TypeNames.Of("System.Nullable")}.GetValueRefOrDefaultRef(in optional);");
            }
        }
    }

    public static void EmitStorage(CSharpWriter writer)
    {
        writer.WriteLine($"[{TypeNames.Attribute("System.Runtime.CompilerServices.CompilerGenerated")}]");
        writer.WriteLine("internal sealed class MistNullableStorage<T>(T? optional) where T : struct");

        using(writer.Block())
        {
            // Only one field is authoritative: the CLR loan needs Native, and an awaiting receiver needs Item.
            writer.WriteLine("public T Item = optional.GetValueOrDefault();");
            writer.WriteLine("private bool present = optional.HasValue;");
            writer.WriteLine("public T? Native;");
            writer.WriteLine("private bool borrowed;");
            writer.WriteLine("public T Value => Optional.Value;");
            writer.WriteLine("public T? Optional");

            using(writer.Block())
            {
                writer.WriteLine("get => borrowed ? Native : present ? Item : null;");
                writer.WriteLine("set");

                using(writer.Block())
                {
                    writer.WriteLine("if (borrowed)");
                    using(writer.Block())
                    {
                        writer.WriteLine("Native = value;");
                        writer.WriteLine("return;");
                    }

                    writer.WriteLine("Item = value.GetValueOrDefault();");
                    writer.WriteLine("present = value.HasValue;");
                }
            }

            writer.WriteLine("public MistNullableStorage<T> Borrow()");

            using(writer.Block())
            {
                writer.WriteLine("if (!borrowed)");
                using(writer.Block())
                {
                    writer.WriteLine("Native = Optional;");
                    writer.WriteLine("Item = default;");
                    writer.WriteLine("present = false;");
                    writer.WriteLine("borrowed = true;");
                }

                writer.WriteLine("return this;");
            }

            writer.WriteLine("public ref T Place()");
            using(writer.Block())
            {
                writer.WriteLine("_ = Value;");
                writer.WriteLine("if (borrowed)");
                using(writer.Block())
                {
                    writer.WriteLine($"return ref {TypeNames.Of("System.Runtime.CompilerServices.Unsafe")}.AsRef(in {TypeNames.Of("System.Nullable")}.GetValueRefOrDefaultRef(ref Native));");
                }

                writer.WriteLine("return ref Item;");
            }

            writer.WriteLine("public MistNullableStorage<T> Checked()");

            using(writer.Block())
            {
                writer.WriteLine("if (borrowed)");
                using(writer.Block())
                {
                    writer.WriteLine("borrowed = false;");
                    writer.WriteLine("Optional = Native;");
                    writer.WriteLine("Native = null;");
                }

                writer.WriteLine("_ = Value;");
                writer.WriteLine("return this;");
            }
        }
    }
}