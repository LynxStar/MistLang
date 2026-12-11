using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model.Types;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class CastNestedFunctionPurityTests
{
    private readonly StructType integer = new("Int32", "Standard", null, null, null);
    private readonly StructType boolean = new("Boolean", "Standard", null, null, null);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AFunctionSignatureCannotGainAnUnstatedNestedPurePromise(bool inParameter)
    {
        var source = Containing(new FunctionType([integer], integer), inParameter);
        var target = Containing(new FunctionType([integer], integer, isPure: true), inParameter);

        Assert.True(CastAnalyzer.HidesPurity(source, target));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AnAlreadyStatedNestedPureSignatureDoesNotHidePurity(bool inParameter)
    {
        var source = Containing(new FunctionType([integer], integer, isPure: true), inParameter);
        var target = Containing(new FunctionType([integer], integer, isPure: true), inParameter);

        Assert.False(CastAnalyzer.HidesPurity(source, target));
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public void AStatedPurePromiseForADifferentSignatureDoesNotSupplyTheNestedPromise(bool inParameter, bool differentParameter)
    {
        var stated = differentParameter
            ? new FunctionType([boolean], integer, isPure: true)
            : new FunctionType([integer], boolean, isPure: true);
        var source = Containing(stated, inParameter);
        var target = Containing(new FunctionType([integer], integer, isPure: true), inParameter);

        Assert.True(CastAnalyzer.HidesPurity(source, target));
    }

    private FunctionType Containing(FunctionType nested, bool inParameter)
    {
        return inParameter
            ? new FunctionType([integer, nested], boolean)
            : new FunctionType([integer], nested);
    }
}