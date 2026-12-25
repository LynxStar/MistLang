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

    public IEnumerable<(BitwiseOrNode Operand, ImmutableArray<SourceSpan> Arguments)> FindAmbiguousTypeArguments(
        VoidCoalescingNode expression, ExpressionNode? assignmentValue)
    {
        var angles = new List<(Token Operator, BitwiseOrNode Left)>();
        CollectComparisonAngles(expression, angles);
        var targetAngleCount = angles.Count;
        if(assignmentValue is not null && angles.Any(angle => angle.Operator.Kind == (int)TokenKind.LESS_THAN))
        {
            CollectAssignmentAngles(assignmentValue, angles);
        }

        for(var i = 0; i < targetAngleCount && i + 1 < angles.Count; i++)
        {
            var (op, left) = angles[i];
            if(op.Kind != (int)TokenKind.LESS_THAN)
            {
                continue;
            }

            var start = tokens.IndexOf(op);
            var (arguments, _) = FindComparisonList(start, angles, i + 1);
            if(!arguments.IsEmpty)
            {
                yield return (left, arguments);
            }
        }
    }

    public IEnumerable<(BitwiseOrNode Operand, ImmutableArray<SourceSpan> Arguments, int End)> FindSplitCallTypeArguments(
        IEnumerable<ExpressionNode> expressions)
    {
        var angles = new List<(Token Operator, BitwiseOrNode Left)>();
        var openings = new List<(int Angle, int AfterArgument)>();
        foreach(var expression in expressions)
        {
            var first = angles.Count;
            CollectAssignmentAngles(expression, angles);
            for(var i = first; i < angles.Count; i++)
            {
                var (op, left) = angles[i];
                if(op.Kind == (int)TokenKind.LESS_THAN && left.Origin is ParsedOrigin { AmbiguousTypeArgumentSpans.IsEmpty: true })
                {
                    openings.Add((i, angles.Count));
                }
            }
        }

        foreach(var (angle, afterArgument) in openings)
        {
            var (op, left) = angles[angle];
            var (arguments, end) = FindComparisonList(tokens.IndexOf(op), angles, afterArgument, requireCall: true);
            if(!arguments.IsEmpty)
            {
                yield return (left, arguments, end);
            }
        }
    }

    private static void CollectAssignmentAngles(ExpressionNode? expression, List<(Token Operator, BitwiseOrNode Left)> angles)
    {
        while(expression is AssignmentFormExpressionNode form)
        {
            CollectComparisonAngles(form.Assignment.Target, angles);
            expression = form.Assignment.Group0?.Value;
        }
    }

    private static void CollectComparisonAngles(SyntaxNode node, List<(Token Operator, BitwiseOrNode Left)> angles)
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

    private (ImmutableArray<SourceSpan> Arguments, int End) FindComparisonList(
        int start, List<(Token Operator, BitwiseOrNode Left)> angles, int first, bool requireCall = false)
    {
        for(var i = first; i < angles.Count; i++)
        {
            var op = angles[i].Operator;
            if(op.Kind != (int)TokenKind.GREATER_THAN)
            {
                continue;
            }

            var close = tokens.IndexOf(op, start + 1);
            if(close < 0)
            {
                continue;
            }

            var following = (TokenKind)tokens[close + 1].Kind;
            if(following != TokenKind.LEFT_PARENTHESIS && (requireCall || following != TokenKind.IDENTIFIER))
            {
                continue;
            }

            var arguments = ReadExpressions(tokens, start, close);
            if(!arguments.IsEmpty && CanReadAsTypeArgumentList(start, close, arguments))
            {
                return (arguments, op.Span.End);
            }
        }

        return ([], 0);
    }

    private bool TryReportIncompleteList(int start)
    {
        var depth = 0;
        for(var close = start + 1; close < tokens.Length; close++)
        {
            switch((TokenKind)tokens[close].Kind)
            {
                case TokenKind.GREATER_THAN when depth == 0:
                    var expressions = ReadExpressions(tokens, start, close);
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

    private ImmutableArray<SourceSpan> ReadExpressions(ImmutableArray<Token> input, int start, int close)
    {
        // Mark exactly one candidate delimiter so the ordinary expression grammar can consume any earlier greater-than operators.
        var angle = input[close];
        var boundary = new Token((int)TokenKind.RIGHT_BRACE, angle.Span, angle.Start, angle.End, TokenChannel.Default, angle.Lexeme);
        var trial = new TokenStream(stream.Source, [.. input.AsSpan()[start..close], boundary]);
        var trialDiagnostics = new Storm.Runtime.DiagnosticBag();
        var list = Generated.MistParser.ParseRecoveringTypeArgumentList(trial, trialDiagnostics);
        if(list is null || trialDiagnostics.Entries.Count > 0 || Generated.MistParser.LastPosition != close - start + 1)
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
        var repairedTokens = ReplaceExpressions(tokens, construction ? typeStart - 1 : 0, start, expressions);
        var trial = new TokenStream(stream.Source, repairedTokens);
        var trialDiagnostics = new Storm.Runtime.DiagnosticBag();
        SyntaxNode? root = construction
            ? Generated.MistParser.ParsePrimary(trial, trialDiagnostics)
            : Generated.MistParser.ParseCompilationUnit(trial, trialDiagnostics);
        var boundary = new TypeArgumentListBoundary(tokens[start].Span.Start, tokens[close].Span.End);
        if(root is not null && ContainsList(root, boundary))
        {
            return true;
        }

        if(typeStart < 0 || construction)
        {
            return false;
        }

        var fieldTrial = new TokenStream(stream.Source, [.. repairedTokens.AsSpan()[typeStart..]]);
        var field = Generated.MistParser.ParseFieldDeclaration(fieldTrial, new Storm.Runtime.DiagnosticBag());
        return (field?.Type is { } type && ContainsList(type, boundary))
            || CanReadAsParameterType(repairedTokens, start, boundary);
    }

    private bool CanReadAsParameterType(ImmutableArray<Token> repairedTokens, int angle, TypeArgumentListBoundary boundary)
    {
        foreach(var listStart in FindParameterListStarts(angle))
        {
            var listEnd = FindParameterListEnd(repairedTokens, listStart);
            if(listEnd < 0 || repairedTokens[listEnd].Span.Start < boundary.End)
            {
                continue;
            }

            ImmutableArray<Token> parameterTokens = [.. repairedTokens.AsSpan()[listStart..(listEnd + 1)]];
            var parameters = RepairParameterList(parameterTokens, boundary, allowPrefixes: false);
            if(parameters.IsEmpty)
            {
                parameters = RepairParameterList(parameterTokens, boundary, allowPrefixes: true);
            }

            if(parameters.IsEmpty)
            {
                continue;
            }

            ImmutableArray<Token> trial = [
                .. repairedTokens.AsSpan()[..listStart], .. parameters, .. repairedTokens.AsSpan()[(listEnd + 1)..],
            ];
            if(ContainsParameterTypeInCompilationUnit(trial, boundary)
                || CanReadParameterDeclarationPrefix(trial, listStart + parameters.Length, boundary))
            {
                return true;
            }
        }

        return false;
    }

    private bool CanReadParameterDeclarationPrefix(ImmutableArray<Token> input, int afterParameters, TypeArgumentListBoundary boundary)
    {
        var prefixEnd = FindParameterDeclarationPrefixEnd(input, afterParameters);
        if(prefixEnd < 0)
        {
            return false;
        }

        // Close the trial scopes at the declaration so later syntax cannot hide its parameter types.
        var prefix = input.AsSpan()[..prefixEnd];
        var openBraces = 0;
        foreach(var token in prefix)
        {
            switch((TokenKind)token.Kind)
            {
                case TokenKind.LEFT_BRACE or TokenKind.INTERPOLATION_OPEN:
                    openBraces++;
                    break;
                case TokenKind.RIGHT_BRACE:
                    openBraces--;
                    break;
            }
        }

        var last = prefix[^1];
        var closingBrace = new Token((int)TokenKind.RIGHT_BRACE, new SourceSpan(last.Span.End, 0),
            last.End, last.End, TokenChannel.Default, "}");
        return ContainsParameterTypeInCompilationUnit([.. prefix, .. Enumerable.Repeat(closingBrace, Math.Max(0, openBraces))],
            boundary);
    }

    private int FindParameterDeclarationPrefixEnd(ImmutableArray<Token> input, int afterParameters)
    {
        var hasAccessors = input[afterParameters - 1].Kind == (int)TokenKind.RIGHT_BRACKET;
        var index = afterParameters;
        while(index < input.Length)
        {
            var kind = (TokenKind)input[index].Kind;
            if(kind == TokenKind.SEMICOLON || (kind == TokenKind.LEFT_BRACE && !hasAccessors))
            {
                return index + 1;
            }

            if(kind is not (TokenKind.WITH or TokenKind.WHERE or TokenKind.COLON or TokenKind.LEFT_BRACE))
            {
                return -1;
            }

            var tail = new TokenStream(stream.Source, input[index..]);
            var tailDiagnostics = new Storm.Runtime.DiagnosticBag();
            SyntaxNode? part = kind switch
            {
                TokenKind.WITH => Generated.MistParser.ParseWithClause(tail, tailDiagnostics),
                TokenKind.WHERE => Generated.MistParser.ParseWhereClause(tail, tailDiagnostics),
                TokenKind.COLON => Generated.MistParser.ParseConstructorChain(tail, tailDiagnostics),
                _ => Generated.MistParser.ParseIndexerBody(tail, tailDiagnostics),
            };
            if(part is null)
            {
                return -1;
            }

            index += Generated.MistParser.LastPosition;
            if(part is IndexerBodyNode)
            {
                return index;
            }
        }

        return -1;
    }

    private bool ContainsParameterTypeInCompilationUnit(ImmutableArray<Token> input, TypeArgumentListBoundary boundary)
    {
        var trial = new TokenStream(stream.Source, input);
        var root = Generated.MistParser.ParseCompilationUnit(trial, new Storm.Runtime.DiagnosticBag());
        return root is not null && ContainsParameterType(root, boundary);
    }

    private ImmutableArray<Token> RepairParameterList(ImmutableArray<Token> input, TypeArgumentListBoundary boundary,
        bool allowPrefixes)
    {
        var repairs = new List<TypeArgumentListBoundary> { boundary };
        var parameters = ReadParameterList(input, out var failure);
        while(parameters is null)
        {
            if(!TryRepairParameterSlot(input, failure, allowPrefixes, out var repaired, out var range))
            {
                return [];
            }

            repairs.Add(range);
            input = repaired;
            parameters = ReadParameterList(input, out failure);
        }

        return repairs.All(repair => ContainsParameterType(parameters, repair)) ? input : [];
    }

    private ParameterListNode? ReadParameterList(ImmutableArray<Token> input, out int failure)
    {
        var trial = new TokenStream(stream.Source, input);
        var parameters = Generated.MistParser.ParseParameterList(trial, new Storm.Runtime.DiagnosticBag());
        failure = Math.Min(Generated.MistParser.FarthestPosition, input.Length - 1);
        return Generated.MistParser.LastPosition == input.Length - 1 ? parameters : null;
    }

    private bool TryRepairParameterSlot(ImmutableArray<Token> input, int failure, bool allowPrefixes, out ImmutableArray<Token> repaired,
        out TypeArgumentListBoundary boundary)
    {
        var failureOffset = input[failure].Span.Start;
        repaired = [];
        boundary = default;
        for(var open = failure; open >= 0; open--)
        {
            if(input[open].Kind != (int)TokenKind.LESS_THAN)
            {
                continue;
            }

            // A comma lets this trial repair an argument while later arguments are still malformed.
            var bestProgress = failureOffset;
            for(var close = Math.Max(open + 1, failure); close < input.Length - 1; close++)
            {
                var delimiter = (TokenKind)input[close].Kind;
                if(delimiter != TokenKind.GREATER_THAN && !(allowPrefixes && delimiter == TokenKind.COMMA))
                {
                    continue;
                }

                var expressions = ReadExpressions(input, open, close);
                var expression = expressions.FirstOrDefault(span => span.Start <= failureOffset && failureOffset <= span.End);
                if(expression.Length == 0)
                {
                    continue;
                }

                var trial = ReplaceExpressions(input, 0, open, allowPrefixes ? [expression] : expressions);
                var parameters = ReadParameterList(trial, out var nextFailure);
                var trialBoundary = new TypeArgumentListBoundary(input[open].Span.Start, input[close].Span.End,
                    IsPrefix: delimiter == TokenKind.COMMA);
                if(parameters is not null && !ContainsParameterType(parameters, trialBoundary))
                {
                    continue;
                }

                var progress = trial[nextFailure].Span.Start;
                if(progress > bestProgress || (progress > failureOffset && progress == bestProgress && trialBoundary.IsPrefix))
                {
                    bestProgress = progress;
                    repaired = trial;
                    boundary = trialBoundary;
                    if(parameters is not null)
                    {
                        return true;
                    }
                }
            }

            if(!repaired.IsEmpty)
            {
                return true;
            }
        }

        return false;
    }

    private IEnumerable<int> FindParameterListStarts(int angle)
    {
        var depth = 0;
        for(var index = angle - 1; index >= 0; index--)
        {
            switch((TokenKind)tokens[index].Kind)
            {
                case TokenKind.RIGHT_PARENTHESIS or TokenKind.RIGHT_BRACKET:
                    depth++;
                    break;

                case TokenKind.LEFT_PARENTHESIS or TokenKind.LEFT_BRACKET when depth == 0:
                    yield return index + 1;
                    break;

                case TokenKind.LEFT_PARENTHESIS or TokenKind.LEFT_BRACKET:
                    depth--;
                    break;

                case TokenKind.LEFT_BRACE or TokenKind.RIGHT_BRACE or TokenKind.SEMICOLON when depth == 0:
                    yield break;
            }
        }
    }

    private static int FindParameterListEnd(ImmutableArray<Token> input, int start)
    {
        var depth = 0;
        for(var index = start; index < input.Length; index++)
        {
            switch((TokenKind)input[index].Kind)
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

    private static ImmutableArray<Token> ReplaceExpressions(ImmutableArray<Token> input, int firstToken, int start,
        ImmutableArray<SourceSpan> expressions)
    {
        var repaired = ImmutableArray.CreateBuilder<Token>();
        repaired.AddRange(input.AsSpan()[firstToken..start]);
        var index = start;
        foreach(var expression in expressions)
        {
            while(input[index].Span.Start < expression.Start)
            {
                repaired.Add(input[index++]);
            }

            var first = input[index];
            do
            {
                index++;
            }
            while(input[index].Span.Start < expression.End);

            repaired.Add(new Token((int)TokenKind.INTEGER_LITERAL, expression, first.Start, input[index - 1].End, TokenChannel.Default, "0"));
        }

        repaired.AddRange(input.AsSpan()[index..]);
        return repaired.ToImmutable();
    }

    private static bool ContainsParameterType(SyntaxNode node, TypeArgumentListBoundary boundary)
    {
        return (node is ParameterNode parameter && ContainsList(parameter.Type, boundary))
            || node.Children().Any(child => child is not null && ContainsParameterType(child, boundary));
    }

    private static bool ContainsList(SyntaxNode node, TypeArgumentListBoundary boundary)
    {
        return (node is TypeArgumentListNode && node.Span.Start == boundary.Open
                && (boundary.IsPrefix ? node.Span.End > boundary.End : node.Span.End == boundary.End))
            || node.Children().Any(child => child is not null && ContainsList(child, boundary));
    }

    private readonly record struct TypeArgumentListBoundary(int Open, int End, bool IsPrefix = false);
}