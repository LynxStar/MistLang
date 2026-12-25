using System.Numerics;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Packed;

internal sealed record PackedPart(string Name, object? Member, BigInteger Offset, PackedShape Shape);

internal sealed record PackedVariant(string Name, BigInteger Number);

internal sealed record PackedShape(IMistType Type, BigInteger Bits, string Kind, bool Signed = false,
    IReadOnlyList<PackedPart>? Parts = null, IReadOnlyList<PackedVariant>? Variants = null,
    BigInteger Default = default, IReadOnlyList<(BigInteger Low, BigInteger High)>? Ranges = null, string? Error = null)
{
    public static PackedShape Of(IMistType type)
    {
        return Measure(type, new HashSet<IMistType>(ReferenceEqualityComparer.Instance));
    }

    private static PackedShape Measure(IMistType type, HashSet<IMistType> visiting)
    {
        if(!visiting.Add(type))
        {
            return new PackedShape(type, 0, "error", Error: "it contains itself");
        }

        try
        {
            return Describe(type, visiting);
        }
        finally
        {
            _ = visiting.Remove(type);
        }
    }

    private static PackedShape Describe(IMistType type, HashSet<IMistType> visiting)
    {
        var bare = Requirement.Unrefined(type);
        if(bare is TypeAlias { AliasedType: { } aliased })
        {
            return Measure(aliased, visiting) with { Type = type };
        }

        if(bare is ConstructedType { Definition: TypeAlias { AliasedType: { } aliasedSource } } aliasClosing)
        {
            return Measure(TypeSubstitution.ForReceiver(aliasClosing).Apply(aliasedSource, interner: null), visiting) with { Type = type };
        }

        if(bare is ConstructedType { Definition: Newtype { SourceType: { } wrappedSource } } newtypeClosing)
        {
            var child = Measure(TypeSubstitution.ForReceiver(newtypeClosing).Apply(wrappedSource, interner: null), visiting);
            return new PackedShape(type, child.Bits, "struct", Parts: [new PackedPart("Value", null, 0, child)], Error: child.Error);
        }

        if(bare is TypeParameter parameter)
        {
            return new PackedShape(type, 0, "open", Error: Stampability.WhyNotStampable(parameter));
        }

        if(bare is Newtype { SourceType: { } source })
        {
            var child = Measure(source, visiting);
            return new PackedShape(type, child.Bits, "struct", Parts: [new PackedPart("Value", null, 0, child)], Error: child.Error);
        }

        if(Requirement.OfType(type) is { Bounds.Length: > 0 })
        {
            return new PackedShape(type, 0, "error", Error: "its layout depends on an open type or value parameter");
        }

        if(Stampability.WhyNotStampable(type) is { } reason)
        {
            return new PackedShape(type, 0, "error", Error: reason);
        }

        if(bare is ITupleType tuple && tuple.ElementTypes.Any(element => element is SpreadType { Operand: TypeParameter { PackLength: null } }))
        {
            return new PackedShape(type, 0, "open");
        }

        if(EnumClosings.Declared(bare) is { } enumeration)
        {
            if(enumeration.IsFlags)
            {
                var flagWidth = enumeration.Packing is not null ? enumeration.FlagWidth : Natural(enumeration.UnderlyingType!.FullyQualifiedName);
                var fallback = enumeration.MembersList.Find(member => member.IsDefault)?.FlagBits ?? 0;
                var wide = flagWidth > 64 || enumeration.MembersList.Exists(member => member.Name == "value__");
                return new PackedShape(type, flagWidth, wide ? "wideflags" : "flags", Default: fallback);
            }

            var constants = new Dictionary<ProgramModel.Model.Members.EnumMember, object?>();
            var values = enumeration.MembersList.Select(member => DefaultConstant.Read(enumeration, member, constants) as Int128?).ToArray();
            var numbers = values.All(value => value is not null) && values.Distinct().Count() == values.Length;
            var variants = enumeration.MembersList.Select((member, index) => new PackedVariant(member.Name,
                numbers ? (BigInteger)values[index]!.Value : index)).ToArray();
            var bits = Needed(variants.Min(member => member.Number), variants.Max(member => member.Number));
            var defaultIndex = Math.Max(0, enumeration.MembersList.FindIndex(member => member.IsDefault));
            return new PackedShape(type, bits, "enum", variants.Any(member => member.Number < 0),
                Variants: variants, Default: variants[defaultIndex].Number);
        }

        var name = bare.FullyQualifiedName;
        var width = Natural(name);
        if(width > 0)
        {
            var kind = name switch
            {
                "Standard.Boolean" => "bool",
                "Standard.Single" => "float",
                "Standard.Double" => "double",
                "Standard.Decimal" => "decimal",
                _ => "integer",
            };
            var signed = name is "Standard.SByte" or "Standard.Int16" or "Standard.Int32" or "Standard.Int64";
            IReadOnlyList<(BigInteger Low, BigInteger High)>? ranges = null;
            if(kind == "integer")
            {
                if(name == "Standard.UInt64" && Requirement.Refined(type) is not null)
                {
                    ranges = PackedUnsigned.Ranges(type);
                }
                else if(Requirement.OfType(type) is { Bounds.Length: 0, Values.IsEverything: false } requirement)
                {
                    var low = signed ? -(BigInteger.One << (width - 1)) : 0;
                    var high = signed ? (BigInteger.One << (width - 1)) - 1 : (BigInteger.One << width) - 1;
                    ranges = requirement.Values.Intervals.Select(interval => (BigInteger.Max(low, interval.Low), BigInteger.Min(high, interval.High))).ToArray();
                }

                if(ranges is { Count: > 0 })
                {
                    width = Needed(ranges[0].Low, ranges[^1].High);
                    signed = ranges[0].Low < 0;
                }
            }

            return new PackedShape(type, width, kind, signed, Ranges: ranges);
        }

        if(name is "Standard.IntPtr" or "Standard.UIntPtr" || bare.Name.EndsWith("*", StringComparison.Ordinal))
        {
            return new PackedShape(type, 0, "error", Error: "its size depends on the machine or it contains a pointer");
        }

        if(((bare as ConstructedType)?.Definition ?? bare) is StructType { CloneSource: { IsIntrinsic: true } sourceType })
        {
            var child = Measure(sourceType, visiting);
            return new PackedShape(type, child.Bits, "struct", Parts: [new PackedPart("Value", null, 0, child)], Error: child.Error);
        }

        var layout = ValueStorage.Describe(bare);
        var declaration = (bare as ConstructedType)?.Definition ?? bare;
        if(declaration is StructType { Discipline: not ProgramModel.Model.Enums.SubstructuralDiscipline.None } or StructType { IsOwned: true })
        {
            return new PackedShape(type, 0, "error", Error: "reading a packed component copies an ownership-bearing struct");
        }

        if(declaration is StructType { ImportedStorage: null, ClrMetadataName: null } structure && structure is not TupleNewtype && structure.Assembly.HasMistSource)
        {
            var packed = PackedLayout.Of(bare);
            return new PackedShape(type, packed.Bits, "struct", Parts: packed.Parts, Error: packed.Error);
        }

        if(!layout.IsComplete)
        {
            return new PackedShape(type, 0, "error", Error: "its complete instance storage is unknown");
        }

        var parts = new List<PackedPart>();
        var offset = BigInteger.Zero;
        foreach(var field in layout.Fields)
        {
            var shape = Measure(field.Type, visiting);
            parts.Add(new PackedPart(field.Name, field.Field, offset, shape));
            offset += shape.Bits;
        }

        return new PackedShape(type, offset, "struct", Parts: parts, Error: parts.Select(part => part.Shape.Error).FirstOrDefault(error => error is not null));
    }

    public static int Needed(BigInteger low, BigInteger high)
    {
        var signed = low < 0;
        var largest = signed ? BigInteger.Max(-low - 1, high) : high;
        return Math.Max(1, (int)largest.GetBitLength() + (signed ? 1 : 0));
    }

    public static int Natural(string name)
    {
        return name switch
        {
            "Standard.Boolean" => 1,
            "Standard.Byte" or "Standard.SByte" => 8,
            "Standard.Int16" or "Standard.UInt16" or "Standard.Char" => 16,
            "Standard.Int32" or "Standard.UInt32" or "Standard.Single" => 32,
            "Standard.Int64" or "Standard.UInt64" or "Standard.Double" => 64,
            "Standard.Decimal" => 128,
            _ => 0,
        };
    }
}