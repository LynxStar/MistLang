using Mist.Generated;
using Mist.Tests.Helpers;

namespace Mist.Tests.Lexing;

public class EnumKeywordTests
{
    [Trait("Tier", "2")]
    [Fact]
    public void Enum_LexesAsKeywordToken()
    {
        var tokens = LexedText.DefaultTokens("enum", "test.mist");

        _ = Assert.Single(tokens);
        Assert.Equal((int)TokenKind.ENUM, tokens[0].Kind);
        Assert.Equal("enum", tokens[0].Lexeme);
    }

    [Trait("Tier", "2")]
    [Fact]
    public void Enum_IsNotLexedAsIdentifier()
    {
        var tokens = LexedText.DefaultTokens("enum", "test.mist");

        _ = Assert.Single(tokens);
        Assert.NotEqual((int)TokenKind.IDENTIFIER, tokens[0].Kind);
    }

    [Trait("Tier", "2")]
    [Fact]
    public void Enum_InDeclarationContext_LexesAsKeyword()
    {
        var tokens = LexedText.DefaultTokens("enum Direction { }", "test.mist");

        Assert.True(tokens.Count >= 1);
        Assert.Equal((int)TokenKind.ENUM, tokens[0].Kind);
        Assert.Equal("enum", tokens[0].Lexeme);
    }

    [Trait("Tier", "2")]
    [Fact]
    public void EnumPrefix_LexesAsIdentifier()
    {
        var tokens = LexedText.DefaultTokens("enumeration", "test.mist");

        _ = Assert.Single(tokens);
        Assert.Equal((int)TokenKind.IDENTIFIER, tokens[0].Kind);
        Assert.Equal("enumeration", tokens[0].Lexeme);
    }

    [Trait("Tier", "2")]
    [Fact]
    public void Enum_AsVariableName_ProducesSyntaxError()
    {
        var source = @"
class Foo {
    public static void Bar() {
        var enum = 5;
    }
}";
        var (result, bag) = ParsedSyntax.ParseFile(source, "test.mist");

        // A PEG statement failure cascades up, so the rejection can also leave a null root or an empty unit.
        var hasErrors = bag.HasErrors;
        var rootIsNull = result.Root == null;
        var rootHasNoItems = result.Root is CompilationUnitNode cu
            && cu.Items.Length == 0;

        Assert.True(hasErrors || rootIsNull || rootHasNoItems,
            "Expected the parser to reject `enum` in identifier position: " +
            "either report an error, return null root, or produce an empty compilation unit");
    }

    [Trait("Tier", "2")]
    [Fact]
    public void Enum_AsVariableName_LexesAsKeywordNotIdentifier()
    {
        var tokens = LexedText.DefaultTokens("var enum = 5;", "test.mist");

        Assert.True(tokens.Count >= 2,
            $"Expected at least 2 tokens, got {tokens.Count}");
        Assert.Equal((int)TokenKind.ENUM, tokens[1].Kind);
        Assert.NotEqual((int)TokenKind.IDENTIFIER, tokens[1].Kind);
        Assert.Equal("enum", tokens[1].Lexeme);
    }
}