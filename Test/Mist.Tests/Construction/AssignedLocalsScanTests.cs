using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.Tests.Helpers;

namespace Mist.Tests.Construction;

[Trait("Tier", "2")]
public sealed class AssignedLocalsScanTests
{
    [Fact]
    public void ReadsDoNotInvalidateProof()
    {
        Assert.Empty(OperandFacts.AssignedNames(ParsedSyntax.Expression("d")));
    }

    [Fact]
    public void ARefCallExposesTheOriginalLocation()
    {
        var reference = ParsedSyntax.Parse("ref d", MistParser.WithPositions.ParseArgument);
        Assert.Contains("d", OperandFacts.AssignedNames(reference));
    }

    [Fact]
    public void ARefAliasExposesBothItsTargetAndWritesThroughTheAlias()
    {
        var alias = ParsedSyntax.Parse("ref Int32 alias = d;", MistParser.WithPositions.ParseVariableDeclarationStatement);
        Assert.Contains("d", OperandFacts.AssignedNames(alias));
        Assert.Contains("alias", OperandFacts.AssignedNames(ParsedSyntax.Expression("alias = other")));
    }

    [Fact]
    public void AWriteInANestedInitializerIsSeen()
    {
        var declaration = ParsedSyntax.Parse("var nested = d = other;", MistParser.WithPositions.ParseVariableDeclarationStatement);
        Assert.Contains("d", OperandFacts.AssignedNames(declaration));
    }

    [Fact]
    public void ALoopBackedgeWriteIsSeen()
    {
        var loop = ParsedSyntax.Parse("while (condition) { d = other; }", MistParser.WithPositions.ParseWhileStatement);
        Assert.Contains("d", OperandFacts.AssignedNames(loop));
    }

    [Fact]
    public void ABranchWriteIsSeen()
    {
        var branch = ParsedSyntax.Parse("if (condition) { d = other; }", MistParser.WithPositions.ParseIfStatement);
        Assert.Contains("d", OperandFacts.AssignedNames(branch));
    }
}