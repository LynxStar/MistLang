using Mist.Common.Diagnostics;
using Mist.Parsing;
using Storm.Runtime;
using DiagnosticBag = Mist.Common.Diagnostics.DiagnosticBag;
using SourceText = Mist.Common.Source.SourceText;
using TokenKind = Mist.Generated.TokenKind;
using TokenStream = Mist.Lexing.Contracts.TokenStream;

namespace Mist.Tests.Parsing;

[Trait("Tier", "2")]
public sealed class ParserTokenScanTests
{
    [Fact]
    public void EachInterfaceIdentifierIsRefusedAtItsOwnToken()
    {
        var (source, offsets, findings) = Scan(
            (TokenKind.IDENTIFIER, "interface"), (TokenKind.IDENTIFIER, "Shape"),
            (TokenKind.LEFT_BRACE, "{"), (TokenKind.RIGHT_BRACE, "}"),
            (TokenKind.IDENTIFIER, "interface"), (TokenKind.IDENTIFIER, "Area"),
            (TokenKind.LEFT_BRACE, "{"), (TokenKind.RIGHT_BRACE, "}"));

        AssertRangesAt(source, findings, ParserDiagnostics.RemovedInterfaceKeyword, [offsets[0], offsets[4]], "interface".Length);
        Assert.DoesNotContain(findings, finding => finding.Descriptor == ParserDiagnostics.RemovedTraitKeyword);
    }

    [Fact]
    public void EachTraitIdentifierIsRefusedAtItsOwnToken()
    {
        var (source, offsets, findings) = Scan(
            (TokenKind.IDENTIFIER, "trait"), (TokenKind.IDENTIFIER, "Shape"),
            (TokenKind.LEFT_BRACE, "{"), (TokenKind.RIGHT_BRACE, "}"),
            (TokenKind.IDENTIFIER, "trait"), (TokenKind.IDENTIFIER, "Area"),
            (TokenKind.LEFT_BRACE, "{"), (TokenKind.RIGHT_BRACE, "}"));

        AssertRangesAt(source, findings, ParserDiagnostics.RemovedTraitKeyword, [offsets[0], offsets[4]], "trait".Length);
        Assert.DoesNotContain(findings, finding => finding.Descriptor == ParserDiagnostics.RemovedInterfaceKeyword);
    }

    [Fact]
    public void IdentifiersThatOnlyResembleTheRemovedKeywordsAreNotRefused()
    {
        var (_, _, findings) = Scan(
            (TokenKind.IDENTIFIER, "Interface"), (TokenKind.IDENTIFIER, "interfaces"),
            (TokenKind.IDENTIFIER, "Trait"), (TokenKind.IDENTIFIER, "traits"),
            (TokenKind.IDENTIFIER, "subtrait"), (TokenKind.SEMICOLON, ";"));

        Assert.DoesNotContain(findings, finding => finding.Descriptor == ParserDiagnostics.RemovedInterfaceKeyword
            || finding.Descriptor == ParserDiagnostics.RemovedTraitKeyword);
    }

    [Theory]
    [InlineData(TokenKind.INT, "int")]
    [InlineData(TokenKind.UNKNOWN, "unknown")]
    public void APrimitiveOrUnknownElementTypeWithoutASizeIsAStackallocSizeError(TokenKind elementKind, string elementText)
    {
        var (source, offsets, findings) = Scan(
            (TokenKind.STACKALLOC, "stackalloc"), (elementKind, elementText), (TokenKind.SEMICOLON, ";"));

        AssertRangesAt(source, findings, ParserDiagnostics.StackallocSize, [offsets[0]], "stackalloc".Length);
    }

    [Fact]
    public void SizeFollowsTheNestedNameAfterTypeArguments()
    {
        var (_, _, findings) = Scan(
            (TokenKind.VAR, "var"), (TokenKind.IDENTIFIER, "x"), (TokenKind.EQUAL, "="),
            (TokenKind.STACKALLOC, "stackalloc"), (TokenKind.IDENTIFIER, "A"), (TokenKind.LESS_THAN, "<"),
            (TokenKind.INT, "int"), (TokenKind.GREATER_THAN, ">"), (TokenKind.DOT, "."), (TokenKind.IDENTIFIER, "B"),
            (TokenKind.LEFT_BRACKET, "["), (TokenKind.INTEGER_LITERAL, "1"), (TokenKind.RIGHT_BRACKET, "]"),
            (TokenKind.SEMICOLON, ";"));

        Assert.Empty(findings);
    }

