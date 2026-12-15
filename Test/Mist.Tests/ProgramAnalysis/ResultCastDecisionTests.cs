using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.HandBuiltModel;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class ResultCastDecisionTests
{
    private readonly ResultModel shapes = new();

    [Theory]
    [InlineData("success")]
    [InlineData("failure")]
    [InlineData("overlap")]
    [InlineData("incompatible")]
    public void AResultCastRequiresAnOrdinaryConversion(string payload)
    {
        var source = payload switch
        {
            "failure" => shapes.Text,
            "incompatible" => shapes.Boolean,
            _ => shapes.Integer,
        };
        var target = shapes.Result(shapes.Integer, payload == "overlap" ? shapes.Integer : shapes.Text);
        var operand = new LocalReferenceExpression(Node(), new LocalVariable("value", source));
        var cast = new CastExpression(Node(), operand, target, [], target);

        Assert.Equal("MIST0149", CastAnalyzer.Judge(cast, shapes.Built.Interner, CloneConversionRefusals.None)?.Number.Value);
    }

    [Fact]
    public void AnIdentityCastKeepsItsResult()
    {
        var target = shapes.Result(shapes.Integer, shapes.Text);
        var operand = new LocalReferenceExpression(Node(), new LocalVariable("value", target));
        var cast = new CastExpression(Node(), operand, target, [], target);

        Assert.Null(CastAnalyzer.Judge(cast, shapes.Built.Interner, CloneConversionRefusals.None));
    }

    [Fact]
    public void ASelectedCastToResultIsAdmittedEvenWhenTheOperandFitsAPayload()
    {
        var token = Class("Token");
        var target = shapes.Result(token, shapes.Text);
        var operation = Conversion(token, token, target, isImplicit: false);
        var operand = new LocalReferenceExpression(Node(), new LocalVariable("value", token));
        var cast = new CastExpression(Node(), operand, target, [new ConversionFunction(operation, token, target)], target);

        Assert.Null(CastAnalyzer.Judge(cast, shapes.Built.Interner, CloneConversionRefusals.None));
    }
}