using System.Collections.Frozen;

namespace Mist.Backends.CSharpTranspiler.Naming;

/// <summary>
/// Reads a generated C# file for what decides which names bind in it. A simple name the file writes
/// anywhere outside a string, a comment, a member access and a type-name marker is kept as one the
/// file may declare: every local, parameter, member and type parameter is among them, and so is every
/// name the emitter generates, so nothing a file declares can be missed by reading its declarations
/// instead. The name a namespace-level type is declared under and its constructors are left out,
/// being the type itself rather than something in front of it.
/// </summary>
internal sealed class SourceScanner
{
    private static readonly FrozenSet<string> Keywords = new[]
    {
        "abstract", "as", "base", "bool", "break", "byte", "case", "catch", "char", "checked",
        "class", "const", "continue", "decimal", "default", "delegate", "do", "double", "else", "enum",
        "event", "explicit", "extern", "false", "finally", "fixed", "float", "for", "foreach", "goto",
        "if", "implicit", "in", "int", "interface", "internal", "is", "lock", "long", "namespace",
        "new", "null", "object", "operator", "out", "override", "params", "private", "protected", "public",
        "readonly", "ref", "return", "sbyte", "sealed", "short", "sizeof", "stackalloc", "static", "string",
        "struct", "switch", "this", "throw", "true", "try", "typeof", "uint", "ulong", "unchecked",
        "unsafe", "ushort", "using", "virtual", "void", "volatile", "while",
    }.ToFrozenSet(StringComparer.Ordinal);

    private static readonly FrozenSet<string> Introducers = new[]
    {
        "public", "private", "protected", "internal", "static", "sealed", "abstract", "readonly", "ref",
        "partial", "unsafe", "new", "file", "record", ";", "{", "}", "]", "",
    }.ToFrozenSet(StringComparer.Ordinal);

    private static readonly string[] RecordMembers = ["EqualityContract", "PrintMembers", "Deconstruct"];

    private readonly string text;
    private readonly ScannedSource result = new();
    private readonly List<(string Name, int BodyDepth)> namespaces = [];
    private readonly List<(string Name, int BodyDepth)> types = [];
    private readonly Stack<int> blocks = new([0]);
    private int position;
    private int depth;
    private string previous = "";
    private bool directives = true;
    private string? pendingType;
    private int pendingHeader;
    private string? pendingNamespace;

    private SourceScanner(string text)
    {
        this.text = text;
    }

    public static ScannedSource Scan(string text)
    {
        var scanner = new SourceScanner(text);
        _ = scanner.Code(hole: -1);
        return scanner.result;
    }

    private string Namespace => namespaces.Count > 0 ? namespaces[^1].Name : "";

    private int NamespaceBodyDepth => namespaces.Count > 0 ? namespaces[^1].BodyDepth : 0;

    private bool Ended => position >= text.Length;

    private char Current => text[position];

    private char Peek(int offset)
    {
        return position + offset < text.Length ? text[position + offset] : '\0';
    }

