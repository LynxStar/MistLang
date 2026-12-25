using Mist.Generated;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class FiniteCoverageProjectedAliasTests
{
    [Theory]
    [InlineData("Task")]
    [InlineData("ValueTask")]
    public void TypeTestNamingTheAliasedTypeCoversAProjectedClrTaskElement(string name)
    {
        var built = new HandBuiltModel();
        var node = HandBuiltModel.Node();
        var boolean = new StructType(WellKnownTypes.Boolean.Name, WellKnownTypes.Boolean.Namespace, null, null, null);
        var aliased = built.Interner.GetOrCreateConstructedType(built.Type($"{name}<>"), [built.Type("Void")]);
        var projected = new TypeAlias(name, "Standard", new Scope(null), null, DeclarationFragments.At<TypeAliasDeclarationNode>())
        {
            AliasedType = aliased,
        };
        var scrutinee = new TupleType([projected, boolean]);

        var missing = FiniteCoverage.Missing(scrutinee,
        [
            new TuplePattern(node,
            [
                new TypeTestPattern(node, aliased, binding: null),
                new ComparisonPattern(node, boolean, ComparisonKind.Equal, HandBuiltModel.Literal(boolean, true)),
            ], scrutinee, null, null),
        ]);

        Assert.Equal(["(_, false)"], missing);
    }
}