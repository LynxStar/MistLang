using Mist.Common.Diagnostics;
using Mist.Generated;

namespace Mist.Tests.Helpers;

internal static class PackedGroupSyntax
{
    public static CompilationUnitNode Parse(string source, DiagnosticBag? diagnostics = null)
    {
        var bag = diagnostics ?? new DiagnosticBag();
        var tokens = new Mist.Lexing.MistLexer().Lex(new Mist.Common.Source.SourceText("test.mist", source), bag);
        var result = new Mist.Parsing.MistParser().Parse(tokens, bag);
        Assert.Empty(result.Diagnostics);
        return Assert.IsType<CompilationUnitNode>(result.Root);
    }

    public static BodyTypeTypeDeclarationNode Struct(string source)
    {
        return Assert.IsType<BodyTypeTypeDeclarationNode>(Parse(source).GetTypes()[0]);
    }
}