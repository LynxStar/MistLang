using Mist.Generated;
using Mist.Tests.Helpers;

namespace Mist.Tests.Parsing;

[Trait("Tier", "2")]
public class TopLevelStatementParsingTests
{
    [Fact]
    public void VarDeclaration_AtFileScope_ParsesWithoutErrors()
    {
        var result = ParsedSyntax.ParseFile("var x = 1;", "test.mist").Result;

        Assert.Empty(result.Diagnostics);
    }

    [Fact]
    public void VarDeclaration_AtFileScope_ProducesStatementItemTopLevelItemNode()
    {
        var result = ParsedSyntax.ParseFile("var x = 1;", "test.mist").Result;

        var cu = Assert.IsType<CompilationUnitNode>(result.Root);
        Assert.NotEmpty(cu.Items);
        Assert.Contains(cu.Items, item => item is StatementItemTopLevelItemNode);
    }

    [Fact]
    public void VarDeclaration_AtFileScope_HasStatementProperty()
    {
        var result = ParsedSyntax.ParseFile("var x = 1;", "test.mist").Result;

        var cu = Assert.IsType<CompilationUnitNode>(result.Root);
        var statementItem = Assert.IsType<StatementItemTopLevelItemNode>(cu.Items[0]);
        Assert.NotNull(statementItem.Statement);
    }

    [Fact]
    public void MultipleStatements_AtFileScope_AllParseAsStatementItems()
    {
        var source = """
            var x = 1;
            var y = 2;
            var z = x;
            """;

        var result = ParsedSyntax.ParseFile(source, "test.mist").Result;

        Assert.Empty(result.Diagnostics);
        var cu = Assert.IsType<CompilationUnitNode>(result.Root);
        Assert.Equal(3, cu.Items.Length);
        Assert.All(cu.Items, item => Assert.IsType<StatementItemTopLevelItemNode>(item));
    }

    [Fact]
    public void StatementsAndTypeDeclarations_CoexistInSameFile()
    {
        var source = """
            var x = 1;
            class Foo { }
            """;

        var result = ParsedSyntax.ParseFile(source, "test.mist").Result;

        Assert.Empty(result.Diagnostics);
        var cu = Assert.IsType<CompilationUnitNode>(result.Root);
        Assert.Equal(2, cu.Items.Length);
        _ = Assert.IsType<StatementItemTopLevelItemNode>(cu.Items[0]);
        _ = Assert.IsType<TypeItemTopLevelItemNode>(cu.Items[1]);
    }
}