using System.Collections.Immutable;

using Mist.Common.Diagnostics;
using Mist.Common.Source;
using Mist.Generated;

using Token = Storm.Runtime.Token;
using TokenStream = Storm.Runtime.TokenStream;
using WithPositions = Mist.Generated.MistParser.WithPositions;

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
                member = Grammar.ReadAt(stream, start, WithPositions.ParseMemberDeclaration).Root;
            }

            if(member is null)
            {
                var end = SkipUnparsedMember(tokens, start);
                var recovery = Grammar.ReadAt(stream, start, WithPositions.ParseRecoveringAbstractPropertyDefault, end).Root;
                if(recovery is not null)
                {
                    yield return recovery.Marker;
                }

                start = end;
                continue;
            }

            switch(member)
            {
                case PropertyMemberMemberDeclarationNode { Property: ExpressionBodiedPropertyPropertyDeclarationNode property }:
                    yield return property.BodyMarker;
                    break;

                case PropertyMemberMemberDeclarationNode { Property: BlockPropertyPropertyDeclarationNode property }
                    when property.Accessors.Any(HasBody):
                    yield return property.LEFT_BRACE;
                    break;

                case IndexerMemberMemberDeclarationNode { Indexer.Body: BlockIndexerBodyIndexerBodyNode body }
                    when body.Accessors.Any(HasBody):
                    yield return body.LEFT_BRACE;
                    break;
            }

            do
            {
                start++;
            }
            while(start < tokens.Length && tokens[start].Span.Start < member.Span.End);
        }
    }

    private static bool HasBody(AccessorDeclarationNode accessor)
    {
        return accessor.Children().Any(child => child is BlockNode or ExpressionNode);
    }

    private static int SkipUnparsedMember(ImmutableArray<Token> tokens, int start)
    {
        var depth = 0;
        for(var i = start; i < tokens.Length; i++)
        {
            switch((TokenKind)tokens[i].Kind)
            {
                case TokenKind.LEFT_BRACE:
                    depth++;
                    break;

                case TokenKind.RIGHT_BRACE when depth == 0:
                case TokenKind.EndOfFile:
                    return i;

                case TokenKind.RIGHT_BRACE:
                    if(--depth == 0)
                    {
                        return i + 1;
                    }

                    break;

                case TokenKind.SEMICOLON when depth == 0:
                    return i + 1;
            }
        }

        return tokens.Length;
    }
}