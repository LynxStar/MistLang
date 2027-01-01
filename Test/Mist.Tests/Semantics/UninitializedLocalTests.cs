using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

/// <summary>
/// Whether the local holds a value before a read is
/// <see cref="ProgramAnalysis.Rules.DefiniteAssignmentAnalyzer"/>'s to judge.
/// </summary>
[Trait("Tier", "2")]
public sealed class UninitializedLocalTests
{
    private readonly BindingFragments f = new();

    private const string DeclaredThenAssignedOnBothBranches =
        "int category; if (1 > 0) { category = 1; } else { category = 0; } var used = category;";

    [Fact]
    public void AnUninitializedDeclarationBindsAndItsUsesResolve()
    {
        var block = f.BindStatements(DeclaredThenAssignedOnBothBranches);
        var declaration = Assert.IsType<LocalDeclarationStatement>(block.Statements[0]);
        var used = Assert.IsType<LocalDeclarationStatement>(block.Statements[2]);

        Assert.Same(declaration.Local, Assert.IsType<LocalReferenceExpression>(used.Initializer).Local);
        Assert.Empty(f.Errors());
    }

    [Fact]
    public void TheLocalIsDeclaredWithNoInitializer()
    {
        var declaration = f.BindStatements(DeclaredThenAssignedOnBothBranches)
            .Statements.OfType<LocalDeclarationStatement>().First();

        Assert.Equal("category", declaration.Local.Name);
        Assert.Null(declaration.Initializer);
    }
}