    private int Code(int hole, int braces = 1)
    {
        var nesting = 0;
        var expressionEnd = -1;
        var typeArgumentsEnd = -1;

        while(!Ended)
        {
            var c = Current;
            if(c == TypeReference.Open)
            {
                Reference(inCode: true, hole);
                continue;
            }

            if(TypeReference.IsMarker(c))
            {
                throw new InvalidOperationException($"ICE: a type-name marker is malformed at offset {position} of generated C#.");
            }

            if(char.IsWhiteSpace(c))
            {
                position++;
                continue;
            }

            if(c == '/' && Peek(1) == '/')
            {
                SkipLine();
                continue;
            }

            if(c == '/' && Peek(1) == '*')
            {
                var close = text.IndexOf("*/", position + 2, StringComparison.Ordinal);
                position = close < 0 ? text.Length : close + 2;
                continue;
            }

            if(c == '#' && hole < 0 && AtLineStart())
            {
                SkipLine();
                continue;
            }

            if(StringStart() is var (dollars, verbatim, quotes, prefix) && quotes > 0)
            {
                position += prefix;
                StringLiteral(dollars, verbatim, quotes, hole);
                previous = "\"";
                continue;
            }

            if(c == '\'')
            {
                CharLiteral();
                previous = "'";
                continue;
            }

            if(c == '@' || c == '_' || char.IsLetter(c))
            {
                Word(hole);
                continue;
            }

            if(char.IsDigit(c))
            {
                Number();
                continue;
            }

            if(hole >= 0)
            {
                if(c is '(' or '[' or '{')
                {
                    nesting++;
                }
                else if(c is ')' or ']')
                {
                    nesting--;
                }
                else if(c == '}' && nesting > 0)
                {
                    nesting--;
                }
                else if(c == '}')
                {
                    if(braces > 1)
                    {
                        position += braces;
                        return expressionEnd < 0 ? position - braces : expressionEnd;
                    }

                    position++;
                    return expressionEnd < 0 ? position - 1 : expressionEnd;
                }
                else if(nesting == 0 && expressionEnd < 0 && position > typeArgumentsEnd)
                {
                    if(c == '<' && previous == "name")
                    {
                        typeArgumentsEnd = FindTypeArgumentsEnd();
                    }
                    else if(c == ',' || (c == ':' && Peek(1) != ':' && previous != ":"))
                    {
                        expressionEnd = position;
                    }
                }
            }
            else
            {
                Structure(c);
            }

            previous = c == ':' && Peek(1) == ':' ? "::" : c.ToString();
            position += previous.Length;
        }

        return expressionEnd < 0 ? position : expressionEnd;
    }

    private int FindTypeArgumentsEnd()
    {
        var closers = new Stack<char>();
        closers.Push('>');
        for(var offset = 1; position + offset < text.Length; offset++)
        {
            var c = Peek(offset);
            switch(c)
            {
                case TypeReference.Open when TypeReference.TryDecode(text, position + offset, out _, out var length):
                    offset += length - 1;
                    break;

                case '<':
                case '(':
                case '[':
                    closers.Push(c switch { '<' => '>', '(' => ')', _ => ']' });
                    break;

                case '>':
                case ')':
                case ']':
                    if(closers.Pop() != c)
                    {
                        return -1;
                    }

                    if(closers.Count == 0)
                    {
                        return Peek(offset + 1) is '>' or '=' ? -1 : position + offset;
                    }

                    break;

                case ':' when Peek(offset + 1) == ':':
                    offset++;
                    break;

                case ',' or '.' or '?' or '*' or '_' or '@':
                    break;

                default:
                    if(!char.IsLetterOrDigit(c) && !char.IsWhiteSpace(c))
                    {
                        return -1;
                    }

                    break;
            }
        }

        return -1;
    }

    private void Structure(char c)
    {
        if(c == '{')
        {
            depth++;
            result.BlockParents.Add(blocks.Peek());
            result.BlockStarts.Add(position);
            blocks.Push(result.BlockParents.Count - 1);
            if(pendingNamespace is { } opened)
            {
                namespaces.Add((Namespace.Length == 0 ? opened : $"{Namespace}.{opened}", depth));
                pendingNamespace = null;
            }
            else if(pendingType is { } declared)
            {
                types.Add((declared, depth));
                result.TypeBodies.Add((declared, pendingHeader, blocks.Peek()));
                pendingType = null;
            }
        }
        else if(c == '}')
        {
            depth--;
            if(blocks.Count > 1)
            {
                _ = blocks.Pop();
            }

            _ = namespaces.RemoveAll(entry => entry.BodyDepth > depth);
            _ = types.RemoveAll(entry => entry.BodyDepth > depth);
        }
        else if(c == ';')
        {
            pendingType = null;
            if(pendingNamespace is { } scoped)
            {
                namespaces.Add((scoped, 0));
                pendingNamespace = null;
            }
        }

        directives &= c == ';';
    }

