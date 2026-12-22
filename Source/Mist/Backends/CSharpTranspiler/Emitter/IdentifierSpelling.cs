using System.Collections.Frozen;
using Microsoft.CodeAnalysis.CSharp;

namespace Mist.Backends.CSharpTranspiler.Emitter;

/// <summary>
/// How a user-chosen name is written into C#. Mist reserves fewer words than C# does, so a valid Mist
/// name such as <c>fixed</c> or <c>event</c> is a C# keyword and is written as a verbatim identifier,
/// whose <c>@</c> is not part of the metadata name: reflection, <c>nameof</c> and printed output see
/// the name as written. C# also refuses, or reads as a modifier, a type named by one of the contextual
/// keywords <c>file</c>, <c>partial</c>, <c>record</c>, <c>required</c> and <c>scoped</c>, so those are
/// verbatim too; others such as <c>value</c> and <c>nameof</c> are identifiers wherever a user name can stand.
/// </summary>
internal static class IdentifierSpelling
{
    private static readonly FrozenSet<string> Reserved = new[]
    {
        "abstract", "as", "base", "bool", "break", "byte", "case", "catch", "char", "checked",
        "class", "const", "continue", "decimal", "default", "delegate", "do", "double", "else", "enum",
        "event", "explicit", "extern", "false", "finally", "fixed", "float", "for", "foreach", "goto",
        "if", "implicit", "in", "int", "interface", "internal", "is", "lock", "long", "namespace",
        "new", "null", "object", "operator", "out", "override", "params", "private", "protected", "public",
        "readonly", "ref", "return", "sbyte", "sealed", "short", "sizeof", "stackalloc", "static", "string",
        "struct", "switch", "this", "throw", "true", "try", "typeof", "uint", "ulong", "unchecked",
        "unsafe", "ushort", "using", "virtual", "void", "volatile", "while",
        "__arglist", "__makeref", "__reftype", "__refvalue",
        "file", "partial", "record", "required", "scoped",
    }.ToFrozenSet(StringComparer.Ordinal);

    public static string Of(string name)
    {
        return Reserved.Contains(name) ? "@" + name : name;
    }

    public static string Qualified(string dottedName)
    {
        return string.Join(".", Namespace(dottedName).Split('.').Select(Of));
    }

    /// <summary>
    /// The metadata name C# gives a Mist namespace. A namespace takes segments from <c>mist.toml</c> and from
    /// folders, and neither has to be an identifier, so such a segment is spelled as C#'s own project defaults
    /// spell it: an underscore for each character C# refuses, and one before a leading digit.
    /// </summary>
    public static string Namespace(string dottedName)
    {
        return dottedName.Length == 0 ? "" : string.Join('.', dottedName.Split('.').Select(Segment));
    }

    private static string Segment(string name)
    {
        if(SyntaxFacts.IsValidIdentifier(name))
        {
            return name;
        }

        var spelled = new string([.. name.Select(character => SyntaxFacts.IsIdentifierPartCharacter(character) ? character : '_')]);
        return spelled.Length > 0 && SyntaxFacts.IsIdentifierStartCharacter(spelled[0]) ? spelled : "_" + spelled;
    }

    public static string Generated(string prefix, string suffix)
    {
        // Mist identifiers are ASCII, so a C# letter outside ASCII reserves this spelling for the emitter.
        return $"{prefix}\u03bb{suffix}";
    }
}