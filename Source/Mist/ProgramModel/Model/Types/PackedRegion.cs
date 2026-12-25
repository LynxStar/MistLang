using System.Numerics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;
using Storm.Runtime;

namespace Mist.ProgramModel.Model.Types;

internal sealed record PackedEntry(object? Member, BigInteger Skip, SyntaxNode Node, SyntaxNode? Width = null)
{
    public string Name => Member switch { Field held => held.Name, Property property => property.Name, _ => "_" };

    public IMistType? Type => Member switch { Field held => held.Type, Property property => property.Type, _ => null };
}

internal sealed class PackedRegion(SyntaxNode node, bool wholeType, BigInteger? length, string? error, SyntaxNode? lengthNode = null)
{
    public SyntaxNode Node { get; } = node;

    public bool WholeType { get; } = wholeType;

    public BigInteger? Length { get; } = length;

    public string? Error { get; } = error;

    public SyntaxNode? LengthNode { get; } = lengthNode;

    public List<PackedEntry> Entries { get; } = [];
}

internal static class PackedStorage
{
    public static MemberType? Owner(object member)
    {
        return member switch { Field held => (held.StorageSource ?? held).DeclaringType, Property property => property.DeclaringType, _ => null };
    }

    public static PackedRegion? Region(object member, IMistType? receiver = null)
    {
        var owner = Owner(member);
        member = member is Field { StorageSource: { } aggregate } ? aggregate : member;
        PackedRegion? whole = null;
        for(var at = receiver; at is not null;)
        {
            var bare = Unwrap(at);
            if(((bare as ConstructedType)?.Definition ?? bare) is not ConcreteType current)
            {
                break;
            }

            whole ??= current.PackedRegions.Find(region => region.WholeType);
            if(ReferenceEquals(current, owner))
            {
                return whole ?? owner.PackedRegions.Find(region => region.Entries.Exists(entry => ReferenceEquals(entry.Member, member)));
            }

            at = current.BaseType;
        }

        return owner?.PackedRegions.Find(region => region.Entries.Exists(entry => ReferenceEquals(entry.Member, member)));
    }

    public static bool IsPacked(IMistType type)
    {
        type = Unwrap(type);
        return (type is ConstructedType closing ? closing.Definition : type) is MemberType declared
            && declared.PackedRegions.Exists(region => region.WholeType);
    }

    public static IMistType Unwrap(IMistType type)
    {
        return type switch
        {
            TypeAlias { AliasedType: { } source } => Unwrap(source),
            RefinedType refined => Unwrap(refined.BaseType),
            ConstructedType { Definition: TypeAlias { AliasedType: { } source } } closing
                => Unwrap(Construction.Binding.TypeSubstitution.ForReceiver(closing).Apply(source, interner: null)),
            _ => type,
        };
    }

    public static bool Compares(IMistType left, IMistType right)
    {
        return IsPacked(left) && Construction.Binding.TypeIdentity.Same(left, right);
    }
}