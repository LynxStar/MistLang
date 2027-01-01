using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class RefLocalInitializerBindingTests
{
    [Theory]
    [InlineData("ref")]
    [InlineData("readonly ref")]
    public void ARefLocalWithoutAnInitializerIsRefusedOnceAndItsUsesAreNotBlamed(string written)
    {
        var f = new BindingFragments();
        var local = Bind(f, $"{written} Int32 r;");

        var diagnostic = Assert.Single(f.Diagnostics.ToImmutableArray());
        Assert.Equal("MIST0374", diagnostic.Number.Value);
        Assert.Contains("'r'", diagnostic.Message, StringComparison.Ordinal);
        Assert.True(local.IsRef);
        Assert.True(local.IsFailed);
    }

    [Fact]
    public void AnOrdinaryLocalWithoutAnInitializerIsDeclaredForLaterAssignment()
    {
        var f = new BindingFragments();

        var local = Bind(f, "Int32 r;");

        Assert.Empty(f.Diagnostics.ToImmutableArray());
        Assert.False(local.IsFailed);
    }

    private static LocalVariable Bind(BindingFragments f, string text)
    {
        var statement = ParsedSyntax.Statement(text);
        return Assert.IsType<LocalDeclarationStatement>(StatementBinder.BindStatement(statement, f.Binding, f.Builder)).Local;
    }
}