using Mist.Common.Diagnostics;
using Mist.ProgramModel;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

public sealed class RegexChainSelectionTests
{
    private const string Types = """
        public class Label
        {
            public Label() { }

            public static implicit operator Label(string text) { return new Label(); }
        }

        public class Pattern
        {
            public Pattern() { }

            public static implicit operator regex(Pattern p) { return `x+`; }
        }

        """;

    [Fact]
    [Trait("Tier", "4")]
    public void ARegexReachesADeclaredOperatorOnString_ThroughTheIntrinsicStep()
    {
        var conversion = Assert.IsType<ImplicitConversionExpression>(Initializer("Label label = pattern;"));

        Assert.Equal(WellKnownTypes.String.FullyQualifiedName, conversion.ParameterType?.FullyQualifiedName);
        Assert.Equal(WellKnownTypes.Regex.FullyQualifiedName, conversion.Operand.Type.FullyQualifiedName);
    }

    [Fact]
    [Trait("Tier", "4")]
    public void ADeclaredOperatorsRegexResultReachesAString_ThroughTheIntrinsicStep()
    {
        var conversion = Assert.IsType<ImplicitConversionExpression>(Initializer("string text = new Pattern();"));

        Assert.Equal(WellKnownTypes.Regex.FullyQualifiedName, conversion.Type.FullyQualifiedName);
        Assert.Equal(WellKnownTypes.String.FullyQualifiedName, conversion.TargetType.FullyQualifiedName);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AnExplicitRegexToStringCast_SelectsTheIntrinsicOperator()
    {
        var f = new BindingFragments();
        var regex = f.Built.Type("Regex");
        var text = f.Built.Type("String");
        var expected = HandBuiltModel.Conversion(regex, regex, text, isIntrinsic: true);
        _ = f.Local("pattern", regex);

        var cast = f.BindExpression<CastExpression>("(string)pattern");

        Assert.Same(expected, cast.Operator);
        Assert.Same(text, cast.Type);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AnOverloadTheRegexReachesThroughTheIntrinsicStep_IsApplicable()
    {
        var f = new BindingFragments();
        var types = new RegexConversionTypes(f.Built, HandBuiltModel.Enum("Priority", f.Built.Type("Int32")));
        var sink = f.DeclareClass("Sink");
        var integer = f.Built.Type("Int32");
        var modifiers = DeclarationFragments.Public with { IsStatic = true };
        var expected = new Method("Show", integer, [new Parameter("label", types.Label)], modifiers) { DeclaringType = sink };
        sink.MethodsList.Add(expected);
        sink.MethodsList.Add(new Method("Show", integer, [new Parameter("number", integer)], modifiers) { DeclaringType = sink });
        _ = f.Local("pattern", types.Regex);

        var invocation = f.BindExpression<InvocationExpression>("Sink.Show(pattern)");

        Assert.Same(expected, invocation.Method);
        var conversion = Assert.IsType<ImplicitConversionExpression>(Assert.Single(invocation.Arguments));
        Assert.Same(types.StringToLabel, conversion.Operator);
        Assert.Same(types.Regex, conversion.Operand.Type);
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("(Feet)pattern", "Probe.Meters")]
    [InlineData("(Grade)Priority.High", "Probe.Level")]
    public void ACastsOperandTakingItsOneDeclaredImplicit_IsRecordedAsThatConversion(string expression, string parameter)
    {
        var f = new BindingFragments();
        var types = new RegexConversionTypes(f.Built, f.DeclareEnum("Priority", "High", 6));
        foreach(var type in new[] { types.Regex, types.Feet, types.Grade })
        {
            f.Register(type);
        }

        _ = f.Local("pattern", types.Regex);

        var cast = f.BindExpression<CastExpression>(expression);
        var conversion = Assert.IsType<ImplicitConversionExpression>(cast.Operand);

        Assert.Equal(parameter, conversion.Type.FullyQualifiedName);
        Assert.Same(parameter == "Probe.Meters" ? types.StringToMeters : types.IntToLevel, conversion.Operator);
    }

    private static Expression? Initializer(string statement)
    {
        var model = StandardModelProbe.Build("var pattern = `ab+`; " + statement, out var diagnostics, Types);
        Assert.Empty(diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error));

        var run = Assert.IsType<ClassType>(model.TypesByFQN["Probe.Probe"]).MethodsList.Single(method => method.Name == "Run");

        return run.Body!.Statements.OfType<LocalDeclarationStatement>().Last().Initializer;
    }

}