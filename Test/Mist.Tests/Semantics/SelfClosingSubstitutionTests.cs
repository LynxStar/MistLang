using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "1")]
public sealed class SelfClosingSubstitutionTests
{
    private readonly HandBuiltModel built = new();
    private readonly TypeParameter first = new("K", 0, new Scope(null), null);
    private readonly TypeParameter second = new("V", 1, new Scope(null), null);

    [Fact]
    public void ASettledSwap_LeavesWhatItHasClosed()
    {
        var swap = TypeSubstitution.ForParameters([first, second], [second, first]).Settled();

        var closed = swap.Apply(new TupleType([first, second]), interner: null);

        Assert.Equal("(V, K)", closed.Name);
        Assert.Same(closed, swap.Apply(closed, interner: null));
    }

    [Fact]
    public void ASettledClosingOverItsOwnParameter_GrowsOnce()
    {
        var growing = TypeSubstitution.ForParameters([first], [new TupleType([first, built.Type("Int32")])]).Settled();

        var closed = Assert.IsType<TupleType>(growing.Apply(first, interner: null));

        Assert.Same(first, Assert.IsType<SettledParameter>(closed.ElementTypes[0]).Written);
        Assert.Same(closed, growing.Apply(closed, interner: null));
    }

    [Fact]
    public void AnotherSubstitution_ClosesWhatASettledOneLeft()
    {
        var swap = TypeSubstitution.ForParameters([first, second], [second, first]).Settled();
        IMistType integer = built.Type("Int32");

        Assert.Same(integer, TypeSubstitution.ForParameters([second], [integer]).Apply(swap.Apply(first, interner: null), interner: null));
    }

    [Fact]
    public void AClosingThatNamesNoneOfItsParameters_IsUnchanged()
    {
        var closing = TypeSubstitution.ForParameters([first, second], [first, built.Type("Int32")]);

        Assert.Same(closing, closing.Settled());
    }
}