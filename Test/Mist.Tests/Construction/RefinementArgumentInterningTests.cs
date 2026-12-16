using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Construction;

/// <summary>
/// A differing slot is absent because
/// <see cref="RuntimeDependentValues.RefinementClosingDomainTests.ClosingsOfDifferentSlotsReadTheirOwnWhereClauses"/>
/// already pins it through the interner its caller uses.
/// </summary>
[Trait("Tier", "1")]
public sealed class RefinementArgumentInterningTests
{
    private readonly TypeInterner interner = new();
    private readonly ClassType integer = HandBuiltModel.Class("Int32");

    [Fact]
    public void ClosingsThatDifferOnlyInContractAreDistinctArguments()
    {
        var range = HandBuiltModel.Refined(integer, "Range");
        var contract = HandBuiltModel.Refined(integer, "ZeroOrPositive");

        var bare = interner.GetOrCreateRefinement(integer, range, contract: null);
        var narrowed = interner.GetOrCreateRefinement(integer, range, contract);

        Assert.NotSame(bare, narrowed);
        Assert.Null(bare.Contract);
        Assert.Same(contract, narrowed.Contract);
        Assert.Same(narrowed, interner.GetOrCreateRefinement(integer, range, contract));
    }

    [Fact]
    public void ClosingsOfNamesakeRefinementsAreDistinctArguments()
    {
        var range = HandBuiltModel.Refined(integer, "Range");
        var namesake = HandBuiltModel.Refined(integer, "Range");

        var first = interner.GetOrCreateRefinement(integer, range, contract: null);
        var second = interner.GetOrCreateRefinement(integer, namesake, contract: null);

        Assert.NotSame(first, second);
        Assert.Same(namesake, second.Refinement);
        Assert.Same(first, interner.GetOrCreateRefinement(integer, range, contract: null));
    }

    [Fact]
    public void ClosingsOverNamesakeDomainsAreDistinctArguments()
    {
        var namesake = HandBuiltModel.Class("Int32");
        var range = HandBuiltModel.Refined(integer, "Range");

        var first = interner.GetOrCreateRefinement(integer, range, contract: null);
        var second = interner.GetOrCreateRefinement(namesake, range, contract: null);

        Assert.NotSame(first, second);
        Assert.Same(namesake, second.Domain);
        Assert.Same(first, interner.GetOrCreateRefinement(integer, range, contract: null));
    }
}