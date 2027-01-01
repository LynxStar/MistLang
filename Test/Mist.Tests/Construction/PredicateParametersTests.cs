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
        Assert.Same(alias.TypeParametersList[0], Assert.Single(PredicateParameters.Of(Predicate("< N"), alias)));
        Assert.Same(owner.TypeParametersList[1], Assert.Single(PredicateParameters.Of(Predicate("< Max"), alias)));
    }

    [Theory]
    [InlineData("T")]
    [InlineData("Missing")]
    public void ABoundNamingAnythingElse_ReadsNothing(string name)
    {
        Assert.Empty(PredicateParameters.Of(Predicate($"< {name}"), alias));
    }

    [Fact]
    public void EveryOperandIsRead_ThroughNegationAndGrouping()
    {
        var predicate = Predicate("< Max and not (< N)");

        Assert.Equal([owner.TypeParametersList[1], alias.TypeParametersList[0]], PredicateParameters.Of(predicate, alias));
    }

    [Fact]
    public void ABoundComputedFromTheParameter_ReadsNothing()
    {
        Assert.Empty(PredicateParameters.Of(Predicate("< -N"), alias));
        Assert.Empty(PredicateParameters.Of(Predicate("< !N"), alias));
        Assert.Empty(PredicateParameters.Of(Predicate("< ^N"), alias));
        Assert.Empty(PredicateParameters.Of(Predicate("< await N"), alias));
    }

    [Fact]
    public void AParenthesizedName_IsStillTheName()
    {
        Assert.Same(alias.TypeParametersList[0], Assert.Single(PredicateParameters.Of(Predicate("< (N)"), alias)));
    }

    private static TypeParameter Dependent(string name, MistType declaring)
    {
        return new TypeParameter(name, 0, declaring.Scope, declaring) { IsDependent = true };
    }

    private static AndPatternNode Predicate(string text)
    {
        return ParsedSyntax.Parse(text, MistParser.WithPositions.ParseAndPattern);
    }
}