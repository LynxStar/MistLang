// Tier 2 (Functional): two contracts the purity spec states and no single body can be trusted to keep --
// Requirement 8.4, an abstract member's declared promise binds every implementation in the program, and
// Requirement 16.5 met at a runtime type test: the promise is erased on emission, so `is`, `as` and a
// cast against a pure function type cannot tell a pure value from a plain one and are refused unless the
// static type already answers. Each rule judges a hand-built fragment.

using Mist.ProgramModel.Model.Expressions;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class PurityContractTests
{
    private readonly PuritySpecFragments fixture = new();

    private const string ContractNotMet = "MIST0144";
    private const string Untestable = "MIST0145";
    private const string NoConversion = "MIST0149";

    [Fact]
    public void PureSlotAnsweredByAMethodReadingAMutableStatic()
    {
        var finding = Assert.Single(fixture.ShapeSlot(PuritySpecFragments.Public, PuritySpecFragments.Returning(PuritySpecFragments.StaticRead(fixture.Counter))));

        Assert.Equal(ContractNotMet, finding.Number.Value);
        Assert.Contains("Area", finding.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void PureSlotAnsweredByAReadonlyMethodReadingAMutableStatic()
    {
        var finding = Assert.Single(fixture.ShapeSlot(PuritySpecFragments.Readonly, PuritySpecFragments.Returning(PuritySpecFragments.StaticRead(fixture.Counter))));

        Assert.Equal(ContractNotMet, finding.Number.Value);
        Assert.Contains("Area", finding.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void LocalSlotAnsweredByAMethodWritingAStatic()
    {
        var finding = Assert.Single(fixture.SinkSlot(PuritySpecFragments.Public, (_, n) => HandBuiltModel.Block(PuritySpecFragments.Set(PuritySpecFragments.StaticRead(fixture.Counter), PuritySpecFragments.Ref(n)))));

        Assert.Equal(ContractNotMet, finding.Number.Value);
        Assert.Contains("Add", finding.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void PureSlotAnsweredByAnUnmarkedMethodReturningALiteral()
    {
        Assert.Empty(fixture.ShapeSlot(PuritySpecFragments.Public, PuritySpecFragments.Returning(fixture.Number(4))));
    }

    [Fact]
    public void PureSlotAnsweredByAPureMethodReadingAReadonlyStatic()
    {
        Assert.Empty(fixture.ShapeSlot(PuritySpecFragments.Pure, PuritySpecFragments.Returning(PuritySpecFragments.StaticRead(fixture.Limit))));
    }

    [Fact]
    public void LocalSlotAnsweredByAMethodWritingItsOwnField()
    {
        Assert.Empty(fixture.SinkSlot(PuritySpecFragments.Public, (count, n) => HandBuiltModel.Block(PuritySpecFragments.Set(PuritySpecFragments.Own(count), fixture.Arithmetic(PuritySpecFragments.Own(count), BinaryOperatorKind.Add, PuritySpecFragments.Ref(n))))));
    }

    [Fact]
    public void LocalSlotAnsweredByAPureMethodWithAnEmptyBody()
    {
        Assert.Empty(fixture.SinkSlot(PuritySpecFragments.Pure, (_, _) => HandBuiltModel.Block()));
    }

    [Fact]
    public void PlainFunctionInAnObjectTestedForAPureFunctionType()
    {
        var finding = Assert.Single(fixture.TestedAgainstAPureFunctionType());

        Assert.Equal(Untestable, finding.Number.Value);
        Assert.Contains("pure func<", finding.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void PlainFunctionInAnObjectConvertedAsAPureFunctionType()
    {
        var finding = Assert.Single(fixture.ConvertedAsAPureFunctionType());

        Assert.Equal(Untestable, finding.Number.Value);
        Assert.Contains("pure func<", finding.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ACastToAPureFunctionType_IsRefusedAsHavingNoConversion()
    {
        var finding = Assert.Single(fixture.CastToAPureFunctionType());

        Assert.Equal(NoConversion, finding.Number.Value);
        Assert.Contains("pure func<", finding.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ATypeTestTheStaticTypeAlreadyAnswers_IsAdmitted()
    {
        Assert.Empty(fixture.TestedForItsOwnType());
    }
}