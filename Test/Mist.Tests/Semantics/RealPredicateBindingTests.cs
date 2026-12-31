using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Construction.Types;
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
    [InlineData("if(single <= 0.1) { FloatTenth value = single; }", "float single", "Single", "FloatTenth", "Single", "Double")]
    [InlineData("if(input >= 0.0 && input <= 1.0) { float narrowed = (float)input; FloatUnit value = narrowed; }", "double input", "Double", "FloatUnit", "Single", "Double")]
    [InlineData("if(amount >= 0.0m && amount <= 1.0m) { double converted = (double)amount; Unit value = converted; }", "decimal amount", "Decimal", "Unit", "Double", "Decimal")]
    public void AGuardedRealAssignmentRetainsItsBoundAndWrittenConversion(
        string text, string parameter, string subjectType, string refinedName, string targetType, string boundType)
    {
        var f = new BindingFragments();
        var target = f.Built.Type(targetType);
        var numerical = f.Built.Type(boundType);
        var refined = HandBuiltModel.Refined(target, refinedName);
        f.Register(f.Built.Type("Single"));
        f.Register(f.Built.Type("Decimal"));
        f.Types.DeclareTopLevelType(refinedName, refined);
        var owner = f.BuildClass("RealCases", $"public class RealCases {{ public static void Check({parameter}) {{ {text} }} }}");
        var method = Assert.Single(owner.MethodsList);
        var subject = Assert.Single(method.ParametersList);
        Assert.True(method.Modifiers.IsStatic);
        Assert.Same(f.Built.Type(subjectType), subject.Type);

        BodyBinder.BindDelegate(method, f.Builder);

        Assert.Empty(f.Diagnostics.ToImmutableArray());
        var conditional = Assert.IsType<IfStatement>(Assert.Single(method.Body!.Statements));
        var condition = Assert.IsType<BinaryExpression>(conditional.Condition);
        var assignment = Assert.IsType<LocalDeclarationStatement>(conditional.ThenBranch.Statements[^1]);
        Assert.Same(refined, assignment.Local.Type);
        var initializer = Assert.IsType<LocalReferenceExpression>(assignment.Initializer);
        if(conditional.ThenBranch.Statements.Count == 1)
        {
            Assert.Same(subject, initializer.Local.Parameter);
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
            Assert.Same(target, cast.Type);
            Assert.Same(target, cast.TargetType);
            Assert.Null(cast.Operator);
            Assert.Same(subject, Assert.IsType<LocalReferenceExpression>(cast.Operand).Local.Parameter);
        }

        void checkBound(BinaryExpression comparison, BinaryOperatorKind kind, object value)
        {
            Assert.Equal(kind, comparison.OperatorKind);
            Assert.Same(subject, Assert.IsType<LocalReferenceExpression>(comparison.Left).Local.Parameter);
            var bound = Assert.IsType<LiteralExpression>(comparison.Right);
            Assert.Same(numerical, bound.Type);
            Assert.Equal(value, bound.Value);
        }
    }

    [Theory]
    [InlineData("type FloatTenth = float <= 0.1;", "FloatTenth", "Single", "Double", 0.1, false)]
    [InlineData("type FloatUnit = float >= 0.0f and <= 1.0f;", "FloatUnit", "Single", "Single", 1.0f, true)]
    [InlineData("type Unit = double >= 0.0 and <= 1.0;", "Unit", "Double", "Double", 1.0, true)]
    public void AWrittenRealRefinementRetainsItsDomainAndTypedConstants(
        string text, string name, string domain, string boundType, object upper, bool interval)
    {
        var f = new BindingFragments();
        f.Register(f.Built.Type("Single"));
        var declaration = ParsedSyntax.Parse(text, MistParser.WithPositions.ParseTypeAliasDeclaration);
        var alias = new TypeAlias(name, "Probe", f.Types, null, declaration);

        new TypeAliasBuilder(f.Builder, f.Builder.Resolver).Build(alias);
        var refinement = Assert.IsType<RefinedType>(alias.AliasedType);
        Assert.Same(f.Built.Type(domain), refinement.BaseType);
        var pattern = PatternBinder.BindRefinement(refinement, f.Binding, f.Builder);

        Assert.Empty(f.Diagnostics.ToImmutableArray());
        if(interval)
        {
            var conjunction = Assert.IsType<ConjunctionPattern>(pattern);
            Assert.Collection(conjunction.Operands,
                lower => check(lower, ComparisonKind.GreaterThanOrEqual, boundType == "Single" ? (object)0.0f : 0.0),
                limit => check(limit, ComparisonKind.LessThanOrEqual, upper));
        }
        else
        {
            check(pattern, ComparisonKind.LessThanOrEqual, upper);
        }

        void check(Pattern? bound, ComparisonKind kind, object expected)
        {
            var comparison = Assert.IsType<ComparisonPattern>(bound);
            Assert.Equal(kind, comparison.Kind);
            var literal = Assert.IsType<LiteralExpression>(comparison.Bound);
            Assert.Same(f.Built.Type(boundType), literal.Type);
            Assert.Equal(expected, literal.Value);
        }
    }

    [Theory]
    [InlineData("double", "Double", "<= 0.0", false, "Double", 0.0, "not > 0.0", true, "Double", 0.0)]
    [InlineData("double", "Double", "not > 0.0", true, "Double", 0.0, "<= 0.0", false, "Double", 0.0)]
    [InlineData("float", "Single", "<= 0.1f", false, "Single", 0.1f, "<= 0.1", false, "Double", 0.1)]
    [InlineData("decimal", "Decimal", "not > 0.0m", true, "Decimal", "0", "<= 0.0m", false, "Decimal", "0")]
    public void TheDeclaredWhereClausesAttachToEachMethodsParameter(
        string keyword, string domainName,
        string promised, bool promisedNegated, string promisedBoundType, object promisedBound,
        string demanded, bool demandedNegated, string demandedBoundType, object demandedBound)
    {
        var f = new BindingFragments();
        f.Register(f.Built.Type("Single"));
        f.Register(f.Built.Type("Decimal"));
        var domain = f.Built.Type(domainName);
        var contractNode = ParsedSyntax.Parse(
            $"public abstract IRealContract {{ {keyword} Keep({keyword} value) where value {promised}; }}",
            MistParser.WithPositions.ParseTypeDeclaration);
        var implementationNode = ParsedSyntax.Parse(
            $"public class RealImplementation : IRealContract {{ public {keyword} Keep({keyword} value) where value {demanded} {{ return value; }} }}",
            MistParser.WithPositions.ParseTypeDeclaration);
        var contract = new AbstractType("IRealContract", "Probe", f.Types, null, contractNode);
        var implementation = new ClassType("RealImplementation", "Probe", f.Types, null, implementationNode);
        f.Register(contract);
        new AbstractTypeBuilder(f.Builder, f.Builder.Resolver).Build(contract);
        new ConcreteTypeBuilder(f.Builder, f.Builder.Resolver).Build(implementation);

        var signature = Assert.Single(contract.MethodsList);
        var method = Assert.Single(implementation.MethodsList);
        Assert.Same(contract, Assert.Single(implementation.BaseAbstractTypes));
        var promisedParameter = check(signature, promisedNegated, promisedBoundType, promisedBound);
        var demandedParameter = check(method, demandedNegated, demandedBoundType, demandedBound);
        Assert.NotSame(promisedParameter.Type, demandedParameter.Type);

        BodyBinder.BindDelegate(method, f.Builder);

        Assert.Empty(f.Diagnostics.ToImmutableArray());
        var returned = Assert.IsType<ReturnStatement>(Assert.Single(method.Body!.Statements));
        Assert.Same(domain, returned.TargetType);
        var value = Assert.IsType<LocalReferenceExpression>(returned.Value);
        Assert.Same(demandedParameter, value.Local.Parameter);
        Assert.Same(demandedParameter.Type, value.Type);

        Parameter check(Method member, bool negated, string boundType, object expected)
        {
            Assert.Equal("Keep", member.Name);
            Assert.Same(domain, member.ReturnType);
            var parameter = Assert.Single(member.ParametersList);
            Assert.Equal("value", parameter.Name);
            var refined = Assert.IsType<RefinedType>(parameter.Type);
            Assert.Same(domain, refined.BaseType);
            PredicateBinder.BindParameters([parameter], member.Scope!, f.Builder);
            var predicate = negated ? Assert.IsType<NegatedPattern>(refined.Predicate).Operand : refined.Predicate;
            var comparison = Assert.IsType<ComparisonPattern>(predicate);
            Assert.Equal(negated ? ComparisonKind.GreaterThan : ComparisonKind.LessThanOrEqual, comparison.Kind);
            var bound = Assert.IsType<LiteralExpression>(comparison.Bound);
            Assert.Same(f.Built.Type(boundType), bound.Type);
            Assert.Equal(boundType == "Decimal" ? 0m : expected, bound.Value);
            return parameter;
        }
    }
}