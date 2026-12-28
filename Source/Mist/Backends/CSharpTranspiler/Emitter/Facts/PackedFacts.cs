using System.Collections.Immutable;
using Mist.Backends.CSharpTranspiler.Emitter.Data;
using Mist.Backends.CSharpTranspiler.Emitter.Storage;
using Mist.ProgramAnalysis.Packed;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter.Facts;

internal static class PackedFacts
{
    public static bool Equality(BinaryExpression expression)
    {
        return expression.Operator is null && PackedStorage.Compares(expression.Left.Type, expression.Right.Type);
    }

    public static int Width(IMistType number)
    {
        return PackedCasts.Width(number);
    }

    public static IEnumerable<PackedRegionLayout> Regions(IMistType type, Func<IMistType, CsType> represent)
    {
        if(TypeClasses.Declaration(type) is not StructType owner)
        {
            yield break;
        }

        foreach(var region in owner.PackedRegions)
        {
            var layout = PackedLayout.Region(type, region);
            var size = PackedRegionLayout.ByteCount(layout.Bits);
            if(layout.Error is not null)
            {
                throw new UnsupportedConstructException($"packed component: {layout.Error}");
            }

            var components = layout.Parts.Select(part => new PackedComponent(part.Name, represent(part.Shape.Type),
                [.. Leaves(part.Shape, (int)part.Offset, [], represent)]));
            yield return new PackedRegionLayout(size, region.WholeType,
                region.WholeType && region.Length is not null && size <= 8 && layout.UsedBits == layout.Bits, [.. components]);
        }
    }

    private static IEnumerable<PackedLeaf> Leaves(PackedShape shape, int offset, ImmutableArray<PackedPartPath> path, Func<IMistType, CsType> represent)
    {
        var type = PackedStorage.Unwrap(shape.Type);
        var opaque = type is StructType { ClrMetadataName: not null } or StructType { ImportedStorage: not null };
        if(!opaque && shape.Parts is { } parts)
        {
            foreach(var part in parts)
            {
                var wrapper = TypeClasses.Declaration(type) is Newtype or StructType { CloneSource.IsIntrinsic: true } ? represent(type) : null;
                var step = new PackedPartPath(part.Name, represent(part.Shape.Type), wrapper);
                foreach(var leaf in Leaves(part.Shape, offset + (int)part.Offset, [.. path, step], represent))
                {
                    yield return leaf;
                }
            }

            yield break;
        }

        var kind = opaque && shape.Kind == "struct" ? "bits" : shape.Kind;
        yield return new PackedLeaf(path, type, represent(shape.Type), offset, (int)shape.Bits, kind, shape.Signed,
            shape.Default, [.. (shape.Variants ?? []).Select(item => (item.Name, item.Number))], [.. Ranges(shape)]);
    }

    private static IEnumerable<PackedRange> Ranges(PackedShape shape)
    {
        if(Requirement.Refined(shape.Type) is null)
        {
            return [];
        }

        if(shape.Kind == "bool" && Requirement.OfType(shape.Type) is { } boolean)
        {
            return boolean.Values.Intervals.Select(interval => new PackedRange(interval.Low > 0, interval.High > 0));
        }

        if(shape.Ranges is { } ranges)
        {
            return ranges.Select(range => new PackedRange(range.Low, range.High));
        }

        if(RealRequirement.OfType(shape.Type) is { IncludesNaN: false, IncludesNegativeInfinity: false, IncludesPositiveInfinity: false } real)
        {
            object value(RealPoint point)
            {
                return real.Kind switch
                {
                    RealKind.Single => (float)point.Binary,
                    RealKind.Double => point.Binary,
                    _ => point.Decimal,
                };
            }

            return real.Intervals.Select(range => new PackedRange(value(range.Low), value(range.High), range.IncludesLow, range.IncludesHigh));
        }

        throw new UnsupportedConstructException($"packed refinement of {shape.Type.Name}");
    }
}