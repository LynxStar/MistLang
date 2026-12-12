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
        for(var index = farthest; index >= 0; index--)
        {
            var kind = (TokenKind)tokens[index].Kind;
            if(kind is TokenKind.SEMICOLON or TokenKind.LEFT_BRACE or TokenKind.RIGHT_BRACE)
            {
                break;
            }

            if(kind == TokenKind.LESS_THAN && TryReportList(index))
            {
                return true;
            }
        }

        return false;
    }

    public void CheckComparison(RelationalComparisonRelationalNode comparison)
    {
        if(comparison.Group0.Length < 2
            || comparison.Group0[0].Operator.Kind != (int)TokenKind.LESS_THAN
            || comparison.Group0[^1].Operator.Kind != (int)TokenKind.GREATER_THAN)
        {
            return;
        }

        // Check both angles from the same comparison chain so a comma between call arguments stays a separator.
        var start = tokens.IndexOf(comparison.Group0[0].Operator);
        if(start >= 0)
        {
            _ = TryReportList(start, comparison.Group0[^1].Operator.Span.End);
        }
    }

    private bool TryReportList(int start, int? close = null)
    {
        var trialDiagnostics = new Storm.Runtime.DiagnosticBag();
        var list = Generated.MistParser.ParseRecoveringTypeArgumentList(new TokenStream(stream.Source, tokens[start..]), trialDiagnostics);
        if(list is null || (close is not null && list.Span.End != close) || trialDiagnostics.Entries.Count > 0)
        {
            return false;
        }

        var expressions = list.RecoveringTypeArguments.Prepend(list.RecoveringTypeArgument)
            .OfType<ExpressionTypeArgumentRecoveringTypeArgumentNode>()
            .Select(argument => argument.Span)
            .ToArray();
        if(expressions.Length == 0 || !CanReadAsTypeArgumentList(start, list.Span, expressions))
        {
            return false;
        }

        foreach(var expression in expressions)
        {
            diagnostics.ReportTyped(ParserDiagnostics.ParseError,
                new SourceRange(new SourceIdentity(source), expression.Start, expression.Length),
                new TextValue("Expressions are not supported in dependent type argument positions. Use a literal value, a const reference or a name: give the value to a variable and name the variable."));
        }

        return true;
    }

    private bool CanReadAsTypeArgumentList(int start, SourceSpan list, SourceSpan[] expressions)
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
        return root is not null && ContainsList(root, list);
    }

    private static bool ContainsList(SyntaxNode node, SourceSpan list)
    {
        return (node is TypeArgumentListNode && node.Span.Start == list.Start && node.Span.End == list.End)
            || node.Children().Any(child => child is not null && ContainsList(child, list));
    }
}