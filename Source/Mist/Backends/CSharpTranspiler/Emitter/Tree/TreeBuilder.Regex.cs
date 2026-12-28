using Mist.Backends.Contracts;
using Mist.Backends.CSharpTranspiler.Emitter.Data;
using Mist.Backends.CSharpTranspiler.Emitter.Facts;
using Mist.Backends.CSharpTranspiler.Emitter.Storage;
using Mist.ProgramModel.Model.Enums;

namespace Mist.Backends.CSharpTranspiler.Emitter.Tree;

internal sealed partial class TreeBuilder
{
    private readonly OrderedDictionary<string, CsField> patterns = new(StringComparer.Ordinal);

    private static CsNew CompiledRegex(CsType type, CsExpression pattern)
    {
        var options = new CsTypeName(new CsNamed("System.Text.RegularExpressions", "RegexOptions"));
        var flags = new CsBinary(CsBinaryKind.BitwiseOr, new CsMember(options, "Compiled"), new CsMember(options, "CultureInvariant"));
        return new CsNew(type, [pattern, flags]);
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
            "IsFullMatch" => new CsCall(new CsMember(CompiledRegex(type, Anchored(RegexText(regex))), "IsMatch"), [argument]),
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

        return new CsCall(new CsMember(new CsTypeName(representation.Patterns), $"Match_{field.Name}"), [input]);
    }

    private CsFile PatternFile()
    {
        var methods = patterns.Values.Select(field =>
        {
            var signature = new CsSignature(representation.Patterns, $"Match_{field.Name}", BooleanType, true, [TextType]);
            var parameters = Parameters(signature);
            var receiver = new CsMember(new CsTypeName(representation.Patterns), field.Name);
            var call = new CsCall(new CsMember(receiver, "IsMatch"), [new CsVariable(parameters[0])]);
            return new CsMethod(Accessibility.Internal, signature, parameters, null, new CsBlock([new CsReturn(call)]));
        });
        return new CsFile(DeclarationOrigin.SupportFile, new CsDeclaration(representation.Patterns, Accessibility.Internal,
            CsKind.Class, true, false, [], [.. patterns.Values], [.. methods]));
    }
}