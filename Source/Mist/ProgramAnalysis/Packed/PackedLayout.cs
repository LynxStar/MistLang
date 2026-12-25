using System.Numerics;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Packed;

internal sealed record PackedLayout(IMistType Type, BigInteger Bits, BigInteger UsedBits, IReadOnlyList<PackedPart> Parts, string? Error = null)
{
    public static PackedLayout Of(IMistType type)
    {
        var declaration = (type as ConstructedType)?.Definition ?? type;
        if(declaration is not StructType owner)
        {
            return new PackedLayout(type, 0, 0, []);
        }

        var substitution = TypeSubstitution.ForReceiver(type as ConstructedType);
        var entries = Entries(owner, substitution).ToList();
        var whole = owner.PackedRegions.Find(region => region.WholeType);
        var cursor = BigInteger.Zero;
        var parts = new List<PackedPart>();
        PackedRegion? previous = null;
        var regionStart = BigInteger.Zero;
        foreach(var (entry, fieldType, region) in entries)
        {
            if(!ReferenceEquals(previous, region))
            {
                pad();
                regionStart = cursor;
                previous = region;
            }

            if(entry.Member is null)
            {
                cursor += BigInteger.Max(0, entry.Skip);
                continue;
            }

            var shape = PackedShape.Of(fieldType!);
            parts.Add(new PackedPart(entry.Name, entry.Member, cursor, shape));
            cursor += shape.Bits;
        }

        pad();
        var length = whole?.Length * 8;
        return new PackedLayout(type, length ?? cursor, cursor, parts,
            parts.Select(part => part.Shape.Error).FirstOrDefault(error => error is not null));

        void pad()
        {
            if(previous is { Length: { } bytes } && (whole is null || !previous.WholeType))
            {
                cursor = BigInteger.Max(cursor, regionStart + bytes * 8);
            }
        }
    }

    public static PackedLayout Region(IMistType type, PackedRegion region)
    {
        if(region.WholeType)
        {
            return Of(type);
        }

        var substitution = TypeSubstitution.ForReceiver(type as ConstructedType);
        var cursor = BigInteger.Zero;
        var parts = new List<PackedPart>();
        foreach(var entry in region.Entries)
        {
            if(entry.Type is { } fieldType)
            {
                var shape = PackedShape.Of(substitution.Apply(fieldType, interner: null));
                parts.Add(new PackedPart(entry.Name, entry.Member, cursor, shape));
                cursor += shape.Bits;
            }
            else
            {
                cursor += BigInteger.Max(0, entry.Skip);
            }
        }

        return new PackedLayout(type, region.Length * 8 ?? cursor, cursor, parts,
            parts.Select(part => part.Shape.Error).FirstOrDefault(error => error is not null));
    }

    public static IEnumerable<(PackedEntry Entry, IMistType? Type, PackedRegion? Region)> Entries(IMistType type, PackedRegion region)
    {
        var substitution = TypeSubstitution.ForReceiver(type as ConstructedType);
        var declaration = (type as ConstructedType)?.Definition ?? type;
        return region.WholeType && declaration is StructType owner ? Entries(owner, substitution)
            : region.Entries.Select(entry => (entry, entry.Type is { } fieldType ? substitution.Apply(fieldType, interner: null) : null, (PackedRegion?)region));
    }

    public static PackedEntry? FirstOverflow(IMistType type, PackedRegion region)
    {
        if(region.Length is not { } bytes)
        {
            return null;
        }

        var cursor = BigInteger.Zero;
        foreach(var (entry, fieldType, _) in Entries(type, region))
        {
            cursor += fieldType is null ? BigInteger.Max(0, entry.Skip) : PackedShape.Of(fieldType).Bits;
            if(cursor > bytes * 8)
            {
                return entry;
            }
        }

        return null;
    }

    private static IEnumerable<(PackedEntry Entry, IMistType? Type, PackedRegion? Region)> Entries(StructType owner, TypeSubstitution substitution)
    {
        if(owner.BaseType is { } written)
        {
            var inherited = substitution.Apply(written, interner: null);
            if(((inherited as ConstructedType)?.Definition ?? inherited) is StructType ancestor)
            {
                foreach(var entry in Entries(ancestor, TypeSubstitution.ForReceiver(inherited as ConstructedType)))
                {
                    yield return entry;
                }
            }
        }

        var byMember = owner.PackedRegions.SelectMany(region => region.Entries.Select(entry => (entry, region)))
            .Where(pair => pair.entry.Member is not null).ToDictionary(pair => pair.entry.Member!, pair => pair);
        var ordinary = owner.FieldsList.Where(field => !field.Modifiers.IsStatic).Select(field => (Member: (object)field, field.Type, field.DeclarationNode))
            .Concat(owner.PropertiesList.Where(property => !property.Modifiers.IsStatic && property.HasBackingStorage)
                .Select(property => (Member: (object)property, property.Type, property.DeclarationNode)))
            .OrderBy(member => member.DeclarationNode?.Span.Start ?? 0);
        var seen = new HashSet<PackedRegion>();
        foreach(var member in ordinary)
        {
            if(byMember.TryGetValue(member.Member, out var packed))
            {
                if(seen.Add(packed.region))
                {
                    foreach(var entry in packed.region.Entries)
                    {
                        yield return (entry, entry.Type is { } fieldType ? substitution.Apply(fieldType, interner: null) : null, packed.region);
                    }
                }
            }
            else if(member.DeclarationNode is { } node)
            {
                yield return (new PackedEntry(member.Member, 0, node), substitution.Apply(member.Type, interner: null), null);
            }
        }

        foreach(var region in owner.PackedRegions.Where(seen.Add))
        {
            foreach(var entry in region.Entries)
            {
                yield return (entry, entry.Type is { } fieldType ? substitution.Apply(fieldType, interner: null) : null, region);
            }
        }
    }
}