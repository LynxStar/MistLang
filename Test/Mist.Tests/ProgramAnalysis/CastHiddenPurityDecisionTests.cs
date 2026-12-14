using Mist.Generated;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class CastHiddenPurityDecisionTests
{
    private readonly StructType integer = new("Int32", "Standard", null, null, null);
    private readonly StructType boolean = new("Boolean", "Standard", null, null, null);
    private readonly ClassType box = new("Box<>", "Probe", null, null, null);

    public CastHiddenPurityDecisionTests()
    {
        box.TypeParametersList.Add(new TypeParameter("T", 0, box.Scope, box));
    }

    [Theory]
    [InlineData("tuple")]
    [InlineData("named-tuple")]
    [InlineData("constructed")]
    [InlineData("alias")]
    public void ACompositeTargetCannotGainAnUnstatedPurePromise(string shape)
    {
        var source = Composite(shape, new FunctionType([integer], integer), "Source");
        var target = Composite(shape, new FunctionType([integer], integer, isPure: true), "Target");

        Assert.True(CastAnalyzer.HidesPurity(source, target));
    }

    [Theory]
    [InlineData("tuple")]
    [InlineData("named-tuple")]
    [InlineData("constructed")]
    [InlineData("alias")]
    public void ACompositeTargetWithAnAlreadyStatedPurePromiseDoesNotHidePurity(string shape)
    {
        var source = Composite(shape, new FunctionType([integer], integer, isPure: true), "Source");
        var target = Composite(shape, new FunctionType([integer], integer, isPure: true), "Target");

        Assert.False(CastAnalyzer.HidesPurity(source, target));
    }

    [Fact]
    public void OneStatedPromiseDoesNotSupplyADifferentNestedPurePromise()
    {
        var stated = new FunctionType([integer], integer, isPure: true);
        var source = new TupleType([stated, new ConstructedType(box, [new FunctionType([integer], boolean)])]);
        var target = new TupleType([stated, new ConstructedType(box, [new FunctionType([integer], boolean, isPure: true)])]);

        Assert.True(CastAnalyzer.HidesPurity(source, target));
    }

    [Fact]
    public void ACompositeTargetThatDropsPurityDoesNotHideAPromise()
    {
        var source = new TupleType([integer, new FunctionType([integer], integer, isPure: true)]);
        var target = new TupleType([integer, new FunctionType([integer], integer)]);

        Assert.False(CastAnalyzer.HidesPurity(source, target));
    }

    private IMistType Composite(string shape, FunctionType function, string name)
    {
        return shape switch
        {
            "tuple" => new TupleType([integer, function]),
            "named-tuple" => new NamedTupleType(new TupleType([integer, function]), ["value", name]),
            "constructed" => new ConstructedType(box, [function]),
            "alias" => new TypeAlias(name, "Probe", null, null, new TypeAliasDeclarationNode()) { AliasedType = function },
            _ => throw new ArgumentOutOfRangeException(nameof(shape)),
        };
    }
}