using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

public sealed class RegexChainAdmissionTests
{
    [Theory]
    [Trait("Tier", "2")]
    [InlineData("Label label = pattern;")]
    [InlineData("string text = new Pattern();")]
    [InlineData("var shown = Sink.Show(pattern);")]
    public void AConversionBesideTheIntrinsicStep_IsAdmittedAtItsSlot(string site)
    {
        var types = Types();
        var (value, target, selected) = site == "string text = new Pattern();"
            ? (HandBuiltModel.Literal(types.Pattern), types.String, types.PatternToRegex)
            : (HandBuiltModel.Literal(types.Regex), types.Label, types.StringToLabel);
        var converted = Wrap(value, target, selected);

        var root = site == "var shown = Sink.Show(pattern);"
            ? new LocalDeclarationStatement(new LocalVariable("shown", types.Model.Type("Int32")), Invoke(types, converted))
            : new LocalDeclarationStatement(new LocalVariable("result", target), converted);

        Assert.Empty(types.Model.Analyze(new AssignabilityAnalyzer(), root));
        Assert.Null(Assignability.Judge(value, selected.SourceParameter.Type, types.Model.Interner));
        Assert.Null(Assignability.Judge(converted, target, types.Model.Interner));
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("var feet = (Feet)pattern;")]
    [InlineData("var grade = (Grade)Priority.High;")]
    [InlineData("var plain = (string)pattern;")]
    public void AConversionBesideTheIntrinsicStep_IsAdmittedAtItsCast(string site)
    {
        var types = Types();
        var pattern = HandBuiltModel.Literal(types.Regex);
        var rank = HandBuiltModel.Literal(types.Priority, 6L);
        var cast = site switch
        {
            "var feet = (Feet)pattern;" => Cast(Wrap(pattern, types.Meters, types.StringToMeters), types.MetersToFeet),
            "var grade = (Grade)Priority.High;" => Cast(Wrap(rank, types.Level, types.IntToLevel), types.LevelToGrade),
            _ => Cast(pattern, types.RegexToString),
        };

        Assert.Null(CastAnalyzer.Judge(cast, types.Model.Interner, CloneConversionRefusals.None));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AnImplicitSiteACastWouldReachThroughTheIntrinsicStep_SaysACastExists()
    {
        var types = Types();

        var value = HandBuiltModel.Literal(types.Regex, offset: 11);
        var local = new LocalDeclarationStatement(new LocalVariable("needsCast", types.Feet), value);

        var finding = Assert.Single(types.Model.Analyze(new AssignabilityAnalyzer(), local));

        Assert.Equal("MIST0158", finding.Number.Value);
        Assert.Equal(11, Assert.IsType<SourceRange>(finding.Location).Offset);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AChainNeedingTwoDeclaredConversions_IsStillRefused()
    {
        var types = Types();

        var value = HandBuiltModel.Literal(types.Pattern, offset: 7);
        var local = new LocalDeclarationStatement(new LocalVariable("twice", types.Label), value);

        var finding = Assert.Single(types.Model.Analyze(new AssignabilityAnalyzer(), local));

        Assert.Equal(DiagnosticSeverity.Error, finding.Severity);
        Assert.Equal(7, Assert.IsType<SourceRange>(finding.Location).Offset);
    }

    private static RegexConversionTypes Types()
    {
        var model = new HandBuiltModel();
        return new RegexConversionTypes(model, HandBuiltModel.Enum("Priority", model.Type("Int32")));
    }

    private static InvocationExpression Invoke(RegexConversionTypes types, Expression argument)
    {
        var owner = HandBuiltModel.Class("Sink");
        var integer = types.Model.Type("Int32");
        var method = new Method("Show", integer, [new Parameter("label", types.Label)], DeclarationFragments.Public with { IsStatic = true })
        {
            DeclaringType = owner,
        };
        var callee = new MethodReferenceExpression(HandBuiltModel.Node(), method, []);
        return new InvocationExpression(callee.Node, callee, [argument], integer, method, [types.Label]);
    }

    private static ImplicitConversionExpression Wrap(Expression value, IMistType target, CastOperator selected)
    {
        return new ImplicitConversionExpression(value.Node, value, target, [Function(selected)]);
    }

    private static CastExpression Cast(Expression value, CastOperator selected)
    {
        return new CastExpression(value.Node, value, selected.TargetType, [Function(selected)], selected.TargetType);
    }

    private static ConversionFunction Function(CastOperator selected)
    {
        return new ConversionFunction(selected, selected.SourceParameter.Type, selected.TargetType);
    }
}