using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using Storm.Runtime;

namespace Mist.Tests.ProgramAnalysis;

public sealed class DropDeclarationTests
{
    [Theory]
    [Trait("Tier", "1")]
    [InlineData("instance", true)]
    [InlineData("static", true)]
    [InlineData("extension", true)]
    [InlineData("abstract", true)]
    [InlineData("parameterless", false)]
    [InlineData("imported", false)]
    public void OnlyMistMethodDeclarationsNamedDropWithParametersAreRefused(string kind, bool refused)
    {
        var method = Declare(new DeclarationFragments(), kind);

        Assert.Equal(refused, DeclarationShapeAnalyzer.InvalidDropDeclaration(method) is not null);
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("instance")]
    [InlineData("static")]
    [InlineData("extension")]
    [InlineData("abstract")]
    public void ReportsTheNameTokenOfTheDeclaration(string kind)
    {
        var fragment = new DeclarationFragments();
        _ = Declare(fragment, kind);

        var diagnostic = Assert.Single(fragment.Run(new DeclarationShapeAnalyzer()));
        Assert.Equal(ProgramAnalysisDiagnostics.DropMethodHasParameters.Number, diagnostic.Number);
        var range = Assert.IsType<SourceRange>(diagnostic.Location);
        Assert.Equal(20, range.Offset);
        Assert.Equal(4, range.Length);
    }

    private static Method Declare(DeclarationFragments fragment, string kind)
    {
        var type = kind switch
        {
            "abstract" => fragment.Abstract("Cleanup"),
            "extension" => null,
            _ => (MemberType)fragment.Class("Cleanup"),
        };
        var value = fragment.Built.Type("Int32");
        var block = type is null ? new ExtensionBlock("self", "Refusal", new ExtensionScope(null), new ExtensionBlockDeclarationNode())
        {
            ResolvedReceiverType = value,
        } : null;
        var declaration = DeclarationFragments.At<MethodDeclarationNode>(40);
        declaration.Span = new SourceSpan(4, 37);
        declaration.Name = new Token((int)TokenKind.IDENTIFIER, new SourceSpan(20, 4), default, default, TokenChannel.Default, "Drop");
        var method = new Method("Drop", fragment.Built.Type("Void"),
            kind == "parameterless" ? [] : [new Parameter("value", value)],
            DeclarationFragments.Public with { IsStatic = kind == "static" })
        {
            DeclarationNode = kind == "imported" ? null : declaration,
            DeclaringType = type,
            DeclaringBlock = block,
            Scope = new MethodScope(type?.Scope ?? block!.Scope),
        };

        if(block is not null)
        {
            fragment.Extensions.Add(block);
            block.MethodsList.Add(method);
        }
        else
        {
            type!.MethodsList.Add(method);
        }

        return method;
    }
}