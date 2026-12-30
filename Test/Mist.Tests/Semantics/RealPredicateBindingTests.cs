using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class RealPredicateBindingTests
{
    [Theory]
    [InlineData("if(single <= 0.1) { FloatTenth value = single; }", "single", "Single", "FloatTenth", "Single", "Double")]
    [InlineData("if(input >= 0.0 && input <= 1.0) { float narrowed = (float)input; FloatUnit value = narrowed; }", "input", "Double", "FloatUnit", "Single", "Double")]
    [InlineData("if(amount >= 0.0m && amount <= 1.0m) { double converted = (double)amount; Unit value = converted; }", "amount", "Decimal", "Unit", "Double", "Decimal")]
    public void AGuardedRealAssignmentRetainsItsBoundAndWrittenConversion(
        string text, string subjectName, string subjectType, string refinedName, string targetType, string boundType)
    {
        var f = new BindingFragments();
        var target = f.Built.Type(targetType);
        var numerical = f.Built.Type(boundType);
        var refined = HandBuiltModel.Refined(target, refinedName);
        f.Register(f.Built.Type("Single"));
        f.Register(f.Built.Type("Decimal"));
        f.Types.DeclareTopLevelType(refinedName, refined);
        var subject = Assert.IsType<LocalReferenceExpression>(f.Local(subjectName, f.Built.Type(subjectType)));

        var conditional = Assert.IsType<IfStatement>(StatementBinder.BindStatement(
            ParsedSyntax.Statement(text), f.Binding, f.Builder));

        Assert.Empty(f.Diagnostics.ToImmutableArray());
        var condition = Assert.IsType<BinaryExpression>(conditional.Condition);
        var assignment = Assert.IsType<LocalDeclarationStatement>(conditional.ThenBranch.Statements[^1]);
        Assert.Same(refined, assignment.Local.Type);
        var initializer = Assert.IsType<LocalReferenceExpression>(assignment.Initializer);
        if(conditional.ThenBranch.Statements.Count == 1)
        {
            Assert.Same(subject.Local, initializer.Local);
            checkBound(condition, BinaryOperatorKind.LessThanOrEqual, 0.1);
        }
        else
        {
            Assert.Equal(BinaryOperatorKind.LogicalAnd, condition.OperatorKind);
            checkBound(Assert.IsType<BinaryExpression>(condition.Left), BinaryOperatorKind.GreaterThanOrEqual, boundType == "Decimal" ? 0m : 0d);
            checkBound(Assert.IsType<BinaryExpression>(condition.Right), BinaryOperatorKind.LessThanOrEqual, boundType == "Decimal" ? 1m : 1d);
            var local = Assert.IsType<LocalDeclarationStatement>(conditional.ThenBranch.Statements[0]);
            Assert.Same(local.Local, initializer.Local);
            var cast = Assert.IsType<CastExpression>(local.Initializer);
            Assert.Same(target, cast.TargetType);
            Assert.Null(cast.Operator);
            Assert.Same(subject.Local, Assert.IsType<LocalReferenceExpression>(cast.Operand).Local);
        }

        void checkBound(BinaryExpression comparison, BinaryOperatorKind kind, object value)
        {
            Assert.Equal(kind, comparison.OperatorKind);
            Assert.Same(subject.Local, Assert.IsType<LocalReferenceExpression>(comparison.Left).Local);
            var bound = Assert.IsType<LiteralExpression>(comparison.Right);
            Assert.Same(numerical, bound.Type);
            Assert.Equal(value, bound.Value);
        }
    }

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