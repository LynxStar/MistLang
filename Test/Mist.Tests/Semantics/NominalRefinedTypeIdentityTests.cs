using Mist.Generated;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "1")]
public sealed class NominalRefinedTypeIdentityTests
{
    [Fact]
    public void NamedRefinementsWithTheSamePredicateHaveDistinctDeclarations()
    {
        var boolean = new ClassType("Boolean", "Standard", new Scope(null), null, null);
        var source = ParsedSyntax.Parse("type First = bool true;\ntype Second = bool true;",
            MistParser.WithPositions.ParseCompilationUnit, "refinements.mist");
        var types = source.GetTypes();
        var firstPredicate = ((TypeAliasTypeTypeDeclarationNode)types[0]).TypeAliasDeclaration.Type.First.Refinement!;
        var secondPredicate = ((TypeAliasTypeTypeDeclarationNode)types[1]).TypeAliasDeclaration.Type.First.Refinement!;

        var first = TypeInterner.CreateRefinedType(boolean, firstPredicate, "First");
        var second = TypeInterner.CreateRefinedType(boolean, secondPredicate, "Second");

        Assert.NotSame(first.Declaration, second.Declaration);
    }
}