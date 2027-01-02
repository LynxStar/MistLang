using System.Reflection;
using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Construction.Members;
using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using SyntaxNode = Storm.Runtime.SyntaxNode;

namespace Mist.Tests.Construction;

[Trait("Tier", "1")]
public sealed class WrittenModifiersTests
{
    [Theory]
    [InlineData("none", "method", Accessibility.Internal)]
    [InlineData("class", "method", Accessibility.Private)]
    [InlineData("struct", "method", Accessibility.Private)]
    [InlineData("abstract", "method", Accessibility.Public)]
    [InlineData("enum", "method", Accessibility.Public)]
    [InlineData("newtype", "method", Accessibility.Private)]
    [InlineData("none", "constructor", Accessibility.Public)]
    [InlineData("class", "constructor", Accessibility.Public)]
    public void AnUnwrittenAccessibilityFollowsTheDeclaringTypeExceptOnAConstructor(string owner, string declaration, Accessibility expected)
    {
        Assert.Equal(expected, Written(declaration, "static").Declared(Owner(owner)).Accessibility);
    }

    [Theory]
    [InlineData("protected", Accessibility.Protected)]
    [InlineData("private internal", Accessibility.Public)]
    [InlineData("internal protected", Accessibility.Public)]
    [InlineData("private private", Accessibility.Public)]
    public void SeveralAccessModifiersAnswerPublicAndReportNothing(string written, Accessibility expected)
    {
        var judgment = Written("method", written).Declared(HandBuiltModel.Class("Box"));

        Assert.Equal(expected, judgment.Accessibility);
        Assert.Empty(judgment.Findings);
    }

    [Theory]
    [InlineData("method", "", true)]
    [InlineData("method", "static", false)]
    [InlineData("method", "pure", false)]
    [InlineData("property", "", true)]
    [InlineData("expression-property", "", true)]
    [InlineData("indexer", "", true)]
    [InlineData("field", "", false)]
    [InlineData("constructor", "", false)]
    [InlineData("operator", "", false)]
    public void OnlyAnInstanceCallableThatIsNotPureInheritsLocal(string declaration, string written, bool expected)
    {
        var owner = HandBuiltModel.Class("Box");
        owner.Modifiers = new MemberModifiers { IsLocal = true };

        Assert.Equal(expected, Written(declaration, written).Inherited(owner).IsLocal);
    }

    [Theory]
    [InlineData("method", "", true, null)]
    [InlineData("method", "pure local", true, null)]
    [InlineData("method", "local", true, "PureAndLocal")]
    [InlineData("method", "local readonly", true, "PureAndLocal")]
    [InlineData("property", "readonly", true, "ReadonlyImpliedByPure")]
    [InlineData("field", "readonly", false, null)]
    public void APureTypeReachesEveryMemberButAField(string declaration, string written, bool isPure, string? expected)
    {
        var owner = HandBuiltModel.Struct("Box");
        owner.Modifiers = new MemberModifiers { IsPure = true, IsReadonly = true };

        var judgment = Written(declaration, written).Inherited(owner);

        Assert.Equal((isPure, true), (judgment.IsPure, judgment.IsReadonly));
        Assert.Equal(expected, judgment.Findings.SingleOrDefault()?.Refusal.ToString());
    }

