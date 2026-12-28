using System.Collections.Immutable;
using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.Parsing;
using Storm.Runtime;
using DiagnosticBag = Mist.Common.Diagnostics.DiagnosticBag;
using ParsedOrigin = Mist.Common.Source.ParsedOrigin;
using SourceText = Mist.Common.Source.SourceText;

namespace Mist.Tests.Parsing;

[Trait("Tier", "2")]
public sealed class TypeArgumentRecoveryDecisionTests
{
    [Theory]
    [InlineData("var r = new Lib . Data . Ring < n + 1 > ( ) ; var cost += 1 ;", "+", "n + 1")]
    [InlineData("var r = new Ring < n + 1 > ( ) ; var cost += 1 ;", "+", "n + 1")]
    [InlineData("var r = new Ring < n + 1 > ( ) ; var cost += 1 ;", "+=", null)]
    [InlineData("if ( new Ring < n + 1 > ( ) . Ok ) { var cost += 1 ; }", "+", "n + 1")]
    [InlineData("if ( new Ring < n + 1 > ( ) . Ok ) { var cost += 1 ; }", "+=", null)]
    [InlineData("if ( ok ) { var r = new Ring < n + 1 > ( ) } var cost += 1 ;", "+", "n + 1")]
    [InlineData("if ( ok ) { var r = new Ring < n + 1 > ( ) } var cost += 1 ;", "+=", null)]
    [InlineData("Use < n + 1 > ( ) ;", "+", "n + 1")]
    [InlineData("Use < n + 1 > ( ) ;", "Use", null)]
    [InlineData("var r = a < n + 1 ;", "+", null)]
    public void AnIncompleteListIsReportedOnlyFromWithinItsOwnStatement(string statement, string farthest, string? slot)
    {
        var (stream, source) = Build(MethodBody(statement));
        var diagnostics = new DiagnosticBag();

        var reported = new TypeArgumentRecovery(stream, source, diagnostics)
            .ReportIncomplete(IndexOf(stream.DefaultChannelTokens, farthest));

        Assert.Equal(slot is not null, reported);
        AssertReportedSlots(source, diagnostics, slot is null ? [] : [slot]);
    }

    [Theory]
    [InlineData("n , m + 1", "m + 1")]
    [InlineData("16 , m + 1", "m + 1")]
    [InlineData("n + 1 , m + 1", "n + 1|m + 1")]
    public void OnlyTheExpressionArgumentsOfAnIncompleteListAreReported(string arguments, string slots)
    {
        var (stream, source) = Build(MethodBody($"var r = new Ring < {arguments} > ( ) ;"));
        var diagnostics = new DiagnosticBag();

        var reported = new TypeArgumentRecovery(stream, source, diagnostics)
            .ReportIncomplete(IndexOf(stream.DefaultChannelTokens, "+"));

        Assert.True(reported);
        AssertReportedSlots(source, diagnostics, slots.Split('|'));
    }

    [Theory]
    [InlineData("void Other ( Ring < 16 + 1 > first ) ;", true)]
    [InlineData("void Other ( Ring < 16 + 1 > first ) { }", true)]
    [InlineData("void Other < T > ( Ring < 16 + 1 > first ) where T : struct { }", true)]
    [InlineData("void Other ( Ring < 16 + 1 > first ) with Logger log { }", true)]
    [InlineData("Program ( Ring < 16 + 1 > first ) : base ( ) { }", true)]
    [InlineData("int this [ Ring < 16 + 1 > first ] { get ; }", true)]
    [InlineData("void Other ( Ring < 16 + 1 > first ) => 0 ;", false)]
    [InlineData("void Run ( ) { void Use ( Ring < 16 + 1 > first ) { } }", true)]
    [InlineData("void Run ( ) { Use ( Ring < 16 + 1 > first ) { } }", false)]
    [InlineData("void Run ( ) { Use ( Ring < 16 + 1 > first ) ; }", false)]
    public void AParameterSlotIsReportedOnlyWhereItsListReadsAsADeclaration(string member, bool declaration)
    {
        var (stream, source) = Build($"class Program {{ {member} int += ; }}");
        var diagnostics = new DiagnosticBag();

        var reported = new TypeArgumentRecovery(stream, source, diagnostics)
            .ReportIncomplete(IndexOf(stream.DefaultChannelTokens, "+"));

        Assert.Equal(declaration, reported);
        AssertReportedSlots(source, diagnostics, declaration ? ["16 + 1"] : []);
    }

