using System.Collections.Immutable;
using Mist.Common.Diagnostics;
using Mist.Common.Source;
using Mist.Lexing;
using Mist.Lexing.Contracts;
using Mist.Parsing.Contracts;

using TokenKind = Mist.Generated.TokenKind;

namespace Mist.Parsing;

public sealed partial class MistParser : IParser
{
    public ParseResult Parse(TokenStream tokens, DiagnosticBag diagnostics)
    {
        diagnostics.Stage = PipelineStage.Parsing;
        var processedTokens = ReclassifyKeywordsInQualifiedNames(tokens.AllTokens);

        var stormDiagnostics = new Storm.Runtime.DiagnosticBag();
        var stormTokenStream = new Storm.Runtime.TokenStream(
            new Storm.Runtime.SourceText(tokens.Source.Path, tokens.Source.Contents),
            processedTokens);

        (Storm.Runtime.SyntaxNode? Root, int End, int Farthest) parse = default;
        try
        {
            parse = Grammar.Read(stormTokenStream, Generated.MistParser.ParseCompilationUnit, stormDiagnostics);
        }
        catch(NotImplementedException)
        {
            diagnostics.ReportTyped(ParserDiagnostics.ParseStub, new FileOnly(tokens.Source.Path));
        }

        foreach(var entry in stormDiagnostics.Entries)
        {
            diagnostics.ReportTyped(ParserDiagnostics.ParseError, StormEntryLocation.Of(tokens.Source, entry.FilePath, entry.Line, entry.Column), new TextValue(entry.Message));
        }

        // The PEG parser backtracks out of a failed `stackalloc T[n]` alternative and keeps only a
        // generic MIST0123, so a token scan reports the missing or empty size.
        DetectStackallocSizeErrors(stormTokenStream, tokens.Source, diagnostics);

        DetectRemovedInterfaceKeyword(tokens, diagnostics);

        DetectRemovedTraitKeyword(tokens, diagnostics);

        DetectPropertyDefaultInAbstract(parse.Root, stormTokenStream, tokens.Source, diagnostics);

        if(parse.Root is { } root)
        {
            var recovery = new TypeArgumentRecovery(stormTokenStream, tokens.Source, diagnostics);
            // The CompilationUnit rule leaves the EOF sentinel unconsumed, so it is not counted.
            var defaultTokens = tokens.DefaultChannelTokens;
            var contentTokenCount = defaultTokens.Length > 0
                && defaultTokens[^1].Kind == (int)TokenKind.EndOfFile
                ? defaultTokens.Length - 1
                : defaultTokens.Length;

            if(parse.End < contentTokenCount)
            {
                var farthest = Math.Min(parse.Farthest, defaultTokens.Length - 1);
                if(!recovery.ReportIncomplete(farthest))
                {
                    var unconsumedToken = defaultTokens[farthest];
                    var described = unconsumedToken.Kind == (int)TokenKind.EndOfFile ? "end of file" : $"'{unconsumedToken.Lexeme}'";
                    diagnostics.ReportTyped(ParserDiagnostics.ParseIncomplete, TokenLocation(tokens.Source, unconsumedToken, point: true), new TextValue(described), new QuantityValue(unconsumedToken.Start.Line));
                }
            }

            ValidateSyntax(root, new ParsedOrigin(tokens.Source), diagnostics, recovery);
        }

        return new ParseResult(
            tokens.Source,
            tokens,
            Root: parse.Root,
            Diagnostics: ImmutableArray<Diagnostic>.Empty);
    }

    private static void ValidateSyntax(
        Storm.Runtime.SyntaxNode root,
        ParsedOrigin origin,
        DiagnosticBag diagnostics,
        TypeArgumentRecovery recovery,
        Generated.ExpressionNode? assignmentValue = null)
    {
        root.Origin ??= origin;
        ParserSyntaxRefusals.Check(root, diagnostics);

        if(root is Generated.IHasModifiersNode hasModifiers)
        {
            CheckModifiers(hasModifiers, diagnostics);
        }

        if(root is Generated.VoidCoalescingNode expression)
        {
            foreach(var (operand, arguments) in recovery.FindAmbiguousTypeArguments(expression, assignmentValue))
            {
                operand.Origin = origin with { AmbiguousTypeArgumentSpans = arguments };
            }
        }

        foreach(var child in root.Children())
        {
            if(child is not null)
            {
                var value = root is Generated.AssignmentNode assignment && ReferenceEquals(child, assignment.Target)
                    ? assignment.Group0?.Value
                    : null;
                ValidateSyntax(child, origin, diagnostics, recovery, value);
            }
        }

        var expressions = root switch
        {
            Generated.ArgumentListNode { Arguments.Length: > 0 } arguments => Generated.ArgumentListNodeExtensions.GetAllExpressions(arguments),
            Generated.ArrayElementListNode { Expressions.Length: > 0 } array => array.Expressions.Prepend(array.First),
            Generated.TupleLiteralExpressionPrimaryNode tuple => tuple.Children()
                .SelectMany(element => element.Children().OfType<Generated.ExpressionNode>()),
            _ => null,
        };
        if(expressions is not null)
        {
            foreach(var (operand, arguments, end) in recovery.FindSplitCallTypeArguments(expressions))
            {
                operand.Origin = origin with { AmbiguousTypeArgumentSpans = arguments, SplitTypeArgumentListEnd = end };
            }
        }
    }

    private static void CheckModifiers(
        Generated.IHasModifiersNode node,
        DiagnosticBag diagnostics)
    {
        if(AccessModifierSyntax.CountAccessModifiers(node.Modifiers) > 1)
        {
            diagnostics.ReportAtNodeTyped(ParserDiagnostics.MultipleAccessModifiers, (Storm.Runtime.SyntaxNode)node, null);
        }
    }

    private static void DetectStackallocSizeErrors(Storm.Runtime.TokenStream stream, SourceText source, DiagnosticBag diagnostics)
    {
        var tokens = stream.DefaultChannelTokens;
        var trialLimit = 0;
        for(var i = 0; i < tokens.Length; i++)
        {
            if(tokens[i].Kind != (int)TokenKind.STACKALLOC)
            {
                continue;
            }

            if(i >= trialLimit)
            {
                trialLimit = FindStackallocTrialLimit(tokens, i + 1);
            }

            var (type, end, _) = Grammar.ReadAt(stream, i + 1, Generated.MistParser.ParseElementTypeRef, trialLimit);
            if(type is null or Generated.ResultlessFuncElementTypeRefElementTypeRefNode
                { ResultlessFunctionType: Generated.BareKeywordFunctionTypeResultlessFunctionTypeNode })
            {
                continue;
            }

            if(type is Generated.NamedElementTypeRefElementTypeRefNode
                && end < tokens.Length && tokens[end].Kind == (int)TokenKind.LESS_THAN)
            {
                var recoveredEnd = TypeArgumentRecovery.FindListEnd(stream, end, trialLimit);
                if(recoveredEnd is not { } afterList || afterList >= tokens.Length
                    || tokens[afterList].Kind != (int)TokenKind.LEFT_BRACKET)
                {
                    continue;
                }

                end = afterList;
            }

            if(end >= tokens.Length || tokens[end].Kind != (int)TokenKind.LEFT_BRACKET
                || (end + 1 < tokens.Length && tokens[end + 1].Kind == (int)TokenKind.RIGHT_BRACKET))
            {
                diagnostics.ReportTyped(ParserDiagnostics.StackallocSize, TokenLocation(source, tokens[i], point: false));
            }
        }
    }

    // ElementTypeRef cannot consume statement or block delimiters, so the trial retains the first such delimiter as lookahead.
    private static int FindStackallocTrialLimit(ImmutableArray<Storm.Runtime.Token> tokens, int start)
    {
        for(var i = start; i < tokens.Length; i++)
        {
            if((TokenKind)tokens[i].Kind is TokenKind.SEMICOLON or TokenKind.LEFT_BRACE or TokenKind.RIGHT_BRACE or TokenKind.EndOfFile)
            {
                return i + 1;
            }
        }

        return tokens.Length;
    }

    private static Location TokenLocation(SourceText source, Storm.Runtime.Token token, bool point)
    {
        var identity = new SourceIdentity(source);
        return point ? new SourcePoint(identity, token.Span.Start) : new SourceRange(identity, token.Span.Start, token.Span.Length);
    }

    private static void DetectRemovedInterfaceKeyword(TokenStream tokens, DiagnosticBag diagnostics)
    {
        var defaultTokens = tokens.DefaultChannelTokens;
        var identifierKind = (int)TokenKind.IDENTIFIER;

        for(var i = 0; i < defaultTokens.Length; i++)
        {
            if(defaultTokens[i].Kind == identifierKind
                && defaultTokens[i].Lexeme == "interface")
            {
                diagnostics.ReportTyped(ParserDiagnostics.RemovedInterfaceKeyword, TokenLocation(tokens.Source, defaultTokens[i], point: false));
            }
        }
    }

    private static void DetectRemovedTraitKeyword(TokenStream tokens, DiagnosticBag diagnostics)
    {
        var defaultTokens = tokens.DefaultChannelTokens;
        var identifierKind = (int)TokenKind.IDENTIFIER;

        for(var i = 0; i < defaultTokens.Length; i++)
        {
            if(defaultTokens[i].Kind == identifierKind
                && defaultTokens[i].Lexeme == "trait")
            {
                diagnostics.ReportTyped(ParserDiagnostics.RemovedTraitKeyword, TokenLocation(tokens.Source, defaultTokens[i], point: false));
            }
        }
    }

    private static ImmutableArray<Storm.Runtime.Token> ReclassifyKeywordsInQualifiedNames(
        ImmutableArray<Storm.Runtime.Token> tokens)
    {
        ImmutableArray<Storm.Runtime.Token>.Builder? result = null;
        var inName = false;
        for(var i = 0; i < tokens.Length; i++)
        {
            var token = tokens[i];
            if(token.Channel != Storm.Runtime.TokenChannel.Default)
            {
                continue;
            }

            var kind = (TokenKind)token.Kind;
            if(inName && kind is TokenKind.IDENTIFIER or TokenKind.DOT)
            {
                continue;
            }

            // Storm numbers tokens in import order. tokens.storm imports keywords first, then operators starting at WHITESPACE.
            if(inName && kind is >= TokenKind.NAMESPACE and < TokenKind.WHITESPACE)
            {
                result ??= tokens.ToBuilder();
                result[i] = new Storm.Runtime.Token((int)TokenKind.IDENTIFIER, token.Span, token.Start, token.End, token.Channel, token.Lexeme);
                continue;
            }

            inName = kind is TokenKind.USING or TokenKind.NAMESPACE;
        }

        return result?.MoveToImmutable() ?? tokens;
    }
}