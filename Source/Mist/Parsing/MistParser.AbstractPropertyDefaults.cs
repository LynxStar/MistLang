using System.Collections.Immutable;
using Mist.Common.Diagnostics;
using Mist.Common.Source;
using Mist.Lexing.Contracts;

namespace Mist.Parsing;

public sealed partial class MistParser
{
    /// <summary>
    /// Checks direct members only (Requirement 13.3); a nested abstract type is scanned from its own
    /// <c>abstract</c> keyword.
    /// </summary>
    private static void DetectPropertyDefaultInAbstract(TokenStream tokens, DiagnosticBag diagnostics)
    {
        var defaultTokens = tokens.DefaultChannelTokens;
        var abstractKind = (int)Generated.TokenKind.ABSTRACT;
        var leftBraceKind = (int)Generated.TokenKind.LEFT_BRACE;
        var semicolonKind = (int)Generated.TokenKind.SEMICOLON;
        var eofKind = (int)Generated.TokenKind.EndOfFile;

        for(var i = 0; i < defaultTokens.Length; i++)
        {
            if(defaultTokens[i].Kind != abstractKind)
            {
                continue;
            }

            // Type parameters, a base list and where clauses use no braces, so the first `{` is the body.
            var open = i + 1;
            while(open < defaultTokens.Length
                && defaultTokens[open].Kind != leftBraceKind
                && defaultTokens[open].Kind != semicolonKind
                && defaultTokens[open].Kind != eofKind)
            {
                open++;
            }

            if(open >= defaultTokens.Length || defaultTokens[open].Kind != leftBraceKind)
            {
                continue;
            }

            ScanAbstractBodyForPropertyDefaults(defaultTokens, open, tokens.Source, diagnostics);
        }
    }

    private static void ScanAbstractBodyForPropertyDefaults(
        ImmutableArray<Storm.Runtime.Token> tokens,
        int bodyOpenIndex,
        SourceText source,
        DiagnosticBag diagnostics)
    {
        var leftBraceKind = (int)Generated.TokenKind.LEFT_BRACE;
        var rightBraceKind = (int)Generated.TokenKind.RIGHT_BRACE;
        var leftParenKind = (int)Generated.TokenKind.LEFT_PARENTHESIS;
        var semicolonKind = (int)Generated.TokenKind.SEMICOLON;
        var suchThatKind = (int)Generated.TokenKind.SUCH_THAT;
        var operatorKind = (int)Generated.TokenKind.OPERATOR;
        var thisKind = (int)Generated.TokenKind.THIS;

        var depth = 0;

        // A method or nested type opens a member-level brace that is not an accessor block.
        var memberIsMethodOrType = false;
        var memberHasAttributeArguments = false;

        for(var i = bodyOpenIndex; i < tokens.Length; i++)
        {
            var kind = tokens[i].Kind;

            if(kind == leftBraceKind)
            {
                if(depth == 1 && !memberIsMethodOrType
                    && AccessorBlockHasBody(tokens, i))
                {
                    AddPropertyDefaultDiagnostic(tokens[i], source, diagnostics);
                }

                depth++;
                continue;
            }

            if(kind == rightBraceKind)
            {
                depth--;
                if(depth == 0)
                {
                    return;
                }

                if(depth == 1)
                {
                    memberIsMethodOrType = false;
                    memberHasAttributeArguments = false;
                }

                continue;
            }

            if(depth != 1)
            {
                continue;
            }

            if(OpensAttributeList(tokens, i))
            {
                var close = FindAttributeListEnd(tokens, i);
                for(; i < close; i++)
                {
                    memberHasAttributeArguments |= tokens[i].Kind == leftParenKind;
                }
            }
            else if(kind == thisKind && memberHasAttributeArguments)
            {
                // Requirement 13.3 names properties only, so an indexer whose attribute takes arguments may have a body.
                memberIsMethodOrType = true;
            }
            else if(kind == leftParenKind && !OpensParameterList(tokens, i))
            {
                // Outside operators, only a member name or its type parameters precede a parameter list, so this `(` opens a type such as `(int, int)`.
                i = SkipParenthesizedType(tokens, i);
            }
            else if(kind == leftParenKind || kind == operatorKind || IsTypeDeclarationKeyword(kind))
            {
                memberIsMethodOrType = true;
            }
            else if(kind == suchThatKind && !memberIsMethodOrType)
            {
                // `Type Name => expr;` expression-bodied property at member level.
                AddPropertyDefaultDiagnostic(tokens[i], source, diagnostics);
            }
            else if(kind == semicolonKind)
            {
                memberIsMethodOrType = false;
                memberHasAttributeArguments = false;
            }
        }
    }

