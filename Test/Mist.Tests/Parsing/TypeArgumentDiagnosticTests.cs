using Mist.Common.Diagnostics;
using Mist.Generated;

using Storm.Runtime;

using DiagnosticBag = Mist.Common.Diagnostics.DiagnosticBag;
using MistParser = Mist.Parsing.MistParser;
using ParsedOrigin = Mist.Common.Source.ParsedOrigin;
using SourceText = Mist.Common.Source.SourceText;
using TokenStream = Mist.Lexing.Contracts.TokenStream;

namespace Mist.Tests.Parsing;

[Trait("Tier", "2")]
public sealed class TypeArgumentDiagnosticTests
{
    [Theory]
    [InlineData("new", "binary")]
    [InlineData("new", "greater-than")]
    [InlineData("new", "type test")]
    [InlineData("new", "call")]
    [InlineData("new", "member call")]
    [InlineData("declaration", "binary")]
    [InlineData("declaration", "greater-than")]
    [InlineData("declaration", "type test")]
    [InlineData("declaration", "call")]
    [InlineData("declaration", "member call")]
    [InlineData("invocation", "binary")]
    [InlineData("invocation", "greater-than")]
    [InlineData("invocation", "type test")]
    [InlineData("invocation", "call")]
    [InlineData("invocation", "member call")]
    public void ExpressionsInTypeArgumentsReportWhereToNameAVariable(string site, string form)
    {
        (TokenKind Kind, string Text)[] expression = form switch
        {
            "binary" => [(TokenKind.IDENTIFIER, "n"), (TokenKind.PLUS, "+"), (TokenKind.INTEGER_LITERAL, "1")],
            "greater-than" => [(TokenKind.IDENTIFIER, "n"), (TokenKind.GREATER_THAN, ">"), (TokenKind.INTEGER_LITERAL, "15")],
            "type test" => [(TokenKind.IDENTIFIER, "n"), (TokenKind.IS, "is"), (TokenKind.INT, "int")],
            "call" => [(TokenKind.IDENTIFIER, "Size"), (TokenKind.LEFT_PARENTHESIS, "("), (TokenKind.RIGHT_PARENTHESIS, ")")],
            "member call" => [(TokenKind.IDENTIFIER, "source"), (TokenKind.DOT, "."), (TokenKind.IDENTIFIER, "Size"),
                (TokenKind.LEFT_PARENTHESIS, "("), (TokenKind.INTEGER_LITERAL, "1"), (TokenKind.RIGHT_PARENTHESIS, ")")],
            _ => throw new ArgumentOutOfRangeException(nameof(form)),
        };
        (TokenKind Kind, string Text)[] argument = [(TokenKind.LESS_THAN, "<"), .. expression, (TokenKind.GREATER_THAN, ">")];
        (TokenKind Kind, string Text)[] statement = site switch
        {
            "new" => [(TokenKind.VAR, "var"), (TokenKind.IDENTIFIER, "value"), (TokenKind.EQUAL, "="), (TokenKind.NEW, "new"),
                (TokenKind.IDENTIFIER, "Ring"), .. argument, (TokenKind.LEFT_PARENTHESIS, "("), (TokenKind.RIGHT_PARENTHESIS, ")")],
            "declaration" => [(TokenKind.READONLY, "readonly"), (TokenKind.IDENTIFIER, "Ring"), .. argument,
                (TokenKind.IDENTIFIER, "value"), (TokenKind.EQUAL, "="), (TokenKind.DEFAULT, "default")],
            "invocation" => [(TokenKind.IDENTIFIER, "Use"), .. argument, (TokenKind.LEFT_PARENTHESIS, "("), (TokenKind.RIGHT_PARENTHESIS, ")")],
            _ => throw new ArgumentOutOfRangeException(nameof(site)),
        };
        var stream = MethodBody([.. statement, (TokenKind.SEMICOLON, ";")]);
        var diagnostics = new DiagnosticBag();

        _ = new MistParser().Parse(stream, diagnostics);

        var finding = Assert.Single(diagnostics.Admitted);
        Assert.Same(ParserDiagnostics.ParseError, finding.Descriptor);
        Assert.Equal(PipelineStage.Parsing, finding.Stage);
        Assert.Equal("Expressions are not supported in dependent type argument positions. Use a literal value, a const reference or a name: give the value to a variable and name the variable.", finding.Message);
        var location = Assert.IsType<SourceRange>(finding.Location);
        Assert.Same(stream.Source, location.File.Text);
        Assert.Equal(stream.Source.Contents.IndexOf('<') + 2, location.Offset);
        Assert.Equal(string.Join(" ", expression.Select(token => token.Text)), stream.Source.Contents.Substring(location.Offset, location.Length));
    }