    private void Word(int hole)
    {
        var start = position;
        var verbatim = Current == '@';
        if(GluedToReference())
        {
            throw new InvalidOperationException($"ICE: an identifier is glued to a type-name marker at offset {position} of generated C#.");
        }

        var word = Identifier();
        if(word.Length == 0)
        {
            position++;
            previous = "@";
            return;
        }

        var keyword = !verbatim && Keywords.Contains(word);
        if(hole < 0 && !verbatim && Declarative(word))
        {
            return;
        }

        directives = false;
        if(!keyword && previous is not ("." or "::") && !FollowedByMemberAccess() && !IsDeclaredSelf(word))
        {
            result.Names.Add(new NameOccurrence(start, word, blocks.Peek()));
        }

        previous = keyword ? word : "name";
    }

    private bool FollowedByMemberAccess()
    {
        var offset = 0;
        while(char.IsWhiteSpace(Peek(offset)))
        {
            offset++;
        }

        return Peek(offset) == '.' || (Peek(offset) == ':' && Peek(offset + 1) == ':');
    }

    private bool Declarative(string word)
    {
        switch(word)
        {
            case "using" when directives && depth == 0:
                if(!Directive())
                {
                    previous = word;
                }

                return true;

            case "namespace" when depth == NamespaceBodyDepth && types.Count == 0:
                pendingNamespace = QualifiedName();
                directives = false;
                return true;

            case "class" or "struct" or "interface" or "enum" or "record" when Introducers.Contains(previous):
                Declaration(word);
                return true;

            default:
                return false;
        }
    }

    private void Declaration(string keyword)
    {
        directives = false;
        SkipWhitespace();
        var start = position;
        if(keyword == "record" && !Ended && (char.IsLetter(Current) || Current is '@' or '_'))
        {
            var mark = position;
            var next = Identifier();
            if(next is "class" or "struct")
            {
                SkipWhitespace();
                start = position;
            }
            else
            {
                position = mark;
            }
        }

        if(Ended || !(char.IsLetter(Current) || Current is '@' or '_'))
        {
            return;
        }

        var name = Identifier();
        if(depth == NamespaceBodyDepth && types.Count == 0)
        {
            result.Declarations.Add((Namespace, name));
        }
        else
        {
            result.Names.Add(new NameOccurrence(start, name, blocks.Peek()));
        }

        if(keyword == "record")
        {
            result.Names.AddRange(RecordMembers.Select(member => new NameOccurrence(start, member, blocks.Peek())));
        }

        pendingType = name;
        pendingHeader = start;
        previous = "name";
    }

    private bool Directive()
    {
        var mark = position;
        var target = QualifiedName();
        SkipWhitespace();
        if(target == "static" || (!Ended && Current == '='))
        {
            throw new InvalidOperationException("ICE: generated C# carries a using directive that is not a namespace import.");
        }

        if(target.Split('.').Any(segment => segment.Length == 0) || Ended || Current != ';')
        {
            position = mark;
            directives = false;
            return false;
        }

        result.Usings.Add(target);
        return true;
    }

    private string QualifiedName()
    {
        SkipWhitespace();
        if(text.AsSpan(position).StartsWith("global::"))
        {
            position += "global::".Length;
        }

        var segments = new List<string>();
        while(true)
        {
            SkipWhitespace();
            segments.Add(Identifier());
            SkipWhitespace();
            if(Ended || Current != '.')
            {
                return string.Join('.', segments);
            }

            position++;
        }
    }

    private string Identifier()
    {
        if(!Ended && Current == '@')
        {
            position++;
        }

        var start = position;
        while(!Ended && (char.IsLetterOrDigit(Current) || Current == '_'))
        {
            position++;
        }

        return text[start..position];
    }

    private bool IsDeclaredSelf(string word)
    {
        return types.Count > 0 && types[^1].BodyDepth == depth && types[^1].Name == word;
    }

