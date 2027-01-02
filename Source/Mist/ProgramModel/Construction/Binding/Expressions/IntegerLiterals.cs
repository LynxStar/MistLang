namespace Mist.ProgramModel.Construction.Binding.Expressions;

internal static class IntegerLiterals
{
    public static (object Value, WellKnownType Type)? Read(string lexeme)
    {
        return Typed(IntegerLiteralValues.Read(lexeme));
    }

    public static (object Value, WellKnownType Type)? ReadNegated(string lexeme)
    {
        return Typed(IntegerLiteralValues.ReadNegated(lexeme));
    }

    public static WellKnownType? NegatedType(string lexeme)
    {
        return IntegerLiteralValues.NegatesToLong(lexeme) ? WellKnownTypes.Int64 : null;
    }

    public static int? Length(string lexeme)
    {
        return IntegerLiteralValues.Length(lexeme);
    }

    private static (object Value, WellKnownType Type)? Typed(object? value)
    {
        return value switch
        {
            int => (value, WellKnownTypes.Int32),
            uint => (value, WellKnownTypes.UInt32),
            long => (value, WellKnownTypes.Int64),
            ulong => (value, WellKnownTypes.UInt64),
            null => null,
            _ => throw new InvalidOperationException(),
        };
    }
}