using System.Numerics;
using Mist.Generated;
using Mist.ProgramModel.Model.Types;
using Storm.Runtime;

namespace Mist.ProgramModel.Construction.Types;

internal static class PackedRegionBuilder
{
    public static PackedRegion Create(PackedSpecifierNode syntax, bool wholeType)
    {
        var length = syntax.Length is null ? null : Count(syntax.Length);
        var error = syntax.Word.Lexeme != "packed" ? "Expected 'packed'"
            : syntax.Length is not null && (length is null || length < 1) ? "The length must be a whole number literal of at least 1, counted in bytes"
            : null;
        return new PackedRegion(syntax, wholeType, length, error, syntax.Length);
    }

    public static BigInteger? Count(SyntaxNode syntax)
    {
        return syntax switch
        {
            IntegerLiteralExpressionPrimaryNode literal => Parse(literal.IntegerLiteral.Lexeme),
            HexLiteralExpressionPrimaryNode literal => Parse(literal.HexLiteral.Lexeme),
            BinaryLiteralExpressionPrimaryNode literal => Parse(literal.BinaryLiteral.Lexeme),
            NegateUnaryNode or ParenthesizedExpressionPrimaryNode => null,
            _ => syntax.Children().ToArray() is [var child] ? Count(child) : null,
        };
    }

    private static BigInteger? Parse(string written)
    {
        written = written.Replace("_", "", StringComparison.Ordinal).TrimEnd('u', 'U', 'l', 'L');
        if(written.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
        {
            return BigInteger.TryParse("0" + written[2..], System.Globalization.NumberStyles.HexNumber, null, out var hex) ? hex : null;
        }

        if(written.StartsWith("0b", StringComparison.OrdinalIgnoreCase))
        {
            var value = BigInteger.Zero;
            foreach(var bit in written[2..])
            {
                value = value * 2 + (bit - '0');
            }

            return value;
        }

        return BigInteger.TryParse(written, out var number) ? number : null;
    }

    public static void Add(PackedRegion region, MemberDeclarationNode node, MemberType owner)
    {
        switch(node)
        {
            case PackedSkipMemberMemberDeclarationNode skip:
                region.Entries.Add(new PackedEntry(null, Count(skip.PackedSkip.Count) ?? BigInteger.MinusOne, skip.PackedSkip));
                break;
            case FieldMemberMemberDeclarationNode field:
                if((owner as ConcreteType)?.FieldsList.LastOrDefault(member => ReferenceEquals(member.DeclarationNode, field.Field)) is { Modifiers.IsStatic: false } member)
                {
                    region.Entries.Add(new PackedEntry(member, 0, field.Field, field.Field.Width));
                }

                break;
            case PropertyMemberMemberDeclarationNode property:
                if(owner.PropertiesList.LastOrDefault(member => ReferenceEquals(member.DeclarationNode, property.Property)) is { Modifiers.IsStatic: false, HasBackingStorage: true } held)
                {
                    region.Entries.Add(new PackedEntry(held, 0, property.Property));
                }

                break;
        }
    }
}