using Mist.Generated;

namespace Mist.Parsing;

public sealed partial class MistPrettyPrinter
{
    private void EmitPackedGroupDeclaration(PackedGroupDeclarationNode group)
    {
        AppendLine($"{group.Word.Lexeme}({EmitTypeReference(group.Storage)})");
        AppendLine("{");
        indentLevel++;

        foreach(var entry in group.Entries)
        {
            switch(entry)
            {
                case PackedGapPackedEntryNode gap:
                    AppendLine($"{gap.Word.Lexeme} {gap.Count.Lexeme};");
                    break;

                case PackedFieldPackedEntryNode field:
                    var width = field.Width is { } bits ? $" : {bits.Bits.Lexeme}" : "";
                    var initializer = field.Initializer is { } value ? $" = {EmitExpression(value)}" : "";
                    AppendLine($"{EmitModifiers(field.Modifiers)}{EmitOwnershipSpecifier(field.OwnershipSpecifier)}{EmitTypeReference(field.Type)} {field.Name.Lexeme}{width}{initializer};");
                    break;
            }
        }

        indentLevel--;
        AppendLine("}");
    }
}