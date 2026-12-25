using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Naming;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// The exchange operators, written as calls taking each operand by reference, so that C# evaluates an operand's
/// receiver and index once, left to right, before any value moves, and a replace stays an expression wherever it
/// stands. A replace passes its value first, since it is evaluated before the slot (ownership-v3 Requirement 8.5).
/// A replace names its slot's type, since C# infers none from a value such as an <c>int</c> constant stored in a
/// <c>byte</c>. The helpers belong to the backend: Standard declares nothing for them (ownership-v3 Requirement
/// 8.10).
/// </summary>
internal static class ExchangeLowering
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

    public static string Swap(string left, string right, string? storage = null)
    {
        used |= storage is null;
        return $"{storage ?? TypeNames.Of("MistExchange")}.Swap(ref {left}, ref {right})";
    }

    public static string Replace(string slot, string value, string? slotType, string? storage = null)
    {
        if(storage is not null)
        {
            return $"{storage}.Replace({value}, ref {slot})";
        }

        used = true;
        return slotType is null ? $"{TypeNames.Of("MistExchange")}.Replace({value}, ref {slot})" : $"{TypeNames.Of("MistExchange")}.Replace<{slotType}>({value}, ref {slot})";
    }

    public static string Assign(string slot, string value, string type, string old, string release, string? flag, bool take)
    {
        used = true;
        var args = take ? $"{value}, ref {slot}" : $"ref {slot}, {value}";
        var held = flag is null ? "" : $", ref {flag}";
        return $"{TypeNames.Of("MistExchange")}.{(take ? "TakeInto" : "Assign")}<{type}>({args}, {BodyEmitter.StaticUnlessOwing(release)}{old} => {{ {release} }}{held})";
    }

    public static string Conditional(string test, string store, string type)
    {
        used = true;
        return $"{TypeNames.Of("MistExchange")}.Conditional<{type}>({test} ? {store} : default!)";
    }

    public static void Emit(CSharpWriter writer)
    {
        writer.WriteLine($"[{TypeNames.Attribute("System.Runtime.CompilerServices.CompilerGenerated")}]");
        writer.WriteLine("internal static class MistExchange");

        using(writer.Block())
        {
            writer.WriteLine("public static void Swap<T>(ref T left, ref T right) where T : allows ref struct");
            using(writer.Block())
            {
                writer.WriteLine("var held = left;");
                writer.WriteLine("left = right;");
                writer.WriteLine("right = held;");
            }

            writer.WriteBlankLine();
            writer.WriteLine("public static T Replace<T>(T value, scoped ref T slot) where T : allows ref struct");
            using(writer.Block())
            {
                writer.WriteLine("var old = slot;");
                writer.WriteLine("slot = value;");
                writer.WriteLine("return old;");
            }

            writer.WriteBlankLine();
            writer.WriteLine("public static T Conditional<T>(T value) where T : allows ref struct");
            using(writer.Block())
            {
                writer.WriteLine("return value;");
            }

            writer.WriteBlankLine();
            writer.WriteLine("public delegate void End<T>(T value) where T : allows ref struct;");
            writer.WriteLine("public static T Assign<T>(ref T slot, T value, End<T> end) where T : allows ref struct");
            using(writer.Block())
            {
                writer.WriteLine("try");
                using(writer.Block())
                {
                    writer.WriteLine("end(slot);");
                }

                writer.WriteLine("finally");
                using(writer.Block())
                {
                    writer.WriteLine("slot = value;");
                }

                writer.WriteLine("return value;");
            }

            writer.WriteLine("public static T Assign<T>(ref T slot, T value, End<T> end, ref bool held) where T : allows ref struct");
            using(writer.Block())
            {
                writer.WriteLine("try");
                using(writer.Block())
                {
                    writer.WriteLine("if (held)");
                    using(writer.Block())
                    {
                        writer.WriteLine("held = false;");
                        writer.WriteLine("end(slot);");
                    }
                }

                writer.WriteLine("finally");
                using(writer.Block())
                {
                    writer.WriteLine("slot = value;");
                    writer.WriteLine("held = true;");
                }

                writer.WriteLine("return value;");
            }

            writer.WriteLine("public static T TakeInto<T>(T value, ref T slot, End<T> end) where T : allows ref struct");
            using(writer.Block())
            {
                writer.WriteLine("return Assign(ref slot, value, end);");
            }

            writer.WriteLine("public static T TakeInto<T>(T value, ref T slot, End<T> end, ref bool held) where T : allows ref struct");
            using(writer.Block())
            {
                writer.WriteLine("return Assign(ref slot, value, end, ref held);");
            }

            writer.WriteBlankLine();
        }
    }
}