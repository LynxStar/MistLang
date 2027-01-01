using Mist.Generated;
using Mist.Tests.Helpers;

namespace Mist.Tests.Lexing;

[Trait("Tier", "2")]
public class OptionalOperatorTokenPriorityTests
{
    [Fact]
    public void QuestionQuestionEqual_LexesAsSingleToken()
    {
        var tokens = LexedText.DefaultTokens("??=", "test.mist");

        _ = Assert.Single(tokens);
        Assert.Equal((int)TokenKind.QUESTION_QUESTION_EQUAL, tokens[0].Kind);
        Assert.Equal("??=", tokens[0].Lexeme);
    }

    [Fact]
    public void QuestionQuestion_LexesAsSingleToken()
    {
        var tokens = LexedText.DefaultTokens("??", "test.mist");

        _ = Assert.Single(tokens);
        Assert.Equal((int)TokenKind.QUESTION_QUESTION, tokens[0].Kind);
        Assert.Equal("??", tokens[0].Lexeme);
    }

    [Fact]
    public void QuestionDot_LexesAsSingleToken()
    {
        var tokens = LexedText.DefaultTokens("?.", "test.mist");

        _ = Assert.Single(tokens);
        Assert.Equal((int)TokenKind.QUESTION_DOT, tokens[0].Kind);
        Assert.Equal("?.", tokens[0].Lexeme);
    }

    [Fact]
    public void SingleQuestion_LexesAsSingleToken()
    {
        var tokens = LexedText.DefaultTokens("?", "test.mist");

        _ = Assert.Single(tokens);
        Assert.Equal((int)TokenKind.QUESTION, tokens[0].Kind);
        Assert.Equal("?", tokens[0].Lexeme);
    }

    [Fact]
    public void QuestionQuestionDot_LexesAsQuestionQuestion_Plus_Dot()
    {
        // "??." should be QUESTION_QUESTION + DOT, not QUESTION + QUESTION_DOT
        var tokens = LexedText.DefaultTokens("??.", "test.mist");

        Assert.Equal(2, tokens.Count);
        Assert.Equal((int)TokenKind.QUESTION_QUESTION, tokens[0].Kind);
        Assert.Equal("??", tokens[0].Lexeme);
        Assert.Equal((int)TokenKind.DOT, tokens[1].Kind);
        Assert.Equal(".", tokens[1].Lexeme);
    }

    [Fact]
    public void QuestionQuestionEqualFollowedByIdentifier_LexesCorrectly()
    {
        var tokens = LexedText.DefaultTokens("??=x", "test.mist");

        Assert.Equal(2, tokens.Count);
        Assert.Equal((int)TokenKind.QUESTION_QUESTION_EQUAL, tokens[0].Kind);
        Assert.Equal("??=", tokens[0].Lexeme);
        Assert.Equal((int)TokenKind.IDENTIFIER, tokens[1].Kind);
        Assert.Equal("x", tokens[1].Lexeme);
    }
}