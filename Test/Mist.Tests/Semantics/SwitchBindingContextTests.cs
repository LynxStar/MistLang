using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class SwitchBindingContextTests
{
    private readonly BindingFragments f = new();

    public SwitchBindingContextTests()
    {
        _ = f.Local("n", f.Built.Type("Int32"));
    }

    [Theory]
    [InlineData("n switch { int i when i > 0 => i, _ => 0 }")]
    [InlineData("n switch { 1 => 0, (0, 0) => 1 }")]
    [InlineData("n switch { }")]
    public void TheEnclosingContextIsRestored(string text)
    {
        var target = f.Built.Type("Int64");
        IReadOnlyList<TypeResolution> elements = [new(target)];
        using var pushed = f.Binding.PushTargetType(target, isFailed: true, elements);
        using var operand = f.Binding.PushOperand(true);

        _ = Bind(text, out _);

        Assert.Same(f.Scope, f.Binding.Scope);
        Assert.Same(target, f.Binding.TargetType);
        Assert.True(f.Binding.TargetTypeIsFailed);
        Assert.Same(elements, f.Binding.TupleTargetElements);
        Assert.True(f.Binding.IsOperand);
    }

    [Theory]
    [InlineData(true, 0)]
    [InlineData(false, 2)]
    public void EachResultKeepsWhetherItsTargetFailed(bool isFailed, int reports)
    {
        using var pushed = f.Binding.PushTargetType(ErrorType.Instance, isFailed);

        _ = Bind("n switch { 1 => (x => x), _ => (x => x) }", out _);

        Assert.Equal(reports, f.Diagnostics.Admitted.Count);
    }

    [Theory]
    [InlineData("n switch { 1 => missing, _ => other }", null, "ErrorType", 2)]
    [InlineData("n switch { 1 => missing, _ => other }", "String", "String", 2)]
    [InlineData("""n switch { 1 => "one", _ => 2 }""", null, "ErrorType", 1)]
    public void AFailedSwitchRetainsItsUnconvertedArmsAtItsOwnNode(string text, string? target, string type, int reports)
    {
        IMistType? wanted = target is null ? null : f.Built.Type(target);
        using var pushed = f.Binding.PushTargetType(wanted);

        var error = Assert.IsType<ErrorExpression>(Bind(text, out var suffix));

        Assert.Same(suffix, error.Node);
        var retained = Assert.IsType<SwitchExpression>(Assert.Single(error.Children));
        Assert.Same(suffix, retained.Node);
        Assert.Same(type == "ErrorType" ? ErrorType.Instance : wanted, retained.Type);
        Assert.Equal([suffix.Arms!.SwitchArm, .. suffix.Arms.SwitchArms], retained.Arms.Select(arm => arm.Node));
        Assert.All(retained.Arms, arm => Assert.True(arm.Result is ErrorExpression or LiteralExpression));
        Assert.Equal(reports, f.Diagnostics.Admitted.Count);
    }

    [Fact]
    public void AGuardIgnoresTheTargetThatItsResultConvertsTo()
    {
        var target = new ResultModel().Result(f.Built.Type("Int32"), f.Built.Type("String"));
        using var pushed = f.Binding.PushTargetType(target);

        var bound = Assert.IsType<SwitchExpression>(Bind("n switch { int i when default => i, _ => n }", out _));

        _ = Assert.IsType<ErrorExpression>(bound.Arms[0].Guard);
        Assert.Same(target, bound.Type);
        Assert.All(bound.Arms, arm => Assert.Same(target, Assert.IsType<ResultConstructionExpression>(arm.Result).Type));
    }

    [Theory]
    [InlineData("_")]
    [InlineData("var rest")]
    public void AFailedResultScrutineeFailsEveryPatternInSilence(string last)
    {
        var result = new ResultModel().Result(f.Built.Type("Int32"), f.Built.Type("String"));
        _ = f.Local("r", result, failed: true);

        var bound = Assert.IsType<SwitchExpression>(Bind($"r switch {{ int i => 1, {last} => 2 }}", out _));

        Assert.True(PriorFailure.Of(bound.Scrutinee));
        Assert.True(bound.Arms[0].Pattern.IsFailed);
        Assert.Empty(f.Diagnostics.Admitted);
    }

    private Expression Bind(string text, out SwitchExpressionSuffixPostfixSuffixNode suffix)
    {
        var syntax = ParsedSyntax.Postfix(text);
        suffix = Assert.IsType<SwitchExpressionSuffixPostfixSuffixNode>(Assert.Single(syntax.Suffix));
        return PostfixBinder.BindPostfix(syntax, f.Binding, f.Builder);
    }
}