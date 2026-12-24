using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Naming;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// The helpers a flag change calls where C#'s own <c>|=</c> would read the target too early. An optional location holds
/// a value whenever the program may change one of its flags, so its absence is read as no flag rather than throwing.
/// </summary>
internal static class FlagChanges
{
    [ThreadStatic]
    private static bool used;

    public static bool Used()
    {
        return used;
    }

    public static void Reset()
    {
        used = false;
    }

    public static string Change(string location, string flags, string on, string? holder = null)
    {
        used |= holder is null;
        return $"{holder ?? TypeNames.Of("MistFlags")}.Change(ref {location}, {flags}, {on})";
    }

    public static string With(string value, string flags, string on, string? holder = null)
    {
        used |= holder is null;
        return $"{holder ?? TypeNames.Of("MistFlags")}.With({value}, {flags}, {on})";
    }

    public static void Emit(CSharpWriter writer)
    {
        writer.WriteLine($"[{TypeNames.Attribute("System.Runtime.CompilerServices.CompilerGenerated")}]");
        writer.WriteLine("internal static class MistFlags");

        using(writer.Block())
        {
            var bounds = $"where T : struct, {TypeNames.Of("System.Enum")}";
            writer.WriteLine($"public static bool Change<T>(ref T location, T flags, bool on) {bounds}");
            using(writer.Block())
            {
                writer.WriteLine("location = With(location, flags, on);");
                writer.WriteLine("return on;");
            }

            writer.WriteBlankLine();
            writer.WriteLine($"public static bool Change<T>(ref T? location, T flags, bool on) {bounds}");
            using(writer.Block())
            {
                writer.WriteLine("location = With(location.GetValueOrDefault(), flags, on);");
                writer.WriteLine("return on;");
            }

            writer.WriteBlankLine();
            writer.WriteLine($"public static T With<T>(T value, T flags, bool on) {bounds}");
            using(writer.Block())
            {
                var unsafeType = TypeNames.Of("System.Runtime.CompilerServices.Unsafe");
                writer.WriteLine($"switch ({unsafeType}.SizeOf<T>())");
                using(writer.Block())
                {
                    foreach(var (size, bits) in new[] { ("case 1", "byte"), ("case 2", "ushort"), ("case 4", "uint"), ("default", "ulong") })
                    {
                        writer.WriteLine($"{size}:");
                        using(writer.Block())
                        {
                            writer.WriteLine($"ref var bits = ref {unsafeType}.As<T, {bits}>(ref value);");
                            writer.WriteLine($"var mask = {unsafeType}.As<T, {bits}>(ref flags);");
                            writer.WriteLine($"bits = unchecked(({bits})(on ? bits | mask : bits & ~mask));");
                            writer.WriteLine("return value;");
                        }
                    }
                }
            }
        }
    }
}