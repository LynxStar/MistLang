using Mist.Generated;
using Mist.ProgramModel.Construction.Types;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Generators;
using Mist.Tests.Helpers;

namespace Mist.Tests.Construction;

[Trait("Tier", "1")]
public sealed class PredicateParametersTests
{
    private readonly ClassType owner = HandBuiltModel.Class("Grid<>");
    private readonly TypeAlias alias;

    public PredicateParametersTests()
    {
        alias = new TypeAlias("Within<>", "Probe", new Scope(null), owner, new TypeAliasDeclarationNode());
        owner.TypeParametersList.Add(Dependent("N", owner));
        owner.TypeParametersList.Add(Dependent("Max", owner));
        alias.TypeParametersList.Add(Dependent("N", alias));
        alias.TypeParametersList.Add(new TypeParameter("T", 1, alias.Scope, alias));
    }

    [Fact]
    public void ABoundNamingADependentParameter_ReadsTheNearestDeclaration()
    {
        Assert.Same(alias.TypeParametersList[0], Assert.Single(PredicateParameters.Of(Predicate(Below("N")), alias)));
        Assert.Same(owner.TypeParametersList[1], Assert.Single(PredicateParameters.Of(Predicate(Below("Max")), alias)));
    }

    [Theory]
    [InlineData("T")]
    [InlineData("Missing")]
    public void ABoundNamingAnythingElse_ReadsNothing(string name)
    {
        Assert.Empty(PredicateParameters.Of(Predicate(Below(name)), alias));
    }

    [Fact]
    public void EveryOperandIsRead_ThroughNegationAndGrouping()
    {
        var grouped = new ParenthesizedPatternPrimaryPatternNode
        {
            Inner = new PatternNode { OrPattern = new OrPatternNode { Left = Predicate(Below("N")) } },
        };
        var predicate = Predicate(Below("Max"));
        predicate.UnaryPatterns = [new NotPatternUnaryPatternNode { Operand = grouped }];

        Assert.Equal([owner.TypeParametersList[1], alias.TypeParametersList[0]], PredicateParameters.Of(predicate, alias));
    }

    [Fact]
    public void ABoundComputedFromTheParameter_ReadsNothing()
    {
        var name = MistAstGenerator.ExtractUnary(BindingFragments.Expression(BindingFragments.Identifier("N")));

        Assert.Empty(PredicateParameters.Of(Predicate(Below(BindingFragments.Expression(new NegateUnaryNode { Operand = name }))), alias));
        Assert.Empty(PredicateParameters.Of(Predicate(Below(BindingFragments.Expression(new LogicalNotUnaryNode { Operand = name }))), alias));
        Assert.Empty(PredicateParameters.Of(Predicate(Below(BindingFragments.Expression(new FromEndExpressionUnaryNode { Operand = name }))), alias));
        Assert.Empty(PredicateParameters.Of(Predicate(Below(BindingFragments.Expression(new AwaitExpressionUnaryNode { Operand = name }))), alias));
    }

    [Fact]
    public void AParenthesizedName_IsStillTheName()
    {
        var grouped = BindingFragments.Expression(new ParenthesizedExpressionPrimaryNode { Inner = BindingFragments.Expression(BindingFragments.Identifier("N")) });

        Assert.Same(alias.TypeParametersList[0], Assert.Single(PredicateParameters.Of(Predicate(Below(grouped)), alias)));
    }

    private static TypeParameter Dependent(string name, MistType declaring)
    {
        return new TypeParameter(name, 0, declaring.Scope, declaring) { IsDependent = true };
    }

    private static LessThanRelationalPatternPrimaryPatternNode Below(string name)
    {
        return Below(BindingFragments.Expression(BindingFragments.Identifier(name)));
    }

    private static LessThanRelationalPatternPrimaryPatternNode Below(ExpressionNode bound)
    {
        return new LessThanRelationalPatternPrimaryPatternNode { Constant = BitwiseSyntax.Bound(((AssignmentFormExpressionNode)bound).Assignment.Target) };
    }

    private static AndPatternNode Predicate(PrimaryPatternNode primary)
    {
        return new AndPatternNode { Left = new DirectPatternUnaryPatternNode { Primary = primary } };
    }
}