    [Fact]
    public void ASecondMalformedConstructionDoesNotHideTheFirstSlot()
    {
        (TokenKind Kind, string Text)[] construction = [
            (TokenKind.NEW, "new"), (TokenKind.IDENTIFIER, "Ring"),
            (TokenKind.LESS_THAN, "<"), (TokenKind.IDENTIFIER, "n"), (TokenKind.PLUS, "+"),
            (TokenKind.INTEGER_LITERAL, "1"), (TokenKind.GREATER_THAN, ">"),
            (TokenKind.LEFT_PARENTHESIS, "("), (TokenKind.RIGHT_PARENTHESIS, ")"), (TokenKind.SEMICOLON, ";"),
        ];
        var stream = MethodBody([.. construction, .. construction]);
        var diagnostics = new DiagnosticBag();

        _ = new MistParser().Parse(stream, diagnostics);

        var finding = Assert.Single(diagnostics.Admitted);
        Assert.Same(ParserDiagnostics.ParseError, finding.Descriptor);
        Assert.Equal(ParserDiagnostics.NameDependentArgument, finding.Message);
        var location = Assert.IsType<SourceRange>(finding.Location);
        Assert.Equal(stream.Source.Contents.IndexOf('<') + 2, location.Offset);
        Assert.Equal("n + 1", stream.Source.Contents.Substring(location.Offset, location.Length));
    }

    [Fact]
    public void ASecondMalformedFieldDoesNotHideTheFirstSlot()
    {
        (TokenKind Kind, string Text)[] type = [
            (TokenKind.IDENTIFIER, "Ring"), (TokenKind.LESS_THAN, "<"), (TokenKind.INTEGER_LITERAL, "16"),
            (TokenKind.PLUS, "+"), (TokenKind.INTEGER_LITERAL, "1"), (TokenKind.GREATER_THAN, ">"),
        ];
        (TokenKind Kind, string Text)[] initializer = [
            (TokenKind.EQUAL, "="), (TokenKind.NEW, "new"), (TokenKind.IDENTIFIER, "Ring"),
            (TokenKind.LESS_THAN, "<"), (TokenKind.INTEGER_LITERAL, "17"), (TokenKind.GREATER_THAN, ">"),
            (TokenKind.LEFT_PARENTHESIS, "("), (TokenKind.RIGHT_PARENTHESIS, ")"), (TokenKind.SEMICOLON, ";"),
        ];
        var stream = ClassBody([.. type, (TokenKind.IDENTIFIER, "first"), .. initializer,
            .. type, (TokenKind.IDENTIFIER, "second"), .. initializer]);
        var diagnostics = new DiagnosticBag();

        _ = new MistParser().Parse(stream, diagnostics);

        var finding = Assert.Single(diagnostics.Admitted);
        Assert.Same(ParserDiagnostics.ParseError, finding.Descriptor);
        Assert.Equal(PipelineStage.Parsing, finding.Stage);
        Assert.Equal(ParserDiagnostics.NameDependentArgument, finding.Message);
        var location = Assert.IsType<SourceRange>(finding.Location);
        Assert.Equal(stream.Source.Contents.IndexOf('<') + 2, location.Offset);
        Assert.Equal("16 + 1", stream.Source.Contents.Substring(location.Offset, location.Length));
    }

