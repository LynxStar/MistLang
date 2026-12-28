using System.Collections.Immutable;

using Mist.Common.Diagnostics;
using Mist.Common.Source;
using Mist.Generated;

using Token = Storm.Runtime.Token;
using TokenStream = Storm.Runtime.TokenStream;

namespace Mist.Parsing;

public sealed partial class MistParser
{
    private static void DetectPropertyDefaultInAbstract(
        Storm.Runtime.SyntaxNode? root, TokenStream stream, SourceText source, DiagnosticBag diagnostics)
    {
        var tokens = stream.DefaultChannelTokens;
        Dictionary<int, MemberDeclarationNode>? members = null;
        for(var i = 0; i < tokens.Length; i++)
        {
            if(tokens[i].Kind != (int)TokenKind.ABSTRACT)
            {
                continue;
            }

            var open = i + 1;
            while(open < tokens.Length && (TokenKind)tokens[open].Kind is not
                (TokenKind.LEFT_BRACE or TokenKind.SEMICOLON or TokenKind.EndOfFile))
            {
                open++;
            }

            if(open >= tokens.Length || tokens[open].Kind != (int)TokenKind.LEFT_BRACE)
            {
                continue;
            }

            members ??= AbstractMembers(root).ToDictionary(member => member.Span.Start);
            foreach(var marker in PropertyDefaults(stream, open + 1, members))
            {
                diagnostics.ReportTyped(ParserDiagnostics.AbstractPropertyDefault, TokenLocation(source, marker, point: false));
            }
        }
    }

    private static IEnumerable<MemberDeclarationNode> AbstractMembers(Storm.Runtime.SyntaxNode? node)
    {
        if(node is null)
        {
            yield break;
        }

        if(node is TypeBodyDeclarationNode { Keyword: AbstractKeywordTypeKeywordNode } type)
        {
            foreach(var member in type.Members)
            {
                yield return member;
            }
        }

        if(node is IHasBodyNode or ExpressionNode or StatementNode)
        {
            yield break;
        }

        foreach(var child in node.Children())
        {
            foreach(var member in AbstractMembers(child))
            {
                yield return member;
            }
        }
    }

    private static IEnumerable<Token> PropertyDefaults(
        TokenStream stream, int start, Dictionary<int, MemberDeclarationNode> members)
    {
        var tokens = stream.DefaultChannelTokens;
        while(start < tokens.Length && (TokenKind)tokens[start].Kind is not (TokenKind.RIGHT_BRACE or TokenKind.EndOfFile))
        {
            if(!members.TryGetValue(tokens[start].Span.Start, out var member))
            {
                member = Grammar.ReadAt(stream, start, Generated.MistParser.ParseMemberDeclaration).Root;
            }

            var declaration = member?.Children().FirstOrDefault();
            var (accessors, open, close) = declaration switch
            {
                BlockPropertyPropertyDeclarationNode property => (property.Accessors, property.LEFT_BRACE, property.RIGHT_BRACE),
                IndexerDeclarationNode { Body: BlockIndexerBodyIndexerBodyNode body } => (body.Accessors, body.LEFT_BRACE, body.RIGHT_BRACE),
                _ => default,
            };
            if(!accessors.IsDefault)
            {
                if(accessors.Any(HasBody))
                {
                    yield return open;
                }

                start = tokens.IndexOf(close, start) + 1;
                continue;
            }

            switch(declaration)
            {
                case ExpressionBodiedPropertyPropertyDeclarationNode property:
                    yield return property.SUCH_THAT;
                    start = tokens.IndexOf(property.SUCH_THAT, start) + 1;
                    break;

                case IHasBodyNode or TypeBodyDeclarationNode or EnumDeclarationNode:
                    do
                    {
                        start++;
                    }
                    while(start < tokens.Length && tokens[start].Span.Start < member!.Span.End);

                    continue;
            }

            var recovery = RecoverMember(stream, start);
            foreach(var marker in recovery.Markers)
            {
                yield return marker;
            }

            start = recovery.End;
        }
    }

    private static bool HasBody(AccessorDeclarationNode accessor)
    {
        return accessor.Children().Any(child => child is BlockNode or ExpressionNode);
    }

    // When a declaration backtracks, keep its markers and resume at the next direct member, even beyond the unit's failure.
    private static (int End, List<Token> Markers) RecoverMember(TokenStream stream, int start)
    {
        var tokens = stream.DefaultChannelTokens;
        var markers = new List<Token>();
        var skipBody = false;
        var bodyOpen = start;
        var depth = 0;
        for(var i = start; i < tokens.Length; i++)
        {
            var kind = (TokenKind)tokens[i].Kind;
            if(kind == TokenKind.RIGHT_BRACE)
            {
                if(depth == 0)
                {
                    return (i, markers);
                }

                if(--depth == 0)
                {
                    return (i + 1, markers);
                }

                continue;
            }

            if(depth == 1 && !skipBody && kind is TokenKind.LEFT_BRACE or TokenKind.SUCH_THAT)
            {
                markers.Add(tokens[bodyOpen]);
                skipBody = true;
            }

            if(kind == TokenKind.LEFT_BRACE)
            {
                if(depth++ == 0)
                {
                    bodyOpen = i;
                }

                continue;
            }

            if(depth != 0)
            {
                continue;
            }

            if(kind == TokenKind.SEMICOLON)
            {
                return (i + 1, markers);
            }

            if(kind == TokenKind.LEFT_BRACKET && (i == start || tokens[i - 1].Kind == (int)TokenKind.RIGHT_BRACKET))
            {
                var attribute = Grammar.ReadAt(stream, i, Generated.MistParser.ParseAttributeList);
                if(attribute.Root is not null)
                {
                    i = attribute.End - 1;
                    continue;
                }
            }

            if(kind == TokenKind.LEFT_PARENTHESIS && (TokenKind)tokens[i - 1].Kind is not (TokenKind.IDENTIFIER or TokenKind.GREATER_THAN))
            {
                var type = Grammar.ReadAt(stream, i, Generated.MistParser.ParseTypeReference);
                if(type.Root is not null)
                {
                    i = type.End - 1;
                    continue;
                }

                var close = FindClosingParenthesis(tokens, i);
                if(close >= 0)
                {
                    i = close;
                    continue;
                }
            }

            if(kind is TokenKind.LEFT_PARENTHESIS or TokenKind.OPERATOR or TokenKind.ENUM
                || Grammar.ReadAt(stream, i, Generated.MistParser.ParseTypeKeyword, i + 1).Root is not null)
            {
                skipBody = true;
            }
            else if(kind == TokenKind.SUCH_THAT && !skipBody)
            {
                markers.Add(tokens[i]);
            }
        }

        return (tokens.Length, markers);
    }

    private static int FindClosingParenthesis(ImmutableArray<Token> tokens, int open)
    {
        var depth = 1;
        for(var i = open + 1; i < tokens.Length; i++)
        {
            switch((TokenKind)tokens[i].Kind)
            {
                case TokenKind.LEFT_PARENTHESIS:
                    depth++;
                    break;
                case TokenKind.RIGHT_PARENTHESIS:
                    if(--depth == 0)
                    {
                        return i;
                    }

                    break;
            }
        }

        return -1;
    }
}