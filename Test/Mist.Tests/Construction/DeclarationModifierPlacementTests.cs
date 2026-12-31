using Mist.Generated;
using Mist.ProgramModel.Construction.Members;
using Mist.Tests.Helpers;
using SyntaxNode = Storm.Runtime.SyntaxNode;

namespace Mist.Tests.Construction;

[Trait("Tier", "1")]
public sealed class DeclarationModifierPlacementTests
{
    [Theory]
    [InlineData("enum")]
    [InlineData("alias")]
    [InlineData("newtype")]
    [InlineData("class")]
    [InlineData("struct")]
    [InlineData("abstract")]
    public void AsyncOnATypeDeclarationIsRefused(string declaration)
    {
        var refusal = Assert.Single(DeclarationModifierPlacement.Refusals(Declaration(declaration), [Modifier("async")]));

        Assert.Equal("MIST0323", refusal.Number.Value);
    }

    [Theory]
    [InlineData("public static ref")]
    [InlineData("public static readonly ref")]
    public void RefOnAnOperatorIsRefused(string written)
    {
        var refusal = Assert.Single(DeclarationModifierPlacement.Refusals(
            Declaration("operator"), [.. written.Split(' ').Select(Modifier)]));

        Assert.Equal("MIST0040", refusal.Number.Value);
    }

    [Theory]
    [InlineData("sealed", "MIST0043")]
    [InlineData("readonly", "MIST0044")]
    [InlineData("owned", "MIST0045")]
    [InlineData("affine", "MIST0046")]
    public void AnUnsupportedOperatorModifierIsRefusedOnce(string modifier, string expected)
    {
        var refusal = Assert.Single(DeclarationModifierPlacement.Refusals(Declaration("operator"),
            [Modifier("public"), Modifier("static"), Modifier(modifier), Modifier(modifier)]));

        Assert.Equal(expected, refusal.Number.Value);
    }

    [Theory]
    [InlineData("public static")]
    [InlineData("public pure static")]
    [InlineData("intrinsic public pure static")]
    public void SupportedOrdinaryAndIntrinsicOperatorModifiersAreAdmitted(string written)
    {
        Assert.Empty(DeclarationModifierPlacement.Refusals(Declaration("operator"), [.. written.Split(' ').Select(Modifier)]));
    }

    [Theory]
    [InlineData("public ref")]
    [InlineData("public readonly ref")]
    [InlineData("public ref readonly")]
    [InlineData("public static ref")]
    [InlineData("private static readonly ref")]
    public void RefOnAFieldIsRefusedOnce(string written)
    {
        var refusal = Assert.Single(DeclarationModifierPlacement.Refusals(
            Declaration("field"), [.. written.Split(' ').Select(Modifier)]));

        Assert.Equal("MIST0047", refusal.Number.Value);
    }

    [Fact]
    public void AModifierWrittenTwiceIsRefusedOnce()
    {
        _ = Assert.Single(DeclarationModifierPlacement.Refusals(Declaration("class"), [Modifier("async"), Modifier("async")]));
    }

    [Fact]
    public void ARefParameterOnAnOperatorIsNotRefused()
    {
        var plus = ParsedSyntax.Parse("Vec operator +(ref Vec left, Vec right) { }",
            MistParser.WithPositions.ParseOperatorDeclaration);

        Assert.Empty(DeclarationModifierPlacement.Refusals(plus, [Modifier("public"), Modifier("static")]));
    }

    [Theory]
    [InlineData("class", "readonly")]
    [InlineData("struct", "readonly")]
    [InlineData("abstract", "readonly")]
    [InlineData("enum", "readonly")]
    [InlineData("newtype", "readonly")]
    [InlineData("class", "owned")]
    [InlineData("struct", "owned")]
    [InlineData("class", "affine")]
    [InlineData("struct", "affine")]
    [InlineData("struct", "ref")]
    [InlineData("method", "async")]
    [InlineData("local-function", "async")]
    [InlineData("method", "ref")]
    [InlineData("field", "readonly")]
    [InlineData("field", "static")]
    [InlineData("operator", "pure")]
    [InlineData("operator", "intrinsic")]
    public void ASpecifiedPlacementIsAdmitted(string declaration, string modifier)
    {
        Assert.Empty(DeclarationModifierPlacement.Refusals(Declaration(declaration), [Modifier(modifier)]));
    }

    [Theory]
    [InlineData("operator", "async")]
    [InlineData("cast-operator", "async")]
    [InlineData("constructor", "async")]
    [InlineData("field", "async")]
    [InlineData("property", "async")]
    [InlineData("indexer", "async")]
    [InlineData("enum", "pure")]
    [InlineData("class", "ref")]
    [InlineData("abstract", "owned")]
    [InlineData("alias", "sealed")]
    public void APlacementAnotherRuleRefusesIsLeftToThatRule(string declaration, string modifier)
    {
        Assert.Empty(DeclarationModifierPlacement.Refusals(Declaration(declaration), [Modifier(modifier)]));
    }

    private static SyntaxNode Declaration(string declaration)
    {
        return declaration switch
        {
            "enum" => ParsedSyntax.Parse("enum E { }", MistParser.WithPositions.ParseEnumDeclaration),
            "alias" => ParsedSyntax.Parse("type A = Int32;", MistParser.WithPositions.ParseTypeAliasDeclaration),
            "newtype" => ParsedSyntax.Parse("type N = new Int32;", MistParser.WithPositions.ParseNewtypeDeclaration),
            "class" or "struct" or "abstract" => ParsedSyntax.Parse($"{declaration} Vec {{ }}", MistParser.WithPositions.ParseTypeBodyDeclaration),
            "method" => ParsedSyntax.Parse("Int32 M() { }", MistParser.WithPositions.ParseMethodDeclaration),
            "local-function" => ParsedSyntax.Parse("Int32 F() { }", MistParser.WithPositions.ParseLocalFunctionDeclaration),
            "operator" => ParsedSyntax.Parse("Vec operator +() { }", MistParser.WithPositions.ParseOperatorDeclaration),
            "cast-operator" => ParsedSyntax.Parse("explicit operator Int32() { }", MistParser.WithPositions.ParseCastOperatorDeclaration),
            "constructor" => ParsedSyntax.Parse("Vec() { }", MistParser.WithPositions.ParseConstructorDeclaration),
            "field" => ParsedSyntax.Parse("Int32 value;", MistParser.WithPositions.ParseFieldDeclaration),
            "property" => ParsedSyntax.Parse("Int32 P { get; }", MistParser.WithPositions.ParsePropertyDeclaration),
            "indexer" => ParsedSyntax.Parse("Int32 this[Int32 slot] { get; }", MistParser.WithPositions.ParseIndexerDeclaration),
            _ => throw new ArgumentException("Unknown declaration", nameof(declaration)),
        };
    }

    private static ModifierNode Modifier(string modifier)
    {
        return ParsedSyntax.Parse(modifier, MistParser.WithPositions.ParseModifier);
    }
}