    [Fact]
    public void EmptySizeAfterTupleReportsAtStackallocAndKeepsTheParseFailure()
    {
        var (source, offsets, findings) = Scan(
            (TokenKind.VAR, "var"), (TokenKind.IDENTIFIER, "x"), (TokenKind.EQUAL, "="),
            (TokenKind.STACKALLOC, "stackalloc"), (TokenKind.LEFT_PARENTHESIS, "("), (TokenKind.INT, "int"),
            (TokenKind.COMMA, ","), (TokenKind.INT, "int"), (TokenKind.RIGHT_PARENTHESIS, ")"),
            (TokenKind.LEFT_BRACKET, "["), (TokenKind.RIGHT_BRACKET, "]"), (TokenKind.SEMICOLON, ";"));

        AssertRangesAt(source, findings, ParserDiagnostics.StackallocSize, [offsets[3]], "stackalloc".Length);
        var incomplete = Assert.Single(findings, finding => finding.Descriptor == ParserDiagnostics.ParseIncomplete);
        Assert.Equal(offsets[10], Assert.IsType<SourcePoint>(incomplete.Location).Offset);
    }

    [Theory]
    [InlineData(true, false, true)]
    [InlineData(false, false, false)]
    [InlineData(true, true, false)]
    public void MalformedTypeArgumentsNeedAClosingAngleBeforeAnEmptySizeIsReported(
        bool hasClosingAngle, bool hasSize, bool reportsEmptySize)
    {
        var (source, offsets, findings) = Scan(
        [
            (TokenKind.VAR, "var"), (TokenKind.IDENTIFIER, "x"), (TokenKind.EQUAL, "="),
            (TokenKind.STACKALLOC, "stackalloc"), (TokenKind.IDENTIFIER, "A"), (TokenKind.LESS_THAN, "<"),
            (TokenKind.IDENTIFIER, "n"), (TokenKind.PLUS, "+"), (TokenKind.INTEGER_LITERAL, "1"),
            .. hasClosingAngle ? new[] { (TokenKind.GREATER_THAN, ">") } : [],
            (TokenKind.LEFT_BRACKET, "["),
            .. hasSize ? new[] { (TokenKind.INTEGER_LITERAL, "2") } : [],
            (TokenKind.RIGHT_BRACKET, "]"), (TokenKind.SEMICOLON, ";"),
        ]);

        AssertRangesAt(source, findings, ParserDiagnostics.StackallocSize, reportsEmptySize ? [offsets[3]] : [], "stackalloc".Length);
        var failure = Assert.Single(findings, finding => finding.Descriptor != ParserDiagnostics.StackallocSize);
        if(hasSize)
        {
            Assert.Equal(ParserDiagnostics.ParseError, failure.Descriptor);
            Assert.Equal(offsets[6], Assert.IsType<SourceRange>(failure.Location).Offset);
        }
        else
        {
            Assert.Equal(ParserDiagnostics.ParseIncomplete, failure.Descriptor);
            Assert.Equal(offsets[7], Assert.IsType<SourcePoint>(failure.Location).Offset);
        }
    }

    [Theory]
    [InlineData(false, "")]
    [InlineData(false, "()")]
    [InlineData(false, "x")]
    [InlineData(true, "")]
    [InlineData(true, "()")]
    [InlineData(true, "x")]
    public void OnlyThePropertyBodyIntroducesADefault(bool isProperty, string lambdaParameters)
    {
        (TokenKind Kind, string Text)[] lambda = lambdaParameters switch
        {
            "()" => [(TokenKind.LEFT_PARENTHESIS, "("), (TokenKind.RIGHT_PARENTHESIS, ")"), (TokenKind.SUCH_THAT, "=>")],
            "x" => [(TokenKind.IDENTIFIER, "x"), (TokenKind.SUCH_THAT, "=>")],
            _ => [],
        };
        var (source, offsets, findings) = Scan(
        [
            (TokenKind.ABSTRACT, "abstract"), (TokenKind.IDENTIFIER, "A"), (TokenKind.LEFT_BRACE, "{"),
            (TokenKind.INT, "int"), (TokenKind.IDENTIFIER, isProperty ? "P" : "f"),
            isProperty ? (TokenKind.SUCH_THAT, "=>") : (TokenKind.EQUAL, "="),
            .. lambda, (TokenKind.INTEGER_LITERAL, "1"), (TokenKind.SEMICOLON, ";"), (TokenKind.RIGHT_BRACE, "}"),
        ]);

        if(isProperty)
        {
            _ = Assert.Single(findings);
            AssertRangesAt(source, findings, ParserDiagnostics.AbstractPropertyDefault, [offsets[5]], "=>".Length);
        }
        else
        {
            Assert.Empty(findings);
        }
    }

