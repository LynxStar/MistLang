using Mist.Generated;
using Storm.Runtime;

namespace Mist.ProgramModel.Model.Types;

/// <summary>
/// The number type a packed struct names. Exploration MIST-4211: read from either written form,
/// <c>packed(ushort) struct S</c> or <c>struct S : ushort</c>, so both can be compared on the same programs.
/// </summary>
internal sealed record PackedStorage(string Keyword, string FullyQualifiedName, int Bits, bool IsSigned, SyntaxNode Node)
{
    public static PackedStorage? Of(TypeDeclarationNode? declaration)
    {
        if(declaration is not BodyTypeTypeDeclarationNode { TypeBody: { Keyword: StructKeywordTypeKeywordNode } body })
        {
            return null;
        }

        var written = body.PackedOver ?? body.Modifiers.OfType<PackedModifierModifierNode>().FirstOrDefault()?.Storage;

        return written switch
        {
            null => null,
            ByteTypePrimitiveTypeNode => new PackedStorage("byte", "Standard.Byte", 8, false, written),
            SbyteTypePrimitiveTypeNode => new PackedStorage("sbyte", "Standard.SByte", 8, true, written),
            UshortTypePrimitiveTypeNode => new PackedStorage("ushort", "Standard.UInt16", 16, false, written),
            ShortTypePrimitiveTypeNode => new PackedStorage("short", "Standard.Int16", 16, true, written),
            UintTypePrimitiveTypeNode => new PackedStorage("uint", "Standard.UInt32", 32, false, written),
            IntTypePrimitiveTypeNode => new PackedStorage("int", "Standard.Int32", 32, true, written),
            UlongTypePrimitiveTypeNode => new PackedStorage("ulong", "Standard.UInt64", 64, false, written),
            LongTypePrimitiveTypeNode => new PackedStorage("long", "Standard.Int64", 64, true, written),
            _ => new PackedStorage(written.GetType().Name.Replace("TypePrimitiveTypeNode", "", StringComparison.Ordinal).ToLowerInvariant(), "", 0, false, written),
        };
    }
}