    [Theory]
    [InlineData(false, false, "16 + 1")]
    [InlineData(true, false, "16 + 1 > bound")]
    [InlineData(true, true, "16 + 1 > bound")]
    public void ASecondMalformedParameterDoesNotExtendTheFirstSlot(bool hasComparison, bool hasSecondSlot, string expression)
    {
        (TokenKind Kind, string Text)[] comparison = hasComparison
            ? [(TokenKind.GREATER_THAN, ">"), (TokenKind.IDENTIFIER, "bound")]
            : [];
        (TokenKind Kind, string Text)[] secondSlot = hasSecondSlot
            ? [(TokenKind.COMMA, ","), (TokenKind.INTEGER_LITERAL, "16")]
            : [];
        var stream = ClassBody([
            (TokenKind.VOID, "void"), (TokenKind.IDENTIFIER, "Other"), (TokenKind.LEFT_PARENTHESIS, "("),
            (TokenKind.IDENTIFIER, "Ring"), (TokenKind.LESS_THAN, "<"), (TokenKind.INTEGER_LITERAL, "16"),
            (TokenKind.PLUS, "+"), (TokenKind.INTEGER_LITERAL, "1"), .. comparison, .. secondSlot, (TokenKind.GREATER_THAN, ">"),
            (TokenKind.IDENTIFIER, "first"), (TokenKind.COMMA, ","),
            (TokenKind.IDENTIFIER, "Ring"), (TokenKind.LESS_THAN, "<"), (TokenKind.INTEGER_LITERAL, "16"),
            (TokenKind.PLUS, "+"), (TokenKind.INTEGER_LITERAL, "2"), (TokenKind.GREATER_THAN, ">"),
            (TokenKind.IDENTIFIER, "second"), (TokenKind.RIGHT_PARENTHESIS, ")"),
            (TokenKind.LEFT_BRACE, "{"), (TokenKind.RIGHT_BRACE, "}"),
        ]);
        var diagnostics = new DiagnosticBag();

        _ = new MistParser().Parse(stream, diagnostics);

        var finding = Assert.Single(diagnostics.Admitted);
        Assert.Same(ParserDiagnostics.ParseError, finding.Descriptor);
        Assert.Equal(ParserDiagnostics.NameDependentArgument, finding.Message);
        var location = Assert.IsType<SourceRange>(finding.Location);
        Assert.Equal(stream.Source.Contents.IndexOf('<') + 2, location.Offset);
        Assert.Equal(expression, stream.Source.Contents.Substring(location.Offset, location.Length));
    }

