using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class RealPredicateBindingTests
{
    [Theory]
    [InlineData("Double", "<= 0.0", false, "Double", 0.0)]
    [InlineData("Double", "not > 0.0", true, "Double", 0.0)]
    [InlineData("Single", "<= 0.1f", false, "Single", 0.1f)]
    [InlineData("Single", "<= 0.1", false, "Double", 0.1)]
    [InlineData("Decimal", "<= 0.0m", false, "Decimal", "0")]
    [InlineData("Decimal", "not > 0.0m", true, "Decimal", "0")]
    public void AParameterPredicatePreservesItsDomainNegationAndBoundType(
        string domainName, string text, bool negated, string boundType, object expected)
    {
        var fragments = new BindingFragments();
        fragments.Register(fragments.Built.Type("Single"));
        fragments.Register(fragments.Built.Type("Decimal"));
        var domain = fragments.Built.Type(domainName);
        var source = ParsedSyntax.Parse(text, MistParser.WithPositions.ParseAndPattern);
        var refined = new RefinedType(domain, source);
        var parameter = new Parameter("value", refined);

        PredicateBinder.BindParameters([parameter], fragments.Scope, fragments.Builder);

        Assert.Empty(fragments.Diagnostics.ToImmutableArray());
        Assert.Same(domain, refined.BaseType);
        var predicate = negated ? Assert.IsType<NegatedPattern>(refined.Predicate).Operand : refined.Predicate;
        var comparison = Assert.IsType<ComparisonPattern>(predicate);
        Assert.Equal(negated ? ComparisonKind.GreaterThan : ComparisonKind.LessThanOrEqual, comparison.Kind);
        var bound = Assert.IsType<LiteralExpression>(comparison.Bound);
        Assert.Same(fragments.Built.Type(boundType), bound.Type);
        Assert.Equal(boundType == "Decimal" ? 0m : expected, bound.Value);
    }
}