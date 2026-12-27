using Mist.Backends.Contracts;
using Mist.Backends.CSharpTranspiler.Staged.Data;
using Mist.Backends.CSharpTranspiler.Staged.Facts;
using Mist.Backends.CSharpTranspiler.Staged.Storage;
using Mist.ProgramModel.Model.Enums;

namespace Mist.Backends.CSharpTranspiler.Staged.Tree;

internal sealed partial class TreeBuilder
{
    private readonly OrderedDictionary<string, CsField> patterns = new(StringComparer.Ordinal);
    private static CsNamed PatternOwner => new("", "MistRegexPatterns");

    private static CsNew CompiledRegex(CsType type, CsExpression pattern)
    {
        var options = new CsTypeName(new CsNamed("System.Text.RegularExpressions", "RegexOptions"));
        return new CsNew(type, [pattern, new CsMember(options, "Compiled")]);
    }

    private static CsCall RegexText(CsExpression regex)
    {
        return new CsCall(new CsMember(regex, "ToString"), []);
    }

    private static CsExpression Anchored(CsExpression pattern)
    {
        var (start, end) = ProgramFacts.FullMatch;
        var prefix = new CsBinary(CsBinaryKind.Add, new CsLiteral(start, TextType), pattern);
        return new CsBinary(CsBinaryKind.Add, prefix, new CsLiteral(end, TextType));
    }

    private CsExpression RegexCall(Call call)
    {
        var argument = Value(call.Arguments.Single().Value);
        var type = representation.Types[call.Target.Owner];
        var regex = Value(call.Receiver!);
        return call.Target.Declaration.Name switch
        {
            "IsMatch" => new CsCall(new CsMember(regex, "IsMatch"), [argument]),
            "IsFullMatch" => new CsCall(new CsMember(new CsTypeName(type), "IsMatch"), [argument, Anchored(RegexText(regex))]),
            _ => throw new UnsupportedConstructException("unrecognized regex operation"),
        };
    }

    private CsExpression PatternTest(string pattern, CsExpression input)
    {
        if(!patterns.TryGetValue(pattern, out var field))
        {
            var type = new CsNamed("System.Text.RegularExpressions", "Regex");
            field = new CsField(Accessibility.Private, true, true, type, $"pattern{patterns.Count}",
                CompiledRegex(type, Anchored(new CsLiteral(pattern, TextType))));
            patterns.Add(pattern, field);
        }

        return new CsCall(new CsMember(new CsTypeName(PatternOwner), $"Match_{field.Name}"), [input]);
    }

    private CsFile PatternFile()
    {
        var methods = patterns.Values.Select(field =>
        {
            var signature = new CsSignature(PatternOwner, $"Match_{field.Name}", BooleanType, true, [TextType]);
            var parameters = Parameters(signature);
            var receiver = new CsMember(new CsTypeName(PatternOwner), field.Name);
            var call = new CsCall(new CsMember(receiver, "IsMatch"), [new CsVariable(parameters[0])]);
            return new CsMethod(Accessibility.Internal, signature, parameters, null, new CsBlock([new CsReturn(call)]));
        });
        return new CsFile(DeclarationOrigin.SupportFile, new CsDeclaration(PatternOwner, Accessibility.Internal,
            CsKind.Class, true, false, [], [.. patterns.Values], [.. methods]));
    }
}