    [Theory]
    [InlineData("Print ( Use < n + 1 > ( 2 ) ) ;", "n + 1")]
    [InlineData("Ring < n + 1 > value = default ;", "n + 1")]
    [InlineData("flag = a < n + 1 > value ;", null)]
    [InlineData("flag = a < b > c ;", null)]
    public void AComparisonRecordsASlotOnlyWhenItsAnglesReparseAsTypeArguments(string statement, string? slot)
    {
        var (stream, source) = Build(MethodBody(statement));
        var tokens = stream.DefaultChannelTokens;
        var (chain, operands) = Chain(tokens, 0, tokens.Length, source);

        var found = new TypeArgumentRecovery(stream, source, new DiagnosticBag())
            .FindAmbiguousTypeArguments(chain, null).ToList();

        if(slot is null)
        {
            Assert.Empty(found);
            return;
        }

        var (operand, arguments) = Assert.Single(found);
        Assert.Same(operands[0], operand);
        AssertSpan(source, slot, Assert.Single(arguments));
    }

    [Theory]
    [InlineData("Mixed < n + 1", "int > ( 1 )", "n + 1")]
    [InlineData("Mixed < int", "n + 1 > ( 1 )", "n + 1")]
    [InlineData("3 < n + 1", "int > ( 1 )", null)]
    public void ACallSplitAcrossArgumentsRecordsItsSlotAndWhereItsListEnds(string first, string second, string? slot)
    {
        var (stream, source) = Build(MethodBody($"Print ( {first} , {second} ) ;"));
        var tokens = stream.DefaultChannelTokens;
        var comma = IndexOf(tokens, ",");
        var (firstChain, firstOperands) = Chain(tokens, comma - first.Split(' ').Length, comma, source);
        var (secondChain, _) = Chain(tokens, comma + 1, IndexOf(tokens, ";") - 1, source);

        var found = new TypeArgumentRecovery(stream, source, new DiagnosticBag())
            .FindSplitCallTypeArguments([Expression(firstChain), Expression(secondChain)]).ToList();

        if(slot is null)
        {
            Assert.Empty(found);
            return;
        }

        var (operand, arguments, end) = Assert.Single(found);
        Assert.Same(firstOperands[0], operand);
        AssertSpan(source, slot, Assert.Single(arguments));
        Assert.Equal(source.Contents.IndexOf('>') + 1, end);
    }

    private static void AssertReportedSlots(SourceText source, DiagnosticBag diagnostics, string[] slots)
    {
        Assert.Equal(slots.Length, diagnostics.Admitted.Count);
        var searchFrom = 0;
        foreach(var (finding, slot) in diagnostics.Admitted.Zip(slots))
        {
            Assert.Same(ParserDiagnostics.ParseError, finding.Descriptor);
            Assert.Equal(ParserDiagnostics.NameDependentArgument, finding.Message);
            var location = Assert.IsType<SourceRange>(finding.Location);
            Assert.Same(source, location.File.Text);
            var offset = source.Contents.IndexOf(slot, searchFrom, StringComparison.Ordinal);
            Assert.Equal(offset, location.Offset);
            Assert.Equal(slot.Length, location.Length);
            searchFrom = offset + slot.Length;
        }
    }

    private static void AssertSpan(SourceText source, string slot, SourceSpan span)
    {
        Assert.Equal(source.Contents.IndexOf(slot, StringComparison.Ordinal), span.Start);
        Assert.Equal(slot.Length, span.Length);
    }

    private static ExpressionNode Expression(VoidCoalescingNode chain)
    {
        return new AssignmentFormExpressionNode { Assignment = new AssignmentNode { Target = chain } };
    }

    private static (VoidCoalescingNode Chain, BitwiseOrNode[] Operands) Chain(ImmutableArray<Token> tokens, int from, int to, SourceText source)
    {
        var operands = new List<BitwiseOrNode> { new() { Origin = new ParsedOrigin(source) } };
        var groups = ImmutableArray.CreateBuilder<RelationalComparisonRelationalNodeGroup0>();
        for(var i = from; i < to; i++)
        {
            if(tokens[i].Kind is (int)TokenKind.LESS_THAN or (int)TokenKind.GREATER_THAN)
            {
                var right = new BitwiseOrNode { Origin = new ParsedOrigin(source) };
                operands.Add(right);
                groups.Add(new RelationalComparisonRelationalNodeGroup0 { Operator = tokens[i], Right = right });
            }
        }

        var comparison = new RelationalComparisonRelationalNode { Left = operands[0], Group0 = groups.ToImmutable() };
        var chain = new VoidCoalescingNode
        {
            Left = new LogicalOrNode { Left = new LogicalAndNode { Left = new EqualityNode { Left = comparison } } },
        };
        return (chain, [.. operands]);
    }

    private static int IndexOf(ImmutableArray<Token> tokens, string lexeme)
    {
        for(var i = 0; i < tokens.Length; i++)
        {
            if(tokens[i].Lexeme == lexeme)
            {
                return i;
            }
        }

        throw new ArgumentException($"No '{lexeme}' token.", nameof(lexeme));
    }

    private static string MethodBody(string statement)
    {
        return $"class Program {{ void Run ( ) {{ {statement} }} }}";
    }

    private static (TokenStream Stream, SourceText Source) Build(string text)
    {
        var source = new SourceText("recovery.mist", text);
        var built = new List<Token>();
        var offset = 0;
        foreach(var word in text.Split(' '))
        {
            built.Add(new Token((int)Kind(word), new SourceSpan(offset, word.Length), new LinePosition(1, offset + 1),
                new LinePosition(1, offset + word.Length + 1), TokenChannel.Default, word));
            offset += word.Length + 1;
        }

        built.Add(new Token((int)TokenKind.EndOfFile, new SourceSpan(text.Length, 0), default, default, TokenChannel.Default, ""));
        return (new TokenStream(new Storm.Runtime.SourceText(source.Path, source.Contents), [.. built]), source);
    }

    private static TokenKind Kind(string word)
    {
        return word switch
        {
            "class" => TokenKind.CLASS,
            "void" => TokenKind.VOID,
            "var" => TokenKind.VAR,
            "new" => TokenKind.NEW,
            "if" => TokenKind.IF,
            "int" => TokenKind.INT,
            "base" => TokenKind.BASE,
            "where" => TokenKind.WHERE,
            "with" => TokenKind.WITH,
            "struct" => TokenKind.STRUCT,
            "this" => TokenKind.THIS,
            "get" => TokenKind.GET,
            "default" => TokenKind.DEFAULT,
            "(" => TokenKind.LEFT_PARENTHESIS,
            ")" => TokenKind.RIGHT_PARENTHESIS,
            "{" => TokenKind.LEFT_BRACE,
            "}" => TokenKind.RIGHT_BRACE,
            "[" => TokenKind.LEFT_BRACKET,
            "]" => TokenKind.RIGHT_BRACKET,
            "<" => TokenKind.LESS_THAN,
            ">" => TokenKind.GREATER_THAN,
            ";" => TokenKind.SEMICOLON,
            "," => TokenKind.COMMA,
            ":" => TokenKind.COLON,
            "." => TokenKind.DOT,
            "=" => TokenKind.EQUAL,
            "+" => TokenKind.PLUS,
            "+=" => TokenKind.PLUS_EQUAL,
            "=>" => TokenKind.SUCH_THAT,
            _ when char.IsAsciiDigit(word[0]) => TokenKind.INTEGER_LITERAL,
            _ when char.IsAsciiLetter(word[0]) => TokenKind.IDENTIFIER,
            _ => throw new ArgumentOutOfRangeException(nameof(word), word, "No token kind for this word."),
        };
    }
}