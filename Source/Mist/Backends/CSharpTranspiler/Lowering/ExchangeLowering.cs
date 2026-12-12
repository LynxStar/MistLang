using Mist.Backends.CSharpTranspiler.Emitter;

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
        return $"{storage ?? "MistExchange"}.Swap(ref {left}, ref {right})";
    }

    public static string Replace(string slot, string value, string? slotType, string? storage = null)
    {
        if(storage is not null)
        {
            return $"{storage}.Replace({value}, ref {slot})";
        }

        used = true;
        return slotType is null ? $"MistExchange.Replace({value}, ref {slot})" : $"MistExchange.Replace<{slotType}>({value}, ref {slot})";
    }

    public static void Emit(CSharpWriter writer)
    {
        writer.WriteLine("[System.Runtime.CompilerServices.CompilerGenerated]");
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
        }
    }
}