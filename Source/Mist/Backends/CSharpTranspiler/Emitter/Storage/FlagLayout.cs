using System.Collections.Immutable;
using System.Numerics;
using Mist.Backends.CSharpTranspiler.Emitter.Data;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Content;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Types;
using SyntaxNode = Storm.Runtime.SyntaxNode;

namespace Mist.Backends.CSharpTranspiler.Emitter.Storage;

internal sealed record FlagLayout(int Size, ImmutableArray<int> Offsets)
{
    public static FlagLayout Choose(IMistType type, FlagValues flags)
    {
        var size = (flags.Width + 7) / 8;
        const int limit = ushort.MaxValue;
        if(size > limit)
        {
            var declaration = (EnumType)TypeClasses.Declaration(type);
            SyntaxNode? member = declaration.MembersList.FirstOrDefault(item => item.FlagBits?.GetBitLength() == flags.Width)?.DeclarationNode;
            var node = declaration.Packing?.LengthNode ?? member ?? declaration.DeclarationNode;
            throw new StorageDiagnosticException(BackendDiagnostics.StorageTooLarge, node,
                [DiagnosticSnapshot.Type(type), new QuantityValue(Int128.CreateSaturating(size)), new QuantityValue(limit),
                    new EnumValue("a packed enum, whose values the backend keeps in an array")]);
        }

        var mask = flags.Mask.ToByteArray(isUnsigned: true);
        return new FlagLayout((int)size, [.. Enumerable.Range(0, mask.Length).Where(i => mask[i] != 0)]);
    }

    public static byte Byte(BigInteger value, int offset)
    {
        return (byte)((value >> (offset * 8)) & byte.MaxValue);
    }
}