using System.Numerics;
using Mist.Backends.CSharpTranspiler.Emitter.Data;
using Mist.Backends.CSharpTranspiler.Emitter.Storage;

namespace Mist.Backends.CSharpTranspiler.Emitter.Tree;

internal sealed partial class TreeBuilder
{
    private static CsLiteral Word(BigInteger bits)
    {
        return new CsLiteral(bits, WordType);
    }

    private static CsExpression Shift(CsExpression value, int bits)
    {
        return bits == 0 ? value : new CsBinary(bits > 0 ? CsBinaryKind.LeftShift : CsBinaryKind.RightShift,
            value, new CsLiteral(Math.Abs(bits), IntegerType));
    }

    private static CsCall BitCast(CsType source, CsType target, CsExpression value)
    {
        var runtime = new CsTypeName(new CsNamed("System.Runtime.CompilerServices", "Unsafe"));
        return new CsCall(new CsMember(runtime, "BitCast") { TypeArguments = [source, target] }, [value]);
    }

    private static CsNamed UnsignedBits(int width)
    {
        return width switch
        {
            8 => ByteType,
            16 => new CsNamed("System", "UInt16"),
            32 => new CsNamed("System", "UInt32"),
            64 => WordType,
            128 => new CsNamed("System", "UInt128"),
            _ => throw new UnsupportedConstructException($"packed bit copy of width {width}"),
        };
    }

    private static CsExpression Biased(PackedLeaf leaf, CsExpression bits)
    {
        return leaf.Default.IsZero ? bits : new CsBinary(CsBinaryKind.ExclusiveOr, bits, Word(leaf.Default & leaf.Mask));
    }

    private CsExpression Encode(PackedLeaf leaf, CsExpression value)
    {
        if(leaf.Kind is "bits" or "float" or "double" or "decimal")
        {
            return BitCast(leaf.Type, UnsignedBits(leaf.Width), value);
        }

        if(leaf.Kind == "bool")
        {
            return new CsConditional(value, Word(1), Word(0));
        }

        var layout = representation.Layouts.GetValueOrDefault(leaf.Source);
        if(leaf.Kind == "enum" && layout?.Kind == CsKind.Struct)
        {
            CsExpression number = Word(0);
            foreach(var variant in leaf.Variants.Reverse())
            {
                var member = new CsMember(new CsTypeName(leaf.Type), variant.Name);
                var test = new CsBinary(CsBinaryKind.Equal, new CsMember(value, "__position"), new CsMember(member, "__position"));
                number = new CsConditional(test, Word(variant.Number & leaf.Mask), number);
            }

            return Biased(leaf, number);
        }

        var result = layout?.Flags is null ? (CsExpression)new CsCast(WordType, value) : new CsCall(new CsMember(value, "__Number"), []);
        return Biased(leaf, result);
    }

    private CsExpression Decode(PackedLeaf leaf, CsExpression bits)
    {
        if(leaf.Kind is "bits" or "float" or "double" or "decimal")
        {
            var source = UnsignedBits(leaf.Width);
            return BitCast(source, leaf.Type, new CsCast(source, bits));
        }

        if(leaf.Kind == "bool")
        {
            return new CsBinary(CsBinaryKind.NotEqual, bits, Word(0));
        }

        var number = Biased(leaf, bits);
        var layout = representation.Layouts.GetValueOrDefault(leaf.Source);
        if(leaf.Kind == "enum" && layout?.Kind == CsKind.Struct)
        {
            CsExpression value = new CsDefault(leaf.Type);
            foreach(var variant in leaf.Variants.Reverse())
            {
                var test = new CsBinary(CsBinaryKind.Equal, number, Word(variant.Number & leaf.Mask));
                value = new CsConditional(test, new CsMember(new CsTypeName(leaf.Type), variant.Name), value);
            }

            return value;
        }

        if(layout?.Flags is not null)
        {
            return new CsCall(new CsMember(new CsTypeName(leaf.Type), "__FromNumber"), [number]);
        }

        if(leaf.Signed && leaf.Width < 64)
        {
            var shift = 64 - leaf.Width;
            number = Shift(new CsCast(new CsNamed("System", "Int64"), Shift(number, shift)), -shift);
        }

        return new CsCast(leaf.Type, number);
    }

    private static IEnumerable<(int Index, int Shift, int Mask)> Pieces(int offset, int width)
    {
        for(var bit = offset; bit < offset + width;)
        {
            var first = bit % 8;
            var length = Math.Min(8 - first, offset + width - bit);
            yield return (bit / 8, bit - first - offset, ((1 << length) - 1) << first);
            bit += length;
        }
    }

    private static CsExpression ReadBits(Func<int, CsMember> cell, int offset, int width)
    {
        var type = width > 64 ? UnsignedBits(width) : WordType;
        return Pieces(offset, width).Select(piece => Shift(new CsCast(type,
            new CsBinary(CsBinaryKind.BitwiseAnd, cell(piece.Index), new CsLiteral(piece.Mask, IntegerType))), piece.Shift))
            .Aggregate((left, right) => new CsBinary(CsBinaryKind.BitwiseOr, left, right));
    }

    private static IEnumerable<CsStatement> WriteBits(Func<int, CsMember> cell, int offset, int width, CsExpression source)
    {
        var type = width > 64 ? UnsignedBits(width) : WordType;
        var local = new CsLocal("bits", type, false);
        yield return new CsDeclarationStatement(local, source);
        foreach(var (index, shift, mask) in Pieces(offset, width))
        {
            var target = cell(index);
            var keep = new CsBinary(CsBinaryKind.BitwiseAnd, target, new CsLiteral(255 ^ mask, IntegerType));
            var bits = new CsCast(ByteType, Shift(new CsVariable(local), -shift));
            var part = new CsBinary(CsBinaryKind.BitwiseAnd, bits, new CsLiteral(mask, IntegerType));
            yield return new CsAssign(target, new CsCast(ByteType, new CsBinary(CsBinaryKind.BitwiseOr, keep, part)));
        }
    }
}