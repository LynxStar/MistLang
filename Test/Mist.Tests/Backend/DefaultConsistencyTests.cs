// Purity Requirement 12.1 and defaultability Requirement 6. A type with no default (an argument-taking
// constructor and no block) leaves its initializers as ordinary construction-time code.

using Mist.ProgramModel.Model.Expressions;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class DefaultConsistencyTests
{
    private readonly PuritySpecFragments fixture = new();

    private const string NotConsistent = "MIST0143";

    [Fact]
    public void InitializerAllocatingThroughAPureConstructorOfAPureType()
    {
        Assert.Empty(fixture.Initialized(PuritySpecFragments.Box(), "V", fixture.Vec()));
    }

    [Fact]
    public void InitializerAllocatingThroughAPureConstructor()
    {
        Assert.Empty(fixture.Initialized(PuritySpecFragments.Box(), "B", fixture.Bag()));
    }

    [Fact]
    public void InitializerAllocatingThroughAnInferredPureConstructor()
    {
        Assert.Empty(fixture.Initialized(PuritySpecFragments.Box(), "Q", fixture.Quiet()));
    }

    [Fact]
    public void InitializerReadingAReadonlyStatic()
    {
        Assert.Empty(fixture.Initialized(PuritySpecFragments.Box(), "N", PuritySpecFragments.StaticRead(fixture.Limit, 37)));
    }

    [Fact]
    public void InitializerAddingTwoLiterals()
    {
        Assert.Empty(fixture.Initialized(PuritySpecFragments.Box(), "N", fixture.Arithmetic(fixture.Number(1), BinaryOperatorKind.Add, fixture.Number(2))));
    }

    [Fact]
    public void InitializerOfAnArrayLiteral()
    {
        Assert.Empty(fixture.Initialized(PuritySpecFragments.Box(), "Xs", new ArrayLiteralExpression(PuritySpecFragments.Node(37), fixture.Integer, [fixture.Number(1), fixture.Number(2)], fixture.ArrayOfInt())));
    }

    [Fact]
    public void StructInitializerReadingAReadonlyStatic()
    {
        Assert.Empty(fixture.Initialized(PuritySpecFragments.Box(isStruct: true), "N", PuritySpecFragments.StaticRead(fixture.Limit, 37)));
    }

    [Fact]
    public void DefaultEntryReadingAReadonlyStatic()
    {
        Assert.Empty(fixture.Defaulted("N", PuritySpecFragments.StaticRead(fixture.Limit, 37)));
    }

    [Fact]
    public void DefaultEntryAllocatingThroughAPureConstructor()
    {
        Assert.Empty(fixture.Defaulted("V", fixture.Vec()));
    }

    [Fact]
    public void InitializerReadingAMutableStatic()
    {
        var finding = Assert.Single(fixture.Initialized(PuritySpecFragments.Box(), "N", PuritySpecFragments.StaticRead(fixture.Counter, 37)));

        Assert.Equal(NotConsistent, finding.Number.Value);
        Assert.Contains("\'N\'", finding.Message, StringComparison.Ordinal);
        Assert.Contains("Box", finding.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void InitializerAllocatingThroughAnImpureConstructor()
    {
        var finding = Assert.Single(fixture.Initialized(PuritySpecFragments.Box(), "L", fixture.Loud()));

        Assert.Equal(NotConsistent, finding.Number.Value);
        Assert.Contains("\'L\'", finding.Message, StringComparison.Ordinal);
        Assert.Contains("Box", finding.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void StructInitializerReadingAMutableStatic()
    {
        var finding = Assert.Single(fixture.Initialized(PuritySpecFragments.Box(isStruct: true), "N", PuritySpecFragments.StaticRead(fixture.Counter, 37)));

        Assert.Equal(NotConsistent, finding.Number.Value);
        Assert.Contains("\'N\'", finding.Message, StringComparison.Ordinal);
        Assert.Contains("Box", finding.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void PropertyInitializerReadingAMutableStatic()
    {
        var finding = Assert.Single(fixture.PropertyInitialized(PuritySpecFragments.StaticRead(fixture.Counter, 37)));

        Assert.Equal(NotConsistent, finding.Number.Value);
        Assert.Contains("\'N\'", finding.Message, StringComparison.Ordinal);
        Assert.Contains("Box", finding.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void DefaultEntryReadingAMutableStatic()
    {
        var finding = Assert.Single(fixture.Defaulted("N", PuritySpecFragments.StaticRead(fixture.Counter, 37)));

        Assert.Equal(NotConsistent, finding.Number.Value);
        Assert.Contains("\'N\'", finding.Message, StringComparison.Ordinal);
        Assert.Contains("Box", finding.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void DefaultEntryAllocatingThroughAnImpureConstructor()
    {
        var finding = Assert.Single(fixture.Defaulted("L", fixture.Loud()));

        Assert.Equal(NotConsistent, finding.Number.Value);
        Assert.Contains("\'L\'", finding.Message, StringComparison.Ordinal);
        Assert.Contains("Box", finding.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void InitializerOfATypeWithOnlyAnArgumentTakingConstructor()
    {
        Assert.Empty(fixture.Initialized(PuritySpecFragments.Box(), "N", PuritySpecFragments.StaticRead(fixture.Counter, 37), constructed: true));
    }

    [Fact]
    public void ImpureAllocationInAnInitializerOfATypeWithOnlyAnArgumentTakingConstructor()
    {
        Assert.Empty(fixture.Initialized(PuritySpecFragments.Box(), "L", fixture.Loud(), constructed: true));
    }

    [Fact]
    public void StructInitializerOfATypeWithOnlyAnArgumentTakingConstructor()
    {
        Assert.Empty(fixture.Initialized(PuritySpecFragments.Box(isStruct: true), "N", PuritySpecFragments.StaticRead(fixture.Counter, 37), constructed: true));
    }

    [Fact]
    public void StaticInitializerReadingAMutableStatic()
    {
        Assert.Empty(fixture.Initialized(PuritySpecFragments.Box(), "N", PuritySpecFragments.StaticRead(fixture.Counter, 37), isStatic: true));
    }
}