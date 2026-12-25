using Mist.Generated;

namespace Mist.Parsing;

public sealed partial class MistPrettyPrinter
{
    private string EmitPackedSpecifier(PackedSpecifierNode packed)
    {
        return packed.Word.Lexeme + (packed.Length is { } length ? $"({EmitExpression(length)})" : "");
    }
}