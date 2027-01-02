using System.Collections.Immutable;
using Mist.Generated;
using Storm.Runtime;

namespace Mist.Parsing;

internal static class QualifiedNameTokens
{
    public static ImmutableArray<Token> Prepare(ImmutableArray<Token> tokens)
    {
        ImmutableArray<Token>.Builder? prepared = null;
        var inName = false;
        for(var i = 0; i < tokens.Length; i++)
        {
            var token = tokens[i];
            if(token.Channel != TokenChannel.Default)
            {
                continue;
            }

            var kind = (TokenKind)token.Kind;
            if(inName && kind is TokenKind.IDENTIFIER or TokenKind.DOT)
            {
                continue;
            }

            if(inName && MistLexer.IsDeclaredIn(kind, "tokens/keywords.storm"))
            {
                prepared ??= tokens.ToBuilder();
                prepared[i] = new Token((int)TokenKind.IDENTIFIER, token.Span, token.Start, token.End, token.Channel, token.Lexeme);
                continue;
            }

            inName = kind is TokenKind.USING or TokenKind.NAMESPACE;
        }

        return prepared?.MoveToImmutable() ?? tokens;
    }
}