using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class ReadonlyBlockTests
{
    private readonly BindingFragments f = new();

    private Block NestedBlockIn(string statement)
    {
        return Assert.IsType<Block>(f.BindStatement(statement));
    }

    [Fact]
    public void AReadonlyBlockBindsAndIsMarked()
    {
        var block = NestedBlockIn("readonly { var inner = 55; }");

        Assert.True(block.IsReadonly);
        Assert.Empty(block.Statements.OfType<UnsupportedStatement>());
    }

    [Fact]
    public void AnOrdinaryBlockIsNotMarked()
    {
        Assert.False(NestedBlockIn("{ var inner = 55; }").IsReadonly);
    }

    [Fact]
    public void StatementsInsideBindNormally()
    {
        var block = NestedBlockIn("readonly { readonly var inner = 55; var used = inner; }");

        Assert.Equal(2, block.Statements.OfType<LocalDeclarationStatement>().Count());
        Assert.Empty(f.Errors());
    }
}