    private static bool OpensAttributeList(
        ImmutableArray<Storm.Runtime.Token> tokens,
        int index)
    {
        return tokens[index].Kind == (int)Generated.TokenKind.LEFT_BRACKET
            && tokens[index - 1].Kind is ((int)Generated.TokenKind.LEFT_BRACE)
                or ((int)Generated.TokenKind.RIGHT_BRACE)
                or ((int)Generated.TokenKind.SEMICOLON)
                or ((int)Generated.TokenKind.RIGHT_BRACKET);
    }

    private static int FindAttributeListEnd(
        ImmutableArray<Storm.Runtime.Token> tokens,
        int openIndex)
    {
        var bracketDepth = 0;
        for(var i = openIndex; i < tokens.Length; i++)
        {
            if(tokens[i].Kind == (int)Generated.TokenKind.LEFT_BRACKET)
            {
                bracketDepth++;
            }
            else if(tokens[i].Kind == (int)Generated.TokenKind.RIGHT_BRACKET && --bracketDepth == 0)
            {
                return i;
            }
        }

        return openIndex;
    }

    private static bool OpensParameterList(
        ImmutableArray<Storm.Runtime.Token> tokens,
        int parenIndex)
    {
        var previous = tokens[parenIndex - 1].Kind;
        return previous is ((int)Generated.TokenKind.IDENTIFIER)
            or ((int)Generated.TokenKind.GREATER_THAN);
    }

    private static int SkipParenthesizedType(
        ImmutableArray<Storm.Runtime.Token> tokens,
        int parenIndex)
    {
        var parenDepth = 0;
        for(var i = parenIndex; i < tokens.Length; i++)
        {
            var kind = tokens[i].Kind;

            if(kind == (int)Generated.TokenKind.LEFT_PARENTHESIS)
            {
                parenDepth++;
            }
            else if(kind == (int)Generated.TokenKind.RIGHT_PARENTHESIS)
            {
                parenDepth--;
                if(parenDepth == 0)
                {
                    return i;
                }
            }
            else if(kind is ((int)Generated.TokenKind.LEFT_BRACE)
                or ((int)Generated.TokenKind.RIGHT_BRACE)
                or ((int)Generated.TokenKind.SEMICOLON))
            {
                return i - 1;
            }
        }

        return tokens.Length - 1;
    }

    private static bool AccessorBlockHasBody(
        ImmutableArray<Storm.Runtime.Token> tokens,
        int braceIndex)
    {
        var leftBraceKind = (int)Generated.TokenKind.LEFT_BRACE;
        var rightBraceKind = (int)Generated.TokenKind.RIGHT_BRACE;
        var suchThatKind = (int)Generated.TokenKind.SUCH_THAT;

        var depth = 0;
        for(var i = braceIndex; i < tokens.Length; i++)
        {
            var kind = tokens[i].Kind;

            if(kind == leftBraceKind)
            {
                if(depth == 1)
                {
                    return true;
                }

                depth++;
            }
            else if(kind == rightBraceKind)
            {
                depth--;
                if(depth == 0)
                {
                    return false;
                }
            }
            else if(kind == suchThatKind && depth == 1)
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsTypeDeclarationKeyword(int kind)
    {
        return kind is ((int)Generated.TokenKind.CLASS)
        or ((int)Generated.TokenKind.STRUCT)
        or ((int)Generated.TokenKind.ABSTRACT)
        or ((int)Generated.TokenKind.ENUM);
    }

    private static void AddPropertyDefaultDiagnostic(
        Storm.Runtime.Token token,
        SourceText source,
        DiagnosticBag diagnostics)
    {
        diagnostics.ReportTyped(ParserDiagnostics.AbstractPropertyDefault, TokenLocation(source, token, point: false));
    }
}