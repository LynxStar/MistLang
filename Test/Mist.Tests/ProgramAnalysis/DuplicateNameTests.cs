using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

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
    [InlineData("field", "nested-type", true)]
    [InlineData("nested-type", "field", true)]
    [InlineData("property", "nested-type", true)]
    [InlineData("nested-type", "method", true)]
    [InlineData("method", "nested-generic", true)]
    [InlineData("nested-type", "nested-generic", false)]
    [InlineData("nested-alias", "field", false)]
    [InlineData("nested-type", "qualified-method", false)]
    public void OnlyMethodsShareANameInOneType(string first, string second, bool refused)
    {
        var type = fragment.Class("Der");
        var earlier = Named(type, first, "A", 10);
        var later = Named(type, second, "A", 30);
        var other = Named(type, "field", "a", 50);

        var repeats = DuplicateNames.InType([earlier, later, other]).ToList();

        Assert.Equal(refused ? [("A", later.Node!, earlier.Node)] : [], repeats.Select(repeat => (repeat.Name, repeat.Later, repeat.Earlier)));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void EachLaterMemberIsPairedWithAnEarlierOneItCannotShareWith()
    {
        var type = fragment.Class("Der");
        var last = Named(type, "method", "A", 50);
        var field = Named(type, "field", "A", 30);
        var first = Named(type, "method", "A", 10);

        Assert.Equal([(field.Node!, first.Node), (last.Node!, field.Node)], DuplicateNames.InType([last, field, first]).Select(repeat => (repeat.Later, repeat.Earlier)));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void DeclarationKindBreaksTiesAndOrdersNameGroups()
    {
        var type = fragment.Class("Der");
        var method = Named(type, "method", "A", 10);
        var property = Named(type, "property", "B", 20);
        var field = Named(type, "field", "B", 30);
        var tiedField = Named(type, "field", "A", 10);

        var repeats = DuplicateNames.InType([method, property, field, tiedField]).ToArray();

        Assert.Collection(repeats,
            repeat =>
            {
                Assert.Same(field.Node, repeat.Later);
                Assert.Same(property.Node, repeat.Earlier);
            },
            repeat =>
            {
                Assert.Same(method.Node, repeat.Later);
                Assert.Same(tiedField.Node, repeat.Earlier);
            });
    }

    [Fact]
    [Trait("Tier", "2")]
    public void ADuplicateMemberIsReportedOnceAndNamesTheEarlierDeclaration()
    {
        var type = fragment.Abstract("IShape");
        var integer = fragment.Built.Type("Int32");
        var earlier = HandBuiltModel.Node(10);
        var later = HandBuiltModel.Node(30);
        type.PropertiesList.Add(new Property("A", integer, DeclarationFragments.Public) { DeclarationNode = earlier });
        type.MethodsList.Add(new Method("A", integer, [], DeclarationFragments.Public) { DeclarationNode = later });

        var finding = Assert.Single(fragment.Run(new DeclarationShapeAnalyzer()));

        Assert.Equal("MIST0722", finding.Number.Value);
        Assert.Equal(DiagnosticHelper.ResolveLocation(later).Location, finding.Location);
        Assert.Equal(DiagnosticHelper.ResolveLocation(earlier).Location, Assert.Single(finding.Related).Location);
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

    [Fact]
    [Trait("Tier", "1")]
    public void EachLaterParameterOfANameIsPairedWithTheFirst()
    {
        var first = Declared("n", 10);
        var second = Declared("n", 20);
        var third = Declared("n", 30);

        var repeats = DuplicateNames.InParameters([first, Declared("N", 15), second, Declared("m", 25), third, new Parameter("m", fragment.Built.Type("Int32"))]);

        Assert.Equal(
            [("n", second.DeclarationNode!, first.DeclarationNode), ("n", third.DeclarationNode!, first.DeclarationNode)],
            repeats.Select(repeat => (repeat.Name, repeat.Later, repeat.Earlier)));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("method", false, true)]
    [InlineData("indexer", false, true)]
    [InlineData("method", true, false)]
    [InlineData("indexer", true, false)]
    public void ARepeatedParameterIsReportedOnlyWhereNoBodyDeclaresIt(string kind, bool hasBody, bool reported)
    {
        var type = fragment.Abstract("IA");
        var later = Declared("n", 30);
        List<Parameter> parameters = [Declared("n", 20), later];
        var body = hasBody ? HandBuiltModel.Block() : null;

        if(kind == "method")
        {
            type.MethodsList.Add(new Method("M", fragment.Built.Type("Int32"), parameters, DeclarationFragments.Public) { DeclarationNode = HandBuiltModel.Node(10), Body = body });
        }
        else
        {
            type.IndexersList.Add(new Indexer(fragment.Built.Type("Int32"), parameters, DeclarationFragments.Public)
            {
                DeclarationNode = HandBuiltModel.Node(10),
                Getter = new PropertyAccessor { IsAuto = !hasBody, Body = body },
            });
        }

        var findings = fragment.Run(new DeclarationShapeAnalyzer());

        Assert.Equal(
            reported ? [("MIST0367", DiagnosticHelper.ResolveLocation(later.DeclarationNode!).Location)] : [],
            findings.Select(finding => (finding.Number.Value, finding.Location)));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void ANestedNewtypeIsPlacedAtItsOwnDeclaration()
    {
        var type = fragment.Class("Der");
        var newtype = ParsedSyntax.Parse("type A<T> = new Base<T>;", MistParser.WithPositions.ParseNewtypeDeclaration);
        var declaration = (BodyTypeTypeDeclarationNode)ParsedSyntax.Parse("class Other<T> {}", MistParser.WithPositions.ParseTypeDeclaration);
        var body = declaration.TypeBody;
        var nested = new ClassType("A<>", "Refusal", type.Scope, type, declaration)
        {
            NewtypeDeclaration = newtype,
        };
        var generic = new ClassType("Other<>", "Refusal", type.Scope, type, declaration);
        type.NestedTypes.AddRange([nested, generic]);

        Assert.Equal(
            [new DeclaredName("A", nested, DeclaredNameKind.NestedType, null, newtype),
                new DeclaredName("Other", generic, DeclaredNameKind.NestedType, null, body)],
            DeclaredNames.Collect(type).ToArray());
    }

    private DeclaredName Named(MemberType type, string kind, string name, int offset)
    {
        var node = HandBuiltModel.Node(offset);
        var integer = fragment.Built.Type("Int32");
        var closing = kind.StartsWith("qualified", StringComparison.Ordinal) ? integer : null;
        return kind switch
        {
            "field" => new DeclaredName(name, new Field(name, integer, OwnershipKind.Unrestricted, DeclarationFragments.Public), DeclaredNameKind.Field, null, node),
            "property" or "qualified-property" => new DeclaredName(name, new Property(name, integer, DeclarationFragments.Public), DeclaredNameKind.Property, closing, node),
            "nested-alias" => new DeclaredName(name, fragment.Alias(name, integer, type), DeclaredNameKind.NestedType, null, node),
            "nested-type" or "nested-generic" => new DeclaredName(name,
                new ClassType(kind == "nested-generic" ? $"{name}<>" : name, "Refusal", type.Scope, type, null), DeclaredNameKind.NestedType, null, node),
            _ => new DeclaredName(name, new Method(name, integer, [], DeclarationFragments.Public), DeclaredNameKind.Method, closing,
                kind == "synthesized-method" ? null : node),
        };
    }

    private Parameter Declared(string name, int offset)
    {
        return new Parameter(name, fragment.Built.Type("Int32")) { DeclarationNode = DeclarationFragments.At<ParameterNode>(offset) };
    }
}