    [Fact]
    public void BrokenPropertyWithALambdaReportsOnlyTheMemberMarkerAndContinues()
    {
        var (source, offsets, findings) = Scan(
            (TokenKind.ABSTRACT, "abstract"), (TokenKind.IDENTIFIER, "A"), (TokenKind.LEFT_BRACE, "{"),
            (TokenKind.INT, "int"), (TokenKind.IDENTIFIER, "P"), (TokenKind.SUCH_THAT, "=>"),
            (TokenKind.IDENTIFIER, "x"), (TokenKind.SUCH_THAT, "=>"), (TokenKind.SEMICOLON, ";"),
            (TokenKind.INT, "int"), (TokenKind.IDENTIFIER, "Q"), (TokenKind.SUCH_THAT, "=>"),
            (TokenKind.INTEGER_LITERAL, "1"), (TokenKind.SEMICOLON, ";"), (TokenKind.RIGHT_BRACE, "}"));

        AssertRangesAt(source, findings, ParserDiagnostics.AbstractPropertyDefault, [offsets[5], offsets[11]], "=>".Length);
        _ = Assert.Single(findings, finding => finding.Descriptor == ParserDiagnostics.ParseIncomplete);
    }

    [Fact]
    public void NumericNamespaceSegmentIsRefusedAtTheLiteral()
    {
        var (_, offsets, findings) = Scan(
            (TokenKind.NAMESPACE, "namespace"), (TokenKind.INTEGER_LITERAL, "42"), (TokenKind.SEMICOLON, ";"));

        var incomplete = Assert.Single(findings);
        Assert.Equal(ParserDiagnostics.ParseIncomplete, incomplete.Descriptor);
        Assert.Equal(offsets[1], Assert.IsType<SourcePoint>(incomplete.Location).Offset);
    }

    [Fact]
    public void KeywordsRemainAvailableInQualifiedNames()
    {
        var (_, _, findings) = Scan(
            (TokenKind.USING, "using"), (TokenKind.IDENTIFIER, "Lib"), (TokenKind.DOT, "."),
            (TokenKind.TYPE, "type"), (TokenKind.SEMICOLON, ";"),
            (TokenKind.NAMESPACE, "namespace"), (TokenKind.PARAMS, "params"), (TokenKind.DOT, "."),
            (TokenKind.IDENTIFIER, "Lib"), (TokenKind.SEMICOLON, ";"));

        Assert.Empty(findings);
    }

    [Fact]
    public void AQualifiedGenericElementTypeWithoutASizeIsAStackallocSizeError()
    {
        var (source, offsets, findings) = Scan(
            (TokenKind.STACKALLOC, "stackalloc"), (TokenKind.IDENTIFIER, "Ns"), (TokenKind.DOT, "."),
            (TokenKind.IDENTIFIER, "Pair"), (TokenKind.LESS_THAN, "<"), (TokenKind.INT, "int"),
            (TokenKind.GREATER_THAN, ">"), (TokenKind.SEMICOLON, ";"));

        AssertRangesAt(source, findings, ParserDiagnostics.StackallocSize, [offsets[0]], "stackalloc".Length);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FunctionElementTypesUseTheBracketsAfterTheirTypeArguments(bool isPure)
    {
        (TokenKind Kind, string Text)[] functionType =
        [
            (TokenKind.FUNC, "func"), (TokenKind.LESS_THAN, "<"),
            (TokenKind.FUNC, "func"), (TokenKind.LESS_THAN, "<"),
            (TokenKind.INT, "int"), (TokenKind.COMMA, ","), (TokenKind.INT, "int"), (TokenKind.GREATER_THAN, ">"),
            (TokenKind.COMMA, ","), (TokenKind.INT, "int"), (TokenKind.GREATER_THAN, ">"),
        ];
        var elementType = isPure ? [(TokenKind.PURE, "pure"), .. functionType] : functionType;
        var (source, offsets, findings) = Scan(
        [
            (TokenKind.STACKALLOC, "stackalloc"), .. elementType, (TokenKind.SEMICOLON, ";"),
            (TokenKind.STACKALLOC, "stackalloc"), .. elementType,
            (TokenKind.LEFT_BRACKET, "["), (TokenKind.RIGHT_BRACKET, "]"), (TokenKind.SEMICOLON, ";"),
            (TokenKind.STACKALLOC, "stackalloc"), .. elementType,
            (TokenKind.LEFT_BRACKET, "["), (TokenKind.INTEGER_LITERAL, "1"), (TokenKind.RIGHT_BRACKET, "]"),
            (TokenKind.SEMICOLON, ";"),
        ]);

        AssertRangesAt(source, findings, ParserDiagnostics.StackallocSize, [offsets[0], offsets[elementType.Length + 2]], "stackalloc".Length);
    }

    [Fact]
    public void PurePrimitiveAndNamedElementTypesAreCheckedForMissingSizes()
    {
        var (source, offsets, findings) = Scan(
            (TokenKind.STACKALLOC, "stackalloc"), (TokenKind.PURE, "pure"), (TokenKind.INT, "int"),
            (TokenKind.SEMICOLON, ";"),
            (TokenKind.STACKALLOC, "stackalloc"), (TokenKind.PURE, "pure"), (TokenKind.IDENTIFIER, "Ns"),
            (TokenKind.DOT, "."), (TokenKind.IDENTIFIER, "Step"), (TokenKind.LESS_THAN, "<"),
            (TokenKind.INT, "int"), (TokenKind.GREATER_THAN, ">"),
            (TokenKind.LEFT_BRACKET, "["), (TokenKind.RIGHT_BRACKET, "]"), (TokenKind.SEMICOLON, ";"));

        AssertRangesAt(source, findings, ParserDiagnostics.StackallocSize, [offsets[0], offsets[4]], "stackalloc".Length);
    }

    [Fact]
    public void IncompleteFunctionTypesAndPureUnknownDoNotReportAStackallocSizeError()
    {
        var (_, _, findings) = Scan(
            (TokenKind.STACKALLOC, "stackalloc"), (TokenKind.FUNC, "func"), (TokenKind.SEMICOLON, ";"),
            (TokenKind.STACKALLOC, "stackalloc"), (TokenKind.FUNC, "func"), (TokenKind.LESS_THAN, "<"),
            (TokenKind.INT, "int"), (TokenKind.SEMICOLON, ";"),
            (TokenKind.STACKALLOC, "stackalloc"), (TokenKind.PURE, "pure"), (TokenKind.UNKNOWN, "unknown"),
            (TokenKind.SEMICOLON, ";"));

        Assert.DoesNotContain(findings, finding => finding.Descriptor == ParserDiagnostics.StackallocSize);
    }

    [Fact]
    public void EveryMalformedStackallocInTheFileIsReportedAndAWellFormedOneIsNot()
    {
        var (source, offsets, findings) = Scan(
            (TokenKind.STACKALLOC, "stackalloc"), (TokenKind.INT, "int"), (TokenKind.SEMICOLON, ";"),
            (TokenKind.STACKALLOC, "stackalloc"), (TokenKind.BYTE, "byte"),
            (TokenKind.LEFT_BRACKET, "["), (TokenKind.INTEGER_LITERAL, "4"), (TokenKind.RIGHT_BRACKET, "]"),
            (TokenKind.SEMICOLON, ";"),
            (TokenKind.STACKALLOC, "stackalloc"), (TokenKind.CHAR, "char"),
            (TokenKind.LEFT_BRACKET, "["), (TokenKind.RIGHT_BRACKET, "]"), (TokenKind.SEMICOLON, ";"));

        AssertRangesAt(source, findings, ParserDiagnostics.StackallocSize, [offsets[0], offsets[9]], "stackalloc".Length);
    }

    [Fact]
    public void ANestedGenericElementTypeFollowedByItsSizeIsNotAStackallocSizeError()
    {
        var (_, _, findings) = Scan(
            (TokenKind.STACKALLOC, "stackalloc"), (TokenKind.IDENTIFIER, "List"), (TokenKind.LESS_THAN, "<"),
            (TokenKind.IDENTIFIER, "List"), (TokenKind.LESS_THAN, "<"), (TokenKind.INT, "int"),
            (TokenKind.GREATER_THAN, ">"), (TokenKind.GREATER_THAN, ">"),
            (TokenKind.LEFT_BRACKET, "["), (TokenKind.INTEGER_LITERAL, "2"), (TokenKind.RIGHT_BRACKET, "]"),
            (TokenKind.SEMICOLON, ";"));

        Assert.DoesNotContain(findings, finding => finding.Descriptor == ParserDiagnostics.StackallocSize);
    }

    [Fact]
    public void AnUnclosedTypeArgumentListIsNotAStackallocSizeError()
    {
        var (_, _, findings) = Scan(
            (TokenKind.STACKALLOC, "stackalloc"), (TokenKind.IDENTIFIER, "List"), (TokenKind.LESS_THAN, "<"),
            (TokenKind.INT, "int"), (TokenKind.LEFT_BRACKET, "["), (TokenKind.SEMICOLON, ";"));

        Assert.DoesNotContain(findings, finding => finding.Descriptor == ParserDiagnostics.StackallocSize);
    }

    [Fact]
    public void ABracketWhereTheElementTypeBelongsIsNotAStackallocSizeError()
    {
        var (_, _, findings) = Scan(
            (TokenKind.STACKALLOC, "stackalloc"), (TokenKind.LEFT_BRACKET, "["),
            (TokenKind.INTEGER_LITERAL, "3"), (TokenKind.RIGHT_BRACKET, "]"), (TokenKind.SEMICOLON, ";"));

        Assert.DoesNotContain(findings, finding => finding.Descriptor == ParserDiagnostics.StackallocSize);
    }

    [Fact]
    public void BrokenTuplePropertyDoesNotHideTheNextPropertyDefault()
    {
        var (source, offsets, findings) = Scan(
            (TokenKind.ABSTRACT, "abstract"), (TokenKind.IDENTIFIER, "A"), (TokenKind.LEFT_BRACE, "{"),
            (TokenKind.LEFT_PARENTHESIS, "("), (TokenKind.INT, "int"), (TokenKind.COMMA, ","),
            (TokenKind.INT, "int"), (TokenKind.RIGHT_PARENTHESIS, ")"), (TokenKind.IDENTIFIER, "Pair"),
            (TokenKind.LEFT_BRACE, "{"), (TokenKind.GET, "get"), (TokenKind.SUCH_THAT, "=>"),
            (TokenKind.SEMICOLON, ";"), (TokenKind.RIGHT_BRACE, "}"),
            (TokenKind.INT, "int"), (TokenKind.IDENTIFIER, "P"), (TokenKind.SUCH_THAT, "=>"),
            (TokenKind.INTEGER_LITERAL, "1"), (TokenKind.SEMICOLON, ";"), (TokenKind.RIGHT_BRACE, "}"));

        var markers = findings.Where(finding => finding.Descriptor == ParserDiagnostics.AbstractPropertyDefault)
            .Select(finding => Assert.IsType<SourceRange>(finding.Location)).ToArray();
        Assert.All(markers, marker => Assert.Same(source, marker.File.Text));
        Assert.Equal([(offsets[9], 1), (offsets[16], 2)], markers.Select(marker => (marker.Offset, marker.Length)));
        var incomplete = Assert.Single(findings, finding => finding.Descriptor == ParserDiagnostics.ParseIncomplete);
        Assert.Equal(offsets[12], Assert.IsType<SourcePoint>(incomplete.Location).Offset);
    }

    [Fact]
    public void AbstractIndexerAndPropertyBodiesAreRefusedWithOrWithoutAttributes()
    {
        var (source, offsets, findings) = Scan(
            (TokenKind.ABSTRACT, "abstract"), (TokenKind.IDENTIFIER, "A"), (TokenKind.LEFT_BRACE, "{"),
            (TokenKind.INT, "int"), (TokenKind.THIS, "this"), (TokenKind.LEFT_BRACKET, "["),
            (TokenKind.INT, "int"), (TokenKind.IDENTIFIER, "i"), (TokenKind.RIGHT_BRACKET, "]"),
            (TokenKind.LEFT_BRACE, "{"), (TokenKind.GET, "get"), (TokenKind.SUCH_THAT, "=>"),
            (TokenKind.INTEGER_LITERAL, "1"), (TokenKind.SEMICOLON, ";"), (TokenKind.RIGHT_BRACE, "}"),
            (TokenKind.LEFT_BRACKET, "["), (TokenKind.IDENTIFIER, "Foo"), (TokenKind.LEFT_PARENTHESIS, "("),
            (TokenKind.INTEGER_LITERAL, "1"), (TokenKind.RIGHT_PARENTHESIS, ")"), (TokenKind.RIGHT_BRACKET, "]"),
            (TokenKind.INT, "int"), (TokenKind.THIS, "this"), (TokenKind.LEFT_BRACKET, "["),
            (TokenKind.STRING, "string"), (TokenKind.IDENTIFIER, "i"), (TokenKind.RIGHT_BRACKET, "]"),
            (TokenKind.LEFT_BRACE, "{"), (TokenKind.GET, "get"), (TokenKind.SUCH_THAT, "=>"),
            (TokenKind.INTEGER_LITERAL, "1"), (TokenKind.SEMICOLON, ";"), (TokenKind.RIGHT_BRACE, "}"),
            (TokenKind.INT, "int"), (TokenKind.IDENTIFIER, "P"), (TokenKind.SUCH_THAT, "=>"),
            (TokenKind.INTEGER_LITERAL, "1"), (TokenKind.SEMICOLON, ";"),
            (TokenKind.LEFT_BRACKET, "["), (TokenKind.IDENTIFIER, "Foo"), (TokenKind.LEFT_PARENTHESIS, "("),
            (TokenKind.INTEGER_LITERAL, "1"), (TokenKind.RIGHT_PARENTHESIS, ")"), (TokenKind.RIGHT_BRACKET, "]"),
            (TokenKind.INT, "int"), (TokenKind.IDENTIFIER, "Q"), (TokenKind.SUCH_THAT, "=>"),
            (TokenKind.INTEGER_LITERAL, "1"), (TokenKind.SEMICOLON, ";"), (TokenKind.RIGHT_BRACE, "}"));

        Assert.All(findings, finding => Assert.Equal(ParserDiagnostics.AbstractPropertyDefault, finding.Descriptor));
        var markers = findings.Select(finding => Assert.IsType<SourceRange>(finding.Location)).ToArray();
        Assert.All(markers, marker => Assert.Same(source, marker.File.Text));
        Assert.Equal([(offsets[9], 1), (offsets[27], 1), (offsets[35], 2), (offsets[46], 2)],
            markers.Select(marker => (marker.Offset, marker.Length)));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AttributedAbstractIndexerBlockReportsAtTheAccessorList(bool hasCompleteBody)
    {
        (TokenKind Kind, string Text)[] returnValue = hasCompleteBody ? [(TokenKind.INTEGER_LITERAL, "1")] : [];
        var (source, offsets, findings) = Scan(
        [
            (TokenKind.ABSTRACT, "abstract"), (TokenKind.IDENTIFIER, "A"), (TokenKind.LEFT_BRACE, "{"),
            (TokenKind.LEFT_BRACKET, "["), (TokenKind.IDENTIFIER, "Foo"), (TokenKind.LEFT_PARENTHESIS, "("),
            (TokenKind.INTEGER_LITERAL, "1"), (TokenKind.RIGHT_PARENTHESIS, ")"), (TokenKind.RIGHT_BRACKET, "]"),
            (TokenKind.INT, "int"), (TokenKind.THIS, "this"), (TokenKind.LEFT_BRACKET, "["),
            (TokenKind.INT, "int"), (TokenKind.IDENTIFIER, "i"), (TokenKind.RIGHT_BRACKET, "]"),
            (TokenKind.LEFT_BRACE, "{"), (TokenKind.GET, "get"), (TokenKind.LEFT_BRACE, "{"),
            (TokenKind.RETURN, "return"), (TokenKind.INTEGER_LITERAL, "1"), (TokenKind.STAR, "*"), .. returnValue,
            (TokenKind.SEMICOLON, ";"), (TokenKind.RIGHT_BRACE, "}"), (TokenKind.RIGHT_BRACE, "}"), (TokenKind.RIGHT_BRACE, "}"),
        ]);

        AssertRangesAt(source, findings, ParserDiagnostics.AbstractPropertyDefault, [offsets[15]], 1);
        Assert.Equal(!hasCompleteBody, findings.Any(finding => finding.Descriptor == ParserDiagnostics.ParseIncomplete));
    }

    [Fact]
    public void AttributedAbstractSlotsAndDefaultMethodAreAccepted()
    {
        (TokenKind Kind, string Text)[] attribute =
        [
            (TokenKind.LEFT_BRACKET, "["), (TokenKind.IDENTIFIER, "Foo"), (TokenKind.LEFT_PARENTHESIS, "("),
            (TokenKind.INTEGER_LITERAL, "1"), (TokenKind.RIGHT_PARENTHESIS, ")"), (TokenKind.RIGHT_BRACKET, "]"),
        ];
        var (_, _, findings) = Scan(
        [
            (TokenKind.ABSTRACT, "abstract"), (TokenKind.IDENTIFIER, "A"), (TokenKind.LEFT_BRACE, "{"),
            .. attribute, (TokenKind.INT, "int"), (TokenKind.THIS, "this"), (TokenKind.LEFT_BRACKET, "["),
            (TokenKind.INT, "int"), (TokenKind.IDENTIFIER, "i"), (TokenKind.RIGHT_BRACKET, "]"),
            (TokenKind.LEFT_BRACE, "{"), (TokenKind.GET, "get"), (TokenKind.SEMICOLON, ";"), (TokenKind.RIGHT_BRACE, "}"),
            .. attribute, (TokenKind.INT, "int"), (TokenKind.IDENTIFIER, "P"),
            (TokenKind.LEFT_BRACE, "{"), (TokenKind.GET, "get"), (TokenKind.SEMICOLON, ";"), (TokenKind.RIGHT_BRACE, "}"),
            .. attribute, (TokenKind.INT, "int"), (TokenKind.IDENTIFIER, "M"),
            (TokenKind.LEFT_PARENTHESIS, "("), (TokenKind.RIGHT_PARENTHESIS, ")"),
            (TokenKind.LEFT_BRACE, "{"), (TokenKind.RETURN, "return"), (TokenKind.INTEGER_LITERAL, "1"),
            (TokenKind.SEMICOLON, ";"), (TokenKind.RIGHT_BRACE, "}"),
            (TokenKind.RIGHT_BRACE, "}"),
        ]);

        Assert.Empty(findings);
    }

    private static (SourceText Source, int[] Offsets, IReadOnlyList<Diagnostic> Findings) Scan(
        params (TokenKind Kind, string Text)[] tokens)
    {
        var source = new SourceText("scan.mist", string.Join(" ", tokens.Select(token => token.Text)));
        var offsets = new int[tokens.Length];
        var built = new List<Token>();
        var offset = 0;
        foreach(var (kind, text) in tokens.Append((TokenKind.EndOfFile, "")))
        {
            if(built.Count < offsets.Length)
            {
                offsets[built.Count] = offset;
            }

            built.Add(new Token(
                (int)kind, new SourceSpan(offset, text.Length),
                new LinePosition(1, offset + 1),
                new LinePosition(1, offset + text.Length + 1),
                TokenChannel.Default, text));
            offset = Math.Min(offset + text.Length + 1, source.Contents.Length);
        }

        var stream = new TokenStream(source, [.. built]);
        var diagnostics = new DiagnosticBag();

        _ = new MistParser().Parse(stream, diagnostics);

        return (source, offsets, diagnostics.Admitted);
    }

    private static void AssertRangesAt(
        SourceText source,
        IReadOnlyList<Diagnostic> findings,
        MistDiagnostic descriptor,
        int[] offsets,
        int length)
    {
        var ranges = findings
            .Where(finding => finding.Descriptor == descriptor)
            .Select(finding => Assert.IsType<SourceRange>(finding.Location))
            .ToList();

        Assert.All(ranges, range => Assert.Same(source, range.File.Text));
        Assert.Equal(offsets, ranges.Select(range => range.Offset));
        Assert.All(ranges, range => Assert.Equal(length, range.Length));
    }
}