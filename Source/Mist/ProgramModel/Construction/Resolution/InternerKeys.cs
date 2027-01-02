using Mist.ProgramModel.Contracts.Types;

namespace Mist.ProgramModel.Construction.Resolution;

internal readonly struct InternerConstructedKey : IEquatable<InternerConstructedKey>
{
    private readonly IMistType definition;
    private readonly IMistType[] typeArguments;
    private readonly IMistType? enclosing;
    private readonly int? clrNonVectorArrayRank;
    private readonly int hashCode;

    public InternerConstructedKey(
        IMistType definition, IReadOnlyList<IMistType> typeArguments, IMistType? enclosing, int? clrNonVectorArrayRank)
    {
        this.definition = definition;
        this.typeArguments = typeArguments.ToArray();
        this.enclosing = enclosing;
        this.clrNonVectorArrayRank = clrNonVectorArrayRank;
        hashCode = InternerKeyRules.ConstructedHash(definition, this.typeArguments, enclosing, clrNonVectorArrayRank);
    }

    public bool Equals(InternerConstructedKey other)
    {
        return InternerKeyRules.SameConstructed(definition, typeArguments, enclosing, clrNonVectorArrayRank,
            other.definition, other.typeArguments, other.enclosing, other.clrNonVectorArrayRank);
    }

    public override bool Equals(object? obj)
    {
        return obj is InternerConstructedKey other && Equals(other);
    }

    public override int GetHashCode()
    {
        return hashCode;
    }
}

internal readonly struct InternerUnionKey : IEquatable<InternerUnionKey>
{
    private readonly IReadOnlyList<IMistType> constituents;
    private readonly int hashCode;

    public InternerUnionKey(IReadOnlyList<IMistType> constituents)
    {
        this.constituents = constituents;
        hashCode = InternerKeyRules.TypesHash(constituents);
    }

    public bool Equals(InternerUnionKey other)
    {
        return InternerKeyRules.SameTypes(constituents, other.constituents);
    }

    public override bool Equals(object? obj)
    {
        return obj is InternerUnionKey other && Equals(other);
    }

    public override int GetHashCode()
    {
        return hashCode;
    }
}

internal readonly struct InternerTypeListKey : IEquatable<InternerTypeListKey>
{
    private readonly IMistType[] elementTypes;
    private readonly int hashCode;

    public InternerTypeListKey(IReadOnlyList<IMistType> elementTypes)
    {
        this.elementTypes = elementTypes.ToArray();
        hashCode = InternerKeyRules.TypesHash(this.elementTypes);
    }

    public bool Equals(InternerTypeListKey other)
    {
        return InternerKeyRules.SameTypes(elementTypes, other.elementTypes);
    }

    public override bool Equals(object? obj)
    {
        return obj is InternerTypeListKey other && Equals(other);
    }

    public override int GetHashCode()
    {
        return hashCode;
    }
}

internal readonly struct InternerAnonymousKey : IEquatable<InternerAnonymousKey>
{
    private readonly string[] names;
    private readonly IMistType[] types;
    private readonly int hashCode;

    public InternerAnonymousKey(IReadOnlyList<string> names, IReadOnlyList<IMistType> types)
    {
        this.names = names.ToArray();
        this.types = types.ToArray();
        hashCode = InternerKeyRules.AnonymousHash(this.names, this.types);
    }

    public bool Equals(InternerAnonymousKey other)
    {
        return InternerKeyRules.SameAnonymous(names, types, other.names, other.types);
    }

    public override bool Equals(object? obj)
    {
        return obj is InternerAnonymousKey other && Equals(other);
    }

    public override int GetHashCode()
    {
        return hashCode;
    }
}