    private void Reference(bool inCode, int hole)
    {
        if(!TypeReference.TryDecode(text, position, out var reference, out var length))
        {
            throw new InvalidOperationException($"ICE: a type-name marker is malformed at offset {position} of generated C#.");
        }

        if(inCode && (GluedBeforeReference() || (position + length < text.Length && (char.IsLetterOrDigit(text[position + length]) || text[position + length] == '_'))))
        {
            throw new InvalidOperationException($"ICE: the type-name marker for '{reference.FullName}' is glued to an identifier in generated C#.");
        }

        result.References.Add(new ReferenceOccurrence(position, length, reference, Namespace, inCode, hole, blocks.Peek()));
        position += length;
        directives = false;
        previous = "name";
    }

    private bool GluedToReference()
    {
        return position > 0 && text[position - 1] == TypeReference.Close;
    }

    private bool GluedBeforeReference()
    {
        return (position > 0 && (char.IsLetterOrDigit(text[position - 1]) || text[position - 1] is '_' or TypeReference.Close))
            || previous is "." or "::";
    }

    private void StringLiteral(int dollars, bool verbatim, int quotes, int hole)
    {
        var raw = quotes >= 3;
        while(!Ended)
        {
            var c = Current;
            if(c == TypeReference.Open && TypeReference.TryDecode(text, position, out _, out _))
            {
                Reference(inCode: false, hole);
                continue;
            }

            if(raw && c == '"' && text.AsSpan(position).StartsWith(new string('"', quotes)))
            {
                position += quotes;
                return;
            }

            if(!raw && c == '"')
            {
                if(verbatim && Peek(1) == '"')
                {
                    position += 2;
                    continue;
                }

                position++;
                return;
            }

            if(!raw && !verbatim && c == '\\')
            {
                position += 2;
                continue;
            }

            if(dollars > 0 && c == '{')
            {
                var run = 0;
                while(Peek(run) == '{')
                {
                    run++;
                }

                if(!raw && run >= 2)
                {
                    position += 2;
                    continue;
                }

                if(run >= dollars)
                {
                    position += run - dollars;
                    position += dollars;
                    Hole(dollars);
                    continue;
                }

                position += run;
                continue;
            }

            if(dollars > 0 && !raw && c == '}' && Peek(1) == '}')
            {
                position += 2;
                continue;
            }

            position++;
        }
    }

    private void Hole(int braces)
    {
        var index = result.Holes.Count;
        result.Holes.Add(new InterpolationHole(position, position));
        var saved = previous;
        previous = "";
        var start = position;
        var end = Code(index, braces);
        result.Holes[index] = new InterpolationHole(start, end);
        previous = saved;
    }

    private (int Dollars, bool Verbatim, int Quotes, int Prefix)? StringStart()
    {
        var offset = 0;
        var dollars = 0;
        var verbatim = false;
        while(Peek(offset) is '$' or '@')
        {
            if(Peek(offset) == '$')
            {
                dollars++;
            }
            else
            {
                verbatim = true;
            }

            offset++;
        }

        if(Peek(offset) != '"')
        {
            return null;
        }

        var quotes = 0;
        while(Peek(offset + quotes) == '"')
        {
            quotes++;
        }

        return quotes >= 3 && !verbatim ? (dollars, verbatim, quotes, offset + quotes) : (dollars, verbatim, 1, offset + 1);
    }

    private void CharLiteral()
    {
        position++;
        while(!Ended && Current != '\'')
        {
            position += Current == '\\' ? 2 : 1;
        }

        position++;
    }

    private void Number()
    {
        while(!Ended && (char.IsLetterOrDigit(Current) || Current == '_' || (Current == '.' && char.IsDigit(Peek(1)))))
        {
            position++;
        }

        directives = false;
        previous = "0";
    }

    private void SkipLine()
    {
        var end = text.IndexOf('\n', position);
        position = end < 0 ? text.Length : end + 1;
    }

    private void SkipWhitespace()
    {
        while(!Ended && char.IsWhiteSpace(Current))
        {
            position++;
        }
    }

    private bool AtLineStart()
    {
        for(var i = position - 1; i >= 0 && text[i] != '\n'; i--)
        {
            if(!char.IsWhiteSpace(text[i]))
            {
                return false;
            }
        }

        return true;
    }
}