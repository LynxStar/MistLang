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
        VoidCoalescingNode expression, ExpressionNode? assignmentValue)
    {
        var angles = new List<(Token Operator, AdditiveNode Left)>();
        CollectComparisonAngles(expression, angles);
        var targetAngleCount = angles.Count;
        if(assignmentValue is not null && angles.Any(angle => angle.Operator.Kind == (int)TokenKind.LESS_THAN))
        {
            while(assignmentValue is AssignmentFormExpressionNode form)
            {
                CollectComparisonAngles(form.Assignment.Target, angles);
                assignmentValue = form.Assignment.Group0?.Value;
            }
        }

        for(var i = 0; i < targetAngleCount && i + 1 < angles.Count; i++)
        {
            var (op, left) = angles[i];
            if(op.Kind != (int)TokenKind.LESS_THAN)
            {
                continue;
            }

            var start = tokens.IndexOf(op);
            var arguments = FindComparisonList(start, angles, i + 1);
            if(!arguments.IsEmpty)
            {
                yield return (left, arguments);
            }
        }
    }

    private static void CollectComparisonAngles(SyntaxNode node, List<(Token Operator, AdditiveNode Left)> angles)
    {
        if(node is RelationalComparisonRelationalNode comparison)
        {
            var left = comparison.Left;
            foreach(var group in comparison.Group0)
            {
                if((TokenKind)group.Operator.Kind is TokenKind.LESS_THAN or TokenKind.GREATER_THAN)
                {
                    angles.Add((group.Operator, left));
                }

                left = group.Right;
            }
        }
        else if(node is VoidCoalescingNode or LogicalOrNode or LogicalAndNode or EqualityNode)
        {
            foreach(var child in node.Children().OfType<SyntaxNode>())
            {
                CollectComparisonAngles(child, angles);
            }
        }
    }

    private ImmutableArray<SourceSpan> FindComparisonList(
        int start, List<(Token Operator, AdditiveNode Left)> angles, int first)
    {
        for(var i = first; i < angles.Count; i++)
        {
            var op = angles[i].Operator;
            if(op.Kind != (int)TokenKind.GREATER_THAN)
            {
                continue;
            }

            var close = tokens.IndexOf(op, start + 1);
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
                    if(expressions.IsEmpty || !CanReadAsTypeArgumentList(start, close, expressions, incomplete: true))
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

    private int FindTypeNameStart(int angle)
    {
        var first = angle - 1;
        while(first >= 2 && tokens[first - 1].Kind == (int)TokenKind.DOT
            && tokens[first - 2].Kind == (int)TokenKind.IDENTIFIER)
        {
            first -= 2;
        }

        return first;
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

    private bool CanReadAsTypeArgumentList(int start, int close, ImmutableArray<SourceSpan> expressions, bool incomplete = false)
    {
        var typeStart = incomplete ? FindTypeNameStart(start) : -1;
        var construction = typeStart > 0 && tokens[typeStart - 1].Kind == (int)TokenKind.NEW;
        var repairedTokens = ReplaceExpressions(construction ? typeStart - 1 : 0, start, tokens.Length, expressions);
        var trial = new TokenStream(stream.Source, repairedTokens);
        var trialDiagnostics = new Storm.Runtime.DiagnosticBag();
        SyntaxNode? root = construction
            ? Generated.MistParser.ParsePrimary(trial, trialDiagnostics)
            : Generated.MistParser.ParseCompilationUnit(trial, trialDiagnostics);
        var open = tokens[start].Span.Start;
        var end = tokens[close].Span.End;
        if(root is not null && ContainsList(root, open, end))
        {
            return true;
        }

        if(typeStart < 0 || construction)
        {
            return false;
        }

        var fieldTrial = new TokenStream(stream.Source, [.. repairedTokens.AsSpan()[typeStart..]]);
        var field = Generated.MistParser.ParseFieldDeclaration(fieldTrial, new Storm.Runtime.DiagnosticBag());
        return (field?.Type is { } type && ContainsList(type, open, end))
            || CanReadAsParameterType(repairedTokens, typeStart, open, end);
    }

    private bool CanReadAsParameterType(ImmutableArray<Token> repairedTokens, int typeStart, int open, int end)
    {
        var parameter = ReadParameter([.. repairedTokens.AsSpan()[typeStart..]], out var parameterLength);
        var afterParameter = typeStart + parameterLength;
        if(parameter is null || !ContainsList(parameter.Type, open, end)
            || repairedTokens[afterParameter].Kind != (int)TokenKind.COMMA)
        {
            return false;
        }

        var nextStart = tokens.IndexOf(repairedTokens[afterParameter]) + 1;
        var listEnd = FindParameterListEnd(nextStart);
        if(listEnd < 0 || !CanReadFollowingParameter(nextStart, listEnd))
        {
            return false;
        }

        // Elide later parameters in the trial so their errors cannot hide this parameter's type.
        var trial = new TokenStream(stream.Source, [.. repairedTokens.AsSpan()[..afterParameter], .. tokens.AsSpan()[listEnd..]]);
        var root = Generated.MistParser.ParseCompilationUnit(trial, new Storm.Runtime.DiagnosticBag());
        return root is not null && ContainsParameterType(root, open, end);
    }

    private ParameterNode? ReadParameter(ImmutableArray<Token> trialTokens, out int length)
    {
        var trial = new TokenStream(stream.Source, trialTokens);
        var parameter = Generated.MistParser.ParseParameter(trial, new Storm.Runtime.DiagnosticBag());
        length = Generated.MistParser.LastPosition;
        return length < trialTokens.Length
            && (TokenKind)trialTokens[length].Kind is TokenKind.COMMA or TokenKind.RIGHT_PARENTHESIS or TokenKind.RIGHT_BRACKET
            ? parameter
            : null;
    }

    private bool CanReadFollowingParameter(int start, int end)
    {
        if(ReadParameter([.. tokens.AsSpan()[start..(end + 1)]], out _) is not null)
        {
            return true;
        }

        var farthest = start + Generated.MistParser.FarthestPosition;
        for(var open = Math.Min(farthest, end - 1); open >= start; open--)
        {
            if(tokens[open].Kind != (int)TokenKind.LESS_THAN)
            {
                continue;
            }

            for(var close = open + 1; close < end; close++)
            {
                if(tokens[close].Kind != (int)TokenKind.GREATER_THAN)
                {
                    continue;
                }

                var expressions = ReadExpressions(open, close);
                if(!expressions.IsEmpty
                    && ReadParameter(ReplaceExpressions(start, open, end + 1, expressions), out _) is { } parameter
                    && ContainsList(parameter.Type, tokens[open].Span.Start, tokens[close].Span.End))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private int FindParameterListEnd(int start)
    {
        var depth = 0;
        for(var index = start; index < tokens.Length; index++)
        {
            switch((TokenKind)tokens[index].Kind)
            {
                case TokenKind.LEFT_PARENTHESIS or TokenKind.LEFT_BRACKET or TokenKind.LEFT_BRACE:
                    depth++;
                    break;

                case TokenKind.RIGHT_PARENTHESIS or TokenKind.RIGHT_BRACKET when depth == 0:
                    return index;

                case TokenKind.RIGHT_BRACE or TokenKind.SEMICOLON when depth == 0:
                case TokenKind.EndOfFile:
                    return -1;

                case TokenKind.RIGHT_PARENTHESIS or TokenKind.RIGHT_BRACKET or TokenKind.RIGHT_BRACE:
                    depth--;
                    break;
            }
        }

        return -1;
    }

    private ImmutableArray<Token> ReplaceExpressions(int firstToken, int start, int end, ImmutableArray<SourceSpan> expressions)
    {
        var repaired = ImmutableArray.CreateBuilder<Token>();
        repaired.AddRange(tokens.AsSpan()[firstToken..start]);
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

        repaired.AddRange(tokens.AsSpan()[index..end]);
        return repaired.ToImmutable();
    }

    private static bool ContainsParameterType(SyntaxNode node, int start, int end)
    {
        return (node is ParameterNode parameter && ContainsList(parameter.Type, start, end))
            || node.Children().Any(child => child is not null && ContainsParameterType(child, start, end));
    }

    private static bool ContainsList(SyntaxNode node, int start, int end)
    {
        return (node is TypeArgumentListNode && node.Span.Start == start && node.Span.End == end)
            || node.Children().Any(child => child is not null && ContainsList(child, start, end));
    }
}