    [Theory]
    [InlineData("nested", "simple", false)]
    [InlineData("simple", "nested", false)]
    [InlineData("nested", "nested", false)]
    [InlineData("simple", "nested", true)]
    [InlineData("simple", "nested comparison", false)]
    [InlineData("simple", "comparison before nested slot", false)]
    [InlineData("simple", "two subsequent parameters", false)]
    [InlineData("nested with malformed sibling", "simple", false)]
    public void MalformedParameterTypesPreserveTheFirstSlot(string firstShape, string secondShape, bool comparisonInFirst)
    {
        (TokenKind Kind, string Text)[] comparison = [(TokenKind.GREATER_THAN, ">"), (TokenKind.IDENTIFIER, "bound")];
        (TokenKind Kind, string Text)[] expression = [
            (TokenKind.INTEGER_LITERAL, "16"), (TokenKind.PLUS, "+"), (TokenKind.INTEGER_LITERAL, "1"),
            .. comparisonInFirst ? comparison : [],
        ];
        var first = Ring(expression);
        (TokenKind Kind, string Text)[] second = [(TokenKind.INTEGER_LITERAL, "16"), (TokenKind.PLUS, "+"), (TokenKind.INTEGER_LITERAL, "2")];
        var third = Ring([(TokenKind.INTEGER_LITERAL, "16"), (TokenKind.PLUS, "+"), (TokenKind.INTEGER_LITERAL, "3")]);
        var firstType = firstShape switch
        {
            "simple" => first,
            "nested" => Pair(first, [(TokenKind.INT, "int")]),
            "nested with malformed sibling" => Pair(first, second),
            _ => throw new ArgumentOutOfRangeException(nameof(firstShape)),
        };
        var secondType = secondShape switch
        {
            "simple" or "two subsequent parameters" => Ring(second),
            "nested" => Pair(Ring(second), third),
            "nested comparison" => Pair(Ring([.. second, .. comparison]), third),
            "comparison before nested slot" => Pair([.. second, .. comparison], third),
            _ => throw new ArgumentOutOfRangeException(nameof(secondShape)),
        };
        (TokenKind Kind, string Text)[] tail = secondShape == "two subsequent parameters"
            ? [(TokenKind.COMMA, ","), .. third, (TokenKind.IDENTIFIER, "third")]
            : [];
        var stream = ClassBody([
            (TokenKind.VOID, "void"), (TokenKind.IDENTIFIER, "Other"), (TokenKind.LEFT_PARENTHESIS, "("),
            .. firstType,
            (TokenKind.IDENTIFIER, "first"), (TokenKind.COMMA, ","),
            .. secondType, (TokenKind.IDENTIFIER, "second"), .. tail, (TokenKind.RIGHT_PARENTHESIS, ")"),
            (TokenKind.LEFT_BRACE, "{"), (TokenKind.RIGHT_BRACE, "}"),
        ]);
        var diagnostics = new DiagnosticBag();

        _ = new MistParser().Parse(stream, diagnostics);

        var finding = Assert.Single(diagnostics.Admitted);
        Assert.Same(ParserDiagnostics.ParseError, finding.Descriptor);
        Assert.Equal(ParserDiagnostics.NameDependentArgument, finding.Message);
        var location = Assert.IsType<SourceRange>(finding.Location);
        var expected = string.Join(" ", expression.Select(token => token.Text));
        Assert.Equal(stream.Source.Contents.IndexOf(expected, StringComparison.Ordinal), location.Offset);
        Assert.Equal(expected.Length, location.Length);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void ALaterMalformedDeclarationDoesNotHideTheFirstParameterSlot(bool nested, bool local)
    {
        var first = Ring([(TokenKind.INTEGER_LITERAL, "16"), (TokenKind.PLUS, "+"), (TokenKind.INTEGER_LITERAL, "1")]);
        var firstType = nested ? Pair(first, [(TokenKind.INT, "int")]) : first;
        var second = Ring([(TokenKind.INTEGER_LITERAL, "16"), (TokenKind.PLUS, "+"), (TokenKind.INTEGER_LITERAL, "4")]);
        (TokenKind Kind, string Text)[] declarations = [
            (TokenKind.VOID, "void"), (TokenKind.IDENTIFIER, "Other"), (TokenKind.LEFT_PARENTHESIS, "("),
            .. firstType, (TokenKind.IDENTIFIER, "first"), (TokenKind.RIGHT_PARENTHESIS, ")"),
            (TokenKind.LEFT_BRACE, "{"), (TokenKind.RIGHT_BRACE, "}"),
            (TokenKind.VOID, "void"), (TokenKind.IDENTIFIER, "Another"), (TokenKind.LEFT_PARENTHESIS, "("),
            .. second, (TokenKind.IDENTIFIER, "fourth"), (TokenKind.RIGHT_PARENTHESIS, ")"),
            (TokenKind.LEFT_BRACE, "{"), (TokenKind.RIGHT_BRACE, "}"),
        ];
        var stream = local ? MethodBody(declarations) : ClassBody(declarations);
        var diagnostics = new DiagnosticBag();

        _ = new MistParser().Parse(stream, diagnostics);

        var finding = Assert.Single(diagnostics.Admitted);
        Assert.Same(ParserDiagnostics.ParseError, finding.Descriptor);
        Assert.Equal(ParserDiagnostics.NameDependentArgument, finding.Message);
        var location = Assert.IsType<SourceRange>(finding.Location);
        const string expression = "16 + 1";
        Assert.Equal(stream.Source.Contents.IndexOf(expression, StringComparison.Ordinal), location.Offset);
        Assert.Equal(expression.Length, location.Length);
    }

    private static (TokenKind Kind, string Text)[] Ring((TokenKind Kind, string Text)[] argument)
    {
        return [(TokenKind.IDENTIFIER, "Ring"), (TokenKind.LESS_THAN, "<"), .. argument, (TokenKind.GREATER_THAN, ">")];
    }

    private static (TokenKind Kind, string Text)[] Pair(
        (TokenKind Kind, string Text)[] first, (TokenKind Kind, string Text)[] second)
    {
        return [(TokenKind.IDENTIFIER, "Pair"), (TokenKind.LESS_THAN, "<"), .. first,
            (TokenKind.COMMA, ","), .. second, (TokenKind.GREATER_THAN, ">")];
    }

    [Theory]
    [InlineData("Use", "2", TokenKind.INTEGER_LITERAL, true)]
    [InlineData("a", "bound", TokenKind.IDENTIFIER, false)]
    public void ComparisonKeepsItsOperatorsAndRecordsThePossibleSlot(
        string name, string operand, TokenKind operandKind, bool trailingComparison)
    {
        (TokenKind Kind, string Text)[] tail = trailingComparison
            ? [(TokenKind.GREATER_THAN, ">"), (TokenKind.INTEGER_LITERAL, "0")]
            : [];
        var stream = MethodBody([
            (TokenKind.IDENTIFIER, "Print"), (TokenKind.LEFT_PARENTHESIS, "("),
            (TokenKind.IDENTIFIER, name), (TokenKind.LESS_THAN, "<"), (TokenKind.IDENTIFIER, "n"),
            (TokenKind.PLUS, "+"), (TokenKind.INTEGER_LITERAL, "1"), (TokenKind.GREATER_THAN, ">"),
            (TokenKind.LEFT_PARENTHESIS, "("), (operandKind, operand), (TokenKind.RIGHT_PARENTHESIS, ")"),
            .. tail, (TokenKind.RIGHT_PARENTHESIS, ")"), (TokenKind.SEMICOLON, ";"),
        ]);
        var diagnostics = new DiagnosticBag();

        var result = new MistParser().Parse(stream, diagnostics);

        Assert.Empty(diagnostics.Admitted);
        var comparison = Assert.Single(Comparisons(result.Root!), node => node.Group0.Length > 0);
        Assert.Equal(trailingComparison ? 3 : 2, comparison.Group0.Length);
        var origin = Assert.IsType<ParsedOrigin>(comparison.Left.Origin);
        var slot = Assert.Single(origin.AmbiguousTypeArgumentSpans);
        Assert.Equal(stream.Source.Contents.IndexOf('<') + 2, slot.Start);
        Assert.Equal("n + 1", stream.Source.Contents.Substring(slot.Start, slot.Length));
    }

    [Theory]
    [InlineData(TokenKind.EQUAL_EQUAL, "==")]
    [InlineData(TokenKind.LOGICAL_OR, "||")]
    [InlineData(TokenKind.LOGICAL_AND, "&&")]
    [InlineData(TokenKind.QUESTION_QUESTION, "??")]
    [InlineData(TokenKind.EQUAL, "=")]
    [InlineData(TokenKind.QUESTION_QUESTION_EQUAL, "??=")]
    [InlineData(TokenKind.PLUS_EQUAL, "+=")]
    [InlineData(TokenKind.EQUAL_COLON, "=:")]
    public void ComparisonsSplitByAnOperatorStillRecordThePossibleSlot(TokenKind kind, string op)
    {
        var stream = MethodBody([
            (TokenKind.IDENTIFIER, "Print"), (TokenKind.LEFT_PARENTHESIS, "("),
            (TokenKind.IDENTIFIER, "Use"), (TokenKind.LESS_THAN, "<"), (TokenKind.IDENTIFIER, "left"),
            (kind, op), (TokenKind.IDENTIFIER, "right"), (TokenKind.GREATER_THAN, ">"),
            (TokenKind.LEFT_PARENTHESIS, "("), (TokenKind.INTEGER_LITERAL, "2"), (TokenKind.RIGHT_PARENTHESIS, ")"),
            (TokenKind.RIGHT_PARENTHESIS, ")"), (TokenKind.SEMICOLON, ";"),
        ]);
        var diagnostics = new DiagnosticBag();

        var result = new MistParser().Parse(stream, diagnostics);

        Assert.Empty(diagnostics.Admitted);
        var comparison = Assert.Single(Comparisons(result.Root!),
            node => node.Group0 is [{ Operator.Kind: (int)TokenKind.LESS_THAN }]);
        var origin = Assert.IsType<ParsedOrigin>(comparison.Left.Origin);
        var slot = Assert.Single(origin.AmbiguousTypeArgumentSpans);
        Assert.Equal(stream.Source.Contents.IndexOf('<') + 2, slot.Start);
        Assert.Equal($"left {op} right", stream.Source.Contents.Substring(slot.Start, slot.Length));
    }

    [Theory]
    [InlineData("argument", false, false)]
    [InlineData("argument", true, false)]
    [InlineData("argument", true, true)]
    [InlineData("array", true, true)]
    [InlineData("tuple", true, true)]
    public void ACommaDelimitedExpressionListCanSplitAnExplicitTypeArgumentList(string site, bool qualified, bool expressionFirst)
    {
        (TokenKind Kind, string Text)[] receiver = qualified
            ? [(TokenKind.IDENTIFIER, "sink"), (TokenKind.DOT, ".")]
            : [];
        (TokenKind Kind, string Text)[] expression = [
            (TokenKind.IDENTIFIER, "n"), (TokenKind.PLUS, "+"), (TokenKind.INTEGER_LITERAL, "1"),
        ];
        (TokenKind Kind, string Text)[] slots = expressionFirst
            ? [.. expression, (TokenKind.COMMA, ","), (TokenKind.INT, "int")]
            : [(TokenKind.INT, "int"), (TokenKind.COMMA, ","), .. expression];
        (TokenKind Kind, string Text)[] call = [
            .. receiver, (TokenKind.IDENTIFIER, "Mixed"), (TokenKind.LESS_THAN, "<"), .. slots,
            (TokenKind.GREATER_THAN, ">"), (TokenKind.LEFT_PARENTHESIS, "("), (TokenKind.INTEGER_LITERAL, "1"),
            (TokenKind.RIGHT_PARENTHESIS, ")"),
        ];
        (TokenKind Kind, string Text)[] statement = site switch
        {
            "argument" => [(TokenKind.IDENTIFIER, "Print"), (TokenKind.LEFT_PARENTHESIS, "("), .. call, (TokenKind.RIGHT_PARENTHESIS, ")")],
            "array" => [(TokenKind.VAR, "var"), (TokenKind.IDENTIFIER, "values"), (TokenKind.EQUAL, "="),
                (TokenKind.LEFT_BRACKET, "["), .. call, (TokenKind.RIGHT_BRACKET, "]")],
            "tuple" => [(TokenKind.VAR, "var"), (TokenKind.IDENTIFIER, "values"), (TokenKind.EQUAL, "="),
                (TokenKind.LEFT_PARENTHESIS, "("), .. call, (TokenKind.COMMA, ","), (TokenKind.INTEGER_LITERAL, "0"), (TokenKind.RIGHT_PARENTHESIS, ")")],
            _ => throw new ArgumentOutOfRangeException(nameof(site)),
        };
        var stream = MethodBody([.. statement, (TokenKind.SEMICOLON, ";")]);
        var diagnostics = new DiagnosticBag();

        var result = new MistParser().Parse(stream, diagnostics);

        Assert.Empty(diagnostics.Admitted);
        var comparison = Assert.Single(Comparisons(result.Root!),
            node => node.Group0 is [{ Operator.Kind: (int)TokenKind.LESS_THAN }]);
        var origin = Assert.IsType<ParsedOrigin>(comparison.Left.Origin);
        var slot = Assert.Single(origin.AmbiguousTypeArgumentSpans);
        Assert.Equal(stream.Source.Contents.IndexOf("n + 1", StringComparison.Ordinal), slot.Start);
        Assert.Equal(5, slot.Length);
        Assert.Equal(stream.Source.Contents.IndexOf('>') + 1, origin.SplitTypeArgumentListEnd);
    }

    [Fact]
    public void ComparisonsInSeparateCallArgumentsDoNotTriggerSlotRecovery()
    {
        var stream = MethodBody([
            (TokenKind.IDENTIFIER, "Use"), (TokenKind.LEFT_PARENTHESIS, "("),
            (TokenKind.IDENTIFIER, "a"), (TokenKind.LESS_THAN, "<"), (TokenKind.IDENTIFIER, "b"),
            (TokenKind.PLUS, "+"), (TokenKind.INTEGER_LITERAL, "1"), (TokenKind.COMMA, ","),
            (TokenKind.IDENTIFIER, "c"), (TokenKind.GREATER_THAN, ">"), (TokenKind.LEFT_PARENTHESIS, "("),
            (TokenKind.IDENTIFIER, "d"), (TokenKind.RIGHT_PARENTHESIS, ")"), (TokenKind.RIGHT_PARENTHESIS, ")"),
            (TokenKind.SEMICOLON, ";"),
        ]);
        var diagnostics = new DiagnosticBag();

        var result = new MistParser().Parse(stream, diagnostics);

        Assert.Empty(diagnostics.Admitted);
        Assert.Collection(Comparisons(result.Root!).Where(comparison => comparison.Group0.Length > 0),
            comparison => Assert.Equal((int)TokenKind.LESS_THAN, Assert.Single(comparison.Group0).Operator.Kind),
            comparison => Assert.Equal((int)TokenKind.GREATER_THAN, Assert.Single(comparison.Group0).Operator.Kind));
    }

    private static IEnumerable<RelationalComparisonRelationalNode> Comparisons(SyntaxNode node)
    {
        if(node is RelationalComparisonRelationalNode comparison)
        {
            yield return comparison;
        }

        foreach(var child in node.Children().OfType<SyntaxNode>())
        {
            foreach(var descendant in Comparisons(child))
            {
                yield return descendant;
            }
        }
    }

    private static TokenStream MethodBody((TokenKind Kind, string Text)[] statement)
    {
        return ClassBody([
            (TokenKind.VOID, "void"), (TokenKind.IDENTIFIER, "Run"), (TokenKind.LEFT_PARENTHESIS, "("),
            (TokenKind.RIGHT_PARENTHESIS, ")"), (TokenKind.LEFT_BRACE, "{"), .. statement, (TokenKind.RIGHT_BRACE, "}"),
        ]);
    }

    private static TokenStream ClassBody((TokenKind Kind, string Text)[] members)
    {
        (TokenKind Kind, string Text)[] parts =
        [
            (TokenKind.CLASS, "class"), (TokenKind.IDENTIFIER, "Program"), (TokenKind.LEFT_BRACE, "{"),
            .. members, (TokenKind.RIGHT_BRACE, "}"),
        ];
        var source = new SourceText("slot.mist", string.Join(" ", parts.Select(token => token.Text)));
        var built = new List<Token>();
        var offset = 0;
        foreach(var (kind, text) in parts)
        {
            built.Add(new Token((int)kind, new SourceSpan(offset, text.Length), new LinePosition(1, offset + 1),
                new LinePosition(1, offset + text.Length + 1), TokenChannel.Default, text));
            offset += text.Length + 1;
        }

        built.Add(new Token((int)TokenKind.EndOfFile, new SourceSpan(source.Contents.Length, 0), default, default, TokenChannel.Default, ""));
        return new TokenStream(source, [.. built]);
    }
}