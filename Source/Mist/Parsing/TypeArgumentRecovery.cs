using System.Collections.Immutable;

using Mist.Common.Diagnostics;
using Mist.Common.Source;
using Mist.Generated;

using Storm.Runtime;

using DiagnosticBag = Mist.Common.Diagnostics.DiagnosticBag;
using SourceSpan = Storm.Runtime.SourceSpan;
using SourceText = Mist.Common.Source.SourceText;

namespace Mist.Parsing;

internal sealed class TypeArgumentRecovery(TokenStream stream, SourceText source, DiagnosticBag diagnostics)
{
    private readonly ImmutableArray<Token> tokens = stream.DefaultChannelTokens;

    public bool ReportIncomplete(int farthest)
    {
        for(var start = farthest; start >= 0; start--)
        {
            var kind = (TokenKind)tokens[start].Kind;
            if(kind is TokenKind.SEMICOLON or TokenKind.LEFT_BRACE or TokenKind.RIGHT_BRACE)
            {
                break;
            }

            if(kind == TokenKind.LESS_THAN && TryReportIncompleteList(start))
            {
                return true;
            }
        }

        return false;
    }

    public IEnumerable<(AdditiveNode Operand, ImmutableArray<SourceSpan> Arguments)> FindAmbiguousTypeArguments(
        RelationalComparisonRelationalNode comparison)
    {
        for(var i = 0; i + 1 < comparison.Group0.Length; i++)
        {
            if(comparison.Group0[i].Operator.Kind != (int)TokenKind.LESS_THAN)
            {
                continue;
            }

            var start = tokens.IndexOf(comparison.Group0[i].Operator);
            var arguments = FindComparisonList(start, comparison.Group0.AsSpan()[(i + 1)..]);
            if(!arguments.IsEmpty)
            {
                yield return (i == 0 ? comparison.Left : comparison.Group0[i - 1].Right, arguments);
            }
        }
    }

    private ImmutableArray<SourceSpan> FindComparisonList(
        int start, ReadOnlySpan<RelationalComparisonRelationalNodeGroup0> operators)
    {
        foreach(var group in operators)
        {
            if(group.Operator.Kind != (int)TokenKind.GREATER_THAN)
            {
                continue;
            }

            var close = tokens.IndexOf(group.Operator, start + 1);
            if(close < 0 || (TokenKind)tokens[close + 1].Kind is not (TokenKind.LEFT_PARENTHESIS or TokenKind.IDENTIFIER))
            {
                continue;
            }

            var arguments = ReadExpressions(start, close);
            if(!arguments.IsEmpty && CanReadAsTypeArgumentList(start, close, arguments))
            {
                return arguments;
            }
        }

        return [];
    }

    private bool TryReportIncompleteList(int start)
    {
        var depth = 0;
        for(var close = start + 1; close < tokens.Length; close++)
        {
            switch((TokenKind)tokens[close].Kind)
            {
                case TokenKind.GREATER_THAN when depth == 0:
                    var expressions = ReadExpressions(start, close);
                    if(expressions.IsEmpty || !CanReadAsTypeArgumentList(start, close, expressions))
                    {
                        break;
                    }

                    foreach(var expression in expressions)
                    {
                        diagnostics.ReportTyped(ParserDiagnostics.ParseError,
                            new SourceRange(new SourceIdentity(source), expression.Start, expression.Length),
                            new TextValue(ParserDiagnostics.NameDependentArgument));
                    }

                    return true;

                case TokenKind.LEFT_PARENTHESIS or TokenKind.LEFT_BRACKET or TokenKind.LEFT_BRACE:
                    depth++;
                    break;

                case TokenKind.RIGHT_PARENTHESIS or TokenKind.RIGHT_BRACKET or TokenKind.RIGHT_BRACE:
                    if(depth == 0)
                    {
                        return false;
                    }

                    depth--;
                    break;

                case TokenKind.SEMICOLON when depth == 0:
                case TokenKind.EndOfFile:
                    return false;
            }
        }

        return false;
    }

    private ImmutableArray<SourceSpan> ReadExpressions(int start, int close)
    {
        // Mark exactly one candidate delimiter so the ordinary expression grammar can consume any earlier greater-than operators.
        var angle = tokens[close];
        var boundary = new Token((int)TokenKind.RIGHT_BRACE, angle.Span, angle.Start, angle.End, TokenChannel.Default, angle.Lexeme);
        var trial = new TokenStream(stream.Source, [.. tokens.AsSpan()[start..close], boundary]);
        var trialDiagnostics = new Storm.Runtime.DiagnosticBag();
        var list = Generated.MistParser.ParseRecoveringTypeArgumentList(trial, trialDiagnostics);
        if(list is null || trialDiagnostics.Entries.Count > 0)
        {
            return [];
        }

        return [.. list.RecoveringTypeArguments.Prepend(list.RecoveringTypeArgument)
            .OfType<ExpressionTypeArgumentRecoveringTypeArgumentNode>()
            .Select(argument => argument.Span)];
    }

    private bool CanReadAsTypeArgumentList(int start, int close, ImmutableArray<SourceSpan> expressions)
    {
        var repaired = ImmutableArray.CreateBuilder<Token>();
        repaired.AddRange(tokens.AsSpan()[..start]);
        var index = start;
        foreach(var expression in expressions)
        {
            while(tokens[index].Span.Start < expression.Start)
            {
                repaired.Add(tokens[index++]);
            }

            var first = tokens[index];
            do
            {
                index++;
            }
            while(tokens[index].Span.Start < expression.End);

            repaired.Add(new Token((int)TokenKind.INTEGER_LITERAL, expression, first.Start, tokens[index - 1].End, TokenChannel.Default, "0"));
        }

        repaired.AddRange(tokens.AsSpan()[index..]);
        var root = Generated.MistParser.ParseCompilationUnit(new TokenStream(stream.Source, repaired.ToImmutable()), new Storm.Runtime.DiagnosticBag());
        var open = tokens[start].Span.Start;
        var end = tokens[close].Span.End;
        return root is not null && ContainsList(root, open, end);
    }

    private static bool ContainsList(SyntaxNode node, int start, int end)
    {
        return (node is TypeArgumentListNode && node.Span.Start == start && node.Span.End == end)
            || node.Children().Any(child => child is not null && ContainsList(child, start, end));
    }
}