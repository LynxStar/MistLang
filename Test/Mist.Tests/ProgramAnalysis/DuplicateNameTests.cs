using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using SyntaxNode = Storm.Runtime.SyntaxNode;

namespace Mist.Tests.ProgramAnalysis;

public sealed class DuplicateNameTests
{
    private readonly DeclarationFragments fragment = new();

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("field", "method", true)]
    [InlineData("method", "field", true)]
    [InlineData("field", "property", true)]
    [InlineData("property", "field", true)]
    [InlineData("property", "method", true)]
    [InlineData("field", "field", true)]
    [InlineData("property", "property", true)]
    [InlineData("method", "method", false)]
    [InlineData("field", "qualified-property", false)]
    [InlineData("field", "qualified-method", false)]
    [InlineData("field", "synthesized-method", false)]
    [InlineData("field", "nested-type", false)]
    public void OnlyMethodsShareANameInOneType(string first, string second, bool refused)
    {
        var type = fragment.Class("Der");
        var earlier = Declare(type, first, "A", 10);
        var later = Declare(type, second, "A", 30);
        _ = Declare(type, "field", "a", 50);

        var repeats = DuplicateNames.InType(type).ToList();

        Assert.Equal(refused ? [("A", later, (SyntaxNode?)earlier)] : [], repeats.Select(repeat => (repeat.Name, repeat.Later, repeat.Earlier)));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void EachLaterMemberIsPairedWithAnEarlierOneItCannotShareWith()
    {
        var type = fragment.Class("Der");
        var last = Declare(type, "method", "A", 50);
        var field = Declare(type, "field", "A", 30);
        var first = Declare(type, "method", "A", 10);

        Assert.Equal([(field, (SyntaxNode?)first), (last, field)], DuplicateNames.InType(type).Select(repeat => (repeat.Later, repeat.Earlier)));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void ADuplicateMemberIsReportedOnceAndNamesTheEarlierDeclaration()
    {
        var type = fragment.Abstract("IShape");
        _ = Declare(type, "property", "A", 10);
        var later = Declare(type, "method", "A", 30);

        var finding = Assert.Single(fragment.Run(new DeclarationShapeAnalyzer()));

        Assert.Equal("MIST0722", finding.Number.Value);
        Assert.Equal(DiagnosticHelper.ResolveLocation(later).Location, finding.Location);
        Assert.Equal(DiagnosticHelper.ResolveLocation(HandBuiltModel.Node(10)).Location, Assert.Single(finding.Related).Location);
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("parameter", "ordinary", true)]
    [InlineData("context-clause", "ordinary", true)]
    [InlineData("parameter", "dependent", false)]
    [InlineData("parameter", "pack", false)]
    [InlineData("parameter", "of-the-type", false)]
    [InlineData("other-name", "ordinary", false)]
    public void AParameterDoesNotRepeatItsMethodsTypeParameter(string named, string typeParameter, bool refused)
    {
        var type = fragment.Class("Program");
        var node = DeclarationFragments.At<ParameterNode>(30);
        var method = new Method("G", fragment.Built.Type("Int32"), [], DeclarationFragments.Public) { DeclarationNode = HandBuiltModel.Node(20) };
        var declared = typeParameter == "of-the-type" ? DeclarationFragments.Parameter(type, type.Scope, "T") : DeclarationFragments.Parameter(method, type.Scope, "T");
        declared.IsDependent = typeParameter is "dependent" or "pack";
        declared.PackKind = typeParameter == "pack" ? TypePackKind.Unbracketed : TypePackKind.None;

        if(named == "context-clause")
        {
            method.ContextBindingsList.Add(new ContextBinding(type, "T") { Node = node });
        }
        else
        {
            method.ParametersList.Add(new Parameter(named == "other-name" ? "t" : "T", type) { DeclarationNode = node });
        }

        Assert.Equal(refused ? [("T", node)] : [], DuplicateNames.InSignature(method).Select(repeat => (repeat.Name, repeat.Later)));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(false)]
    [InlineData(true)]
    public void ARepeatedTypeParameterNameIsReportedAtTheParameter(bool extension)
    {
        var parameter = DeclarationFragments.At<ParameterNode>(30);
        var method = new Method("G", fragment.Built.Type("Int32"), [new Parameter("T", fragment.Built.Type("Int32")) { DeclarationNode = parameter }], DeclarationFragments.Public)
        {
            DeclarationNode = HandBuiltModel.Node(20),
        };
        _ = DeclarationFragments.Parameter(method, fragment.Class("Program").Scope, "T");

        if(extension)
        {
            var block = new ExtensionSignatureFragments().Block(fragment.Built.Type("Int32"));
            block.MethodsList.Add(method);
            fragment.Extensions.Add(block);
        }
        else
        {
            fragment.Class("Holder").MethodsList.Add(method);
        }

        var finding = Assert.Single(fragment.Run(new DeclarationShapeAnalyzer()));

        Assert.Equal("MIST0723", finding.Number.Value);
        Assert.Equal(DiagnosticHelper.ResolveLocation(parameter).Location, finding.Location);
    }

    private SyntaxNode Declare(MemberType type, string kind, string name, int offset)
    {
        var integer = fragment.Built.Type("Int32");
        var node = HandBuiltModel.Node(offset);
        var closing = kind.StartsWith("qualified", StringComparison.Ordinal) ? fragment.Built.Type("String") : null;

        switch(kind)
        {
            case "field":
                ((ConcreteType)type).FieldsList.Add(new Field(name, integer, OwnershipKind.Unrestricted, DeclarationFragments.Public) { DeclarationNode = node });
                break;
            case "property" or "qualified-property":
                type.PropertiesList.Add(new Property(name, integer, DeclarationFragments.Public) { DeclarationNode = node, ImplementedClosing = closing });
                break;
            case "nested-type":
                _ = fragment.Class(name, type);
                break;
            default:
                type.MethodsList.Add(new Method(name, integer, [], DeclarationFragments.Public) { DeclarationNode = kind == "synthesized-method" ? null : node, ImplementedClosing = closing });
                break;
        }

        return node;
    }
}