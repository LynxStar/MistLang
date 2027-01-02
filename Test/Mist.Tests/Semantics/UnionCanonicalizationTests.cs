using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.Tests.Semantics;

[Trait("Tier", "1")]
public sealed class UnionCanonicalizationTests
{
    private static readonly ClassType Upper = Type("Zeta");
    private static readonly ClassType Lower = Type("alpha");
    private static readonly ClassType Middle = Type("Beta");

    [Fact]
    public void UnionsNestedAtAnyDepthAreFlattenedAndSortedByOrdinal()
    {
        var nested = new UnionType([Lower, new UnionType([Upper, new UnionType([Middle, Lower])])]);
        IReadOnlyList<IMistType> written = [nested, Upper];

        Assert.Equal([Middle, Upper, Lower], Normalize(written));
        Assert.Equal([nested, Upper], written);
    }

    [Fact]
    public void DistinctTypesOfOneQualifiedNameKeepTheirWrittenOrder()
    {
        var first = Type("Same");
        var second = Type("Same");

        Assert.Equal([Middle, first, second], Normalize([first, second, Middle]));
        Assert.Equal([Middle, second, first], Normalize([second, Middle, first]));
    }

    [Fact]
    public void NamesErasedByAConflictDoNotReturn()
    {
        var shape = new TupleType([Upper, Lower]);

        Assert.Same(shape, Assert.Single(Normalize([Named(shape, "x", "y"), Named(shape, "a", "b"), Named(shape, "x", "y")])));
        Assert.Same(shape, Assert.Single(Normalize([shape, Named(shape, "x", "y")])));
        Assert.Same(shape, Assert.Single(Normalize([Named(shape, "x", null), Named(shape, "x", "y")])));
    }

    [Fact]
    public void TheOrderIsTakenAfterNamesAreErased()
    {
        var shape = new TupleType([Upper, Lower]);
        var between = Named(new TupleType([Upper, Middle]), "m", "n");

        Assert.Equal([Named(shape, "a", "b").FullyQualifiedName, between.FullyQualifiedName],
            Normalize([between, Named(shape, "a", "b")]).Select(type => type.FullyQualifiedName));
        Assert.Equal([between, shape], Normalize([Named(shape, "a", "b"), between, Named(shape, "c", "d")]));
    }

    [Fact]
    public void EachConstituentIsComparedWithTheKeptOnesInOrderUntilOneMatches()
    {
        var compared = new List<(IMistType, IMistType)>();

        _ = UnionCanonicalization.Normalize([Upper, Lower, Upper, Lower], (seen, type) =>
        {
            compared.Add((seen, type));
            return ReferenceEquals(seen, type);
        });

        Assert.Equal([(Upper, Lower), (Upper, Upper), (Upper, Lower), (Lower, Lower)], compared);
    }

    [Fact]
    public void OnlyASingleConstituentIsBare()
    {
        Assert.Same(Upper, UnionCanonicalization.Bare([Upper]));
        Assert.Null(UnionCanonicalization.Bare([Upper, Lower]));
        Assert.Null(UnionCanonicalization.Bare([]));
    }

    [Fact]
    public void SubstitutionWithoutAnInternerReturnsTheSameCanonicalForms()
    {
        var parameter = new TypeParameter("T", 0, new Scope(null), Upper);
        var union = new UnionType([parameter, Upper]);

        Assert.Same(Upper, TypeSubstitution.ForParameters([parameter], [Upper]).Apply(union, interner: null));
        var widened = Assert.IsType<UnionType>(
            TypeSubstitution.ForParameters([parameter], [new UnionType([Lower, Middle])]).Apply(union, interner: null));
        Assert.Equal([Middle, Upper, Lower], widened.Constituents);
    }

    private static List<IMistType> Normalize(IReadOnlyList<IMistType> constituents)
    {
        return UnionCanonicalization.Normalize(constituents, TypeIdentity.DiffersAtMostInTupleNames);
    }

    private static NamedTupleType Named(TupleType shape, params string?[] names)
    {
        return new NamedTupleType(shape, names);
    }

    private static ClassType Type(string name)
    {
        return new ClassType(name, "Probe", new Scope(null), null, null);
    }
}