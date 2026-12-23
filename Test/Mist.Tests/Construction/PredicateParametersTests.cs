using Mist.Generated;
using Mist.ProgramModel.Construction.Types;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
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

    private static TypeParameter Dependent(string name, MistType declaring)
    {
        return new TypeParameter(name, 0, declaring.Scope, declaring) { IsDependent = true };
    }

    private static LessThanRelationalPatternPrimaryPatternNode Below(string name)
    {
        var identifier = BindingFragments.At<IdentifierExpressionPrimaryNode>();
        identifier.Name = BindingFragments.Token(name);
        return new LessThanRelationalPatternPrimaryPatternNode
        {
            Constant = ((AssignmentFormExpressionNode)BindingFragments.Expression(identifier)).Assignment.Target,
        };
    }

    private static AndPatternNode Predicate(PrimaryPatternNode primary)
    {
        return new AndPatternNode { Left = new DirectPatternUnaryPatternNode { Primary = primary } };
    }
}