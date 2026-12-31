using Mist.Common.Diagnostics;
using Mist.Common.Source;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

public sealed class UnionNonConstituentPatternTests
{
    [Fact]
    [Trait("Tier", "1")]
    public void ATypeNoConstituentHolds_IsAnError()
    {
        Assert.Equal("MIST0345", ProgramModelDiagnostics.PatternTypeNotAConstituent.Number.Value);
        Assert.Equal(DiagnosticSeverity.Error, ProgramModelDiagnostics.PatternTypeNotAConstituent.DefaultSeverity);
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("is")]
    [InlineData("switch")]
    public void ATypeNoConstituentHolds_IsReportedOnceAtThePatternsType(string form)
    {
        var f = Fixture();

        _ = Bind(f, form, "Boolean b");

        var diagnostic = Assert.Single(f.Diagnostics.ToImmutableArray());
        Assert.Equal("MIST0345", diagnostic.Number.Value);
        Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity);
        Assert.Equal("fragment.mist", diagnostic.Location.Path);
        var column = form == "switch" ? 12 : 6;
        Assert.Equal(new LinePositionSpan(new LinePosition(1, column), new LinePosition(1, column + "Boolean b".Length)), diagnostic.Position());
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("is")]
    [InlineData("switch")]
    public void AConstituentTypeTest_IsAdmittedAndNarrowsThroughIt(string form)
    {
        var f = Fixture();

        var bound = Bind(f, form, "Int32 n");

        Assert.Empty(f.Diagnostics.ToImmutableArray());
        var pattern = form == "is"
            ? Assert.IsType<IsPatternExpression>(bound).Pattern
            : Assert.Single(Assert.IsType<SwitchExpression>(bound).Arms).Pattern;
        Assert.Same(f.Built.Type("Int32"), Assert.IsType<TypeTestPattern>(pattern).Constituent);
    }

    private static BindingFragments Fixture()
    {
        var f = new BindingFragments();
        _ = f.Local("v", f.Built.Interner.GetOrCreateUnionType([f.Built.Type("Int32"), f.Built.Type("String")]));
        return f;
    }

    private static Expression Bind(BindingFragments f, string form, string pattern)
    {
        return form == "switch"
            ? PostfixBinder.BindPostfix(ParsedSyntax.Postfix($"v switch {{ {pattern} => v }}"), f.Binding, f.Builder)
            : ExpressionBinder.BindExpression(ParsedSyntax.Expression($"v is {pattern}"), f.Binding, f.Builder);
    }
}