    [Theory]
    [InlineData("operator", "local", "an operator")]
    [InlineData("cast-operator", "local", "a cast operator")]
    [InlineData("field", "pure", "a field")]
    [InlineData("alias", "pure", "a type alias")]
    [InlineData("newtype", "local", "a newtype")]
    [InlineData("enum", "pure", "an enum")]
    [InlineData("associated-type", "local", "an associated type")]
    public void AMisplacedPromiseNamesItsModifierAndPlace(string declaration, string written, string place)
    {
        var finding = Assert.Single(Written(declaration, written).Declared(declaringType: null).Findings);

        Assert.Equal((ModifierRefusal.MisplacedPurity, written, place), (finding.Refusal, finding.Written, finding.Place));
        Assert.Equal(written == "pure" && declaration is "field" or "alias", finding.Hint.Contains("names the alias", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("constructor", "local")]
    [InlineData("method", "local static")]
    [InlineData("local-function", "static local")]
    public void LocalNeedsAnInstance(string declaration, string written)
    {
        Assert.Equal(ModifierRefusal.LocalWithoutInstance, Assert.Single(Written(declaration, written).Declared(declaringType: null).Findings).Refusal);
    }

    [Fact]
    public void FindingsKeepTheirOrderAndAnchorFromTheDeclarationToTheOwner()
    {
        var node = ParsedSyntax.Parse("    affine linear stampable local ref Vec operator +() { }", MistParser.WithPositions.ParseOperatorDeclaration);
        var owner = HandBuiltModel.Class("Vec");
        owner.Modifiers = new MemberModifiers { IsPure = true };
        var diagnostics = new DiagnosticBag();

        _ = ModifierBuilder.ForMember(node, diagnostics, owner);

        Assert.Equal(
            ["MIST0316", "MIST0317", "MIST0321", "MIST0046", "MIST0040", "MIST0318"],
            diagnostics.Admitted.Select(diagnostic => diagnostic.Number.Value));
        Assert.All(diagnostics.Admitted, diagnostic => Assert.Equal(5, diagnostic.Position().Start.Column));
    }

    [Fact]
    public void AnAbsentModifierListTakesTheDefaults()
    {
        var node = ParsedSyntax.Parse("Int32 M() { }", MistParser.WithPositions.ParseMethodDeclaration);
        node.Modifiers = default;
        var diagnostics = new DiagnosticBag();

        Assert.Equal(
            new MemberModifiers { Accessibility = Accessibility.Private },
            ModifierBuilder.ForMember(node, diagnostics, HandBuiltModel.Class("Box")));
        Assert.Empty(diagnostics.Admitted);
    }

    [Fact]
    public void AnExtensionMemberInheritsNothing()
    {
        var receiver = HandBuiltModel.Class("Box");
        receiver.Modifiers = new MemberModifiers { IsPure = true, IsReadonly = true };
        IGenericDeclaration block = new ExtensionBlock("self", receiver.NamespaceName, receiver.Scope, null) { ResolvedReceiverType = receiver };

        var judgment = Written("method", "local").Inherited(block);

        Assert.Equal((Accessibility.Internal, false, false, true), (judgment.Accessibility, judgment.IsPure, judgment.IsReadonly, judgment.IsLocal));
        Assert.Empty(judgment.Findings);
    }

    [Fact]
    public void TheSelectedTargetHoldsTheDecisions()
    {
        var target = typeof(WrittenModifiersTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "ProgramModelTarget").Value;

        Assert.All(
            [typeof(WrittenModifiers), typeof(DeclarationPlacement), typeof(ModifierJudgment), typeof(ModifierFinding), typeof(ModifierRefusal)],
            type => Assert.Equal(target, type.Assembly.GetName().Name));
        Assert.Equal(target == "Mist.Core", typeof(ModifierBuilder).Assembly.GetType(typeof(WrittenModifiers).FullName!) is not null);
    }

    private static WrittenModifiers Written(string declaration, string modifiers)
    {
        SyntaxNode node = declaration switch
        {
            "method" => ParsedSyntax.Parse("Int32 M() { }", MistParser.WithPositions.ParseMethodDeclaration),
            "local-function" => ParsedSyntax.Parse("Int32 F() { }", MistParser.WithPositions.ParseLocalFunctionDeclaration),
            "constructor" => ParsedSyntax.Parse("Box() { }", MistParser.WithPositions.ParseConstructorDeclaration),
            "property" => ParsedSyntax.Parse("Int32 P { get; }", MistParser.WithPositions.ParsePropertyDeclaration),
            "expression-property" => ParsedSyntax.Parse("Int32 P => 1;", MistParser.WithPositions.ParsePropertyDeclaration),
            "indexer" => ParsedSyntax.Parse("Int32 this[Int32 slot] { get; }", MistParser.WithPositions.ParseIndexerDeclaration),
            "field" => ParsedSyntax.Parse("Int32 value;", MistParser.WithPositions.ParseFieldDeclaration),
            "operator" => ParsedSyntax.Parse("Box operator +() { }", MistParser.WithPositions.ParseOperatorDeclaration),
            "cast-operator" => ParsedSyntax.Parse("explicit operator Int32() { }", MistParser.WithPositions.ParseCastOperatorDeclaration),
            "alias" => ParsedSyntax.Parse("type A = Int32;", MistParser.WithPositions.ParseTypeAliasDeclaration),
            "newtype" => ParsedSyntax.Parse("type N = new Int32;", MistParser.WithPositions.ParseNewtypeDeclaration),
            "enum" => ParsedSyntax.Parse("enum E { }", MistParser.WithPositions.ParseEnumDeclaration),
            "associated-type" => ParsedSyntax.Parse("type Item;", MistParser.WithPositions.ParseAssociatedTypeSlotDeclaration),
            _ => throw new ArgumentException("Unknown declaration", nameof(declaration)),
        };
        return new WrittenModifiers(node,
            [.. modifiers.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(modifier => ParsedSyntax.Parse(modifier, MistParser.WithPositions.ParseModifier))]);
    }

    private static IMistType? Owner(string owner)
    {
        return owner switch
        {
            "none" => null,
            "class" => HandBuiltModel.Class("Box"),
            "struct" => HandBuiltModel.Struct("Box"),
            "abstract" => new AbstractType("IBox", "Probe", new Scope(null), null, null),
            "enum" => HandBuiltModel.Enum("Kind", HandBuiltModel.Class("Int32")),
            "newtype" => HandBuiltModel.Newtype("Wrapped", HandBuiltModel.Class("Int32")),
            _ => throw new ArgumentException("Unknown owner", nameof(owner)),
        };
    }
}