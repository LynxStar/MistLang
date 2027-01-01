using Mist.Common.Diagnostics;
using Mist.Common.Source;
using Mist.Generated;
using Mist.ProgramModel.Construction.Members;
using Mist.ProgramModel.Model.Members;
using Mist.Tests.Helpers;

namespace Mist.Tests.Construction;

[Trait("Tier", "2")]
public sealed class ModifierPlacementBuildTests
{
    [Theory]
    [InlineData("enum")]
    [InlineData("alias")]
    [InlineData("newtype")]
    [InlineData("class")]
    [InlineData("struct")]
    [InlineData("abstract")]
    public void AsyncOnATypeDeclarationIsReportedOnceAtIt(string declaration)
    {
        var diagnostics = new DiagnosticBag();

        _ = Build(declaration, diagnostics, new AsyncModifierModifierNode());

        var diagnostic = Assert.Single(diagnostics.ToImmutableArray());
        Assert.Equal("MIST0323", diagnostic.Number.Value);
        Assert.Equal(31, diagnostic.Position().Start.Column);
    }

    [Theory]
    [InlineData("class")]
    [InlineData("abstract")]
    [InlineData("ref struct")]
    [InlineData("alias")]
    [InlineData("field")]
    [InlineData("method")]
    public void StampableRequiresANonRefStruct(string declaration)
    {
        var diagnostics = new DiagnosticBag();
        var modifier = ParsedSyntax.Parse("stampable", MistParser.WithPositions.ParseModifier);
        _ = declaration == "ref struct"
            ? Build("struct", diagnostics, modifier, ParsedSyntax.Parse("ref", MistParser.WithPositions.ParseModifier))
            : Build(declaration, diagnostics, modifier);

        var error = Assert.Single(diagnostics.ToImmutableArray());
        Assert.Equal(DiagnosticSeverity.Error, error.Severity);
        Assert.Equal("MIST0317", error.Number.Value);
        Assert.Equal(31, error.Position().Start.Column);
    }

    [Fact]
    public void RefOnAnOperatorIsReportedOnceAtIt()
    {
        var diagnostics = new DiagnosticBag();

        _ = Build("operator", diagnostics, new RefModifierModifierNode());

        var diagnostic = Assert.Single(diagnostics.ToImmutableArray());
        Assert.Equal("MIST0040", diagnostic.Number.Value);
        Assert.Equal(31, diagnostic.Position().Start.Column);
    }

    [Theory]
    [InlineData("sealed", "MIST0043")]
    [InlineData("readonly", "MIST0044")]
    [InlineData("owned", "MIST0045")]
    [InlineData("affine", "MIST0046")]
    public void AnUnsupportedOperatorModifierIsReportedOnceAtItsDeclaration(string modifier, string expected)
    {
        var diagnostics = new DiagnosticBag();
        var written = modifier switch
        {
            "sealed" => (ModifierNode)new SealedModifierModifierNode(),
            "readonly" => new ReadonlyModifierModifierNode(),
            "owned" => new OwnedModifierModifierNode(),
            _ => new AffineModifierModifierNode(),
        };

        _ = Build("operator", diagnostics, written);

        var diagnostic = Assert.Single(diagnostics.ToImmutableArray());
        Assert.Equal(expected, diagnostic.Number.Value);
        Assert.Equal(31, diagnostic.Position().Start.Column);
        Assert.Equal("hand-built.mist", diagnostic.Location.Path);
    }

    [Fact]
    public void ReadonlyRefOperatorRetainsItsSingleRefReturnRefusal()
    {
        var diagnostics = new DiagnosticBag();

        _ = Build("operator", diagnostics, new ReadonlyModifierModifierNode(), new RefModifierModifierNode());

        Assert.Equal("MIST0040", Assert.Single(diagnostics.ToImmutableArray()).Number.Value);
    }

    [Fact]
    public void StandardIntrinsicPureOperatorRetainsItsCallableMetadata()
    {
        var diagnostics = new DiagnosticBag();

        var modifiers = Build("operator", diagnostics, new IntrinsicModifierModifierNode(), new PureModifierModifierNode());

        Assert.Empty(diagnostics.ToImmutableArray());
        Assert.True(modifiers.IsIntrinsic);
        Assert.True(modifiers.IsStatic);
        Assert.True(modifiers.IsPure);
        Assert.True(modifiers.IsReadonly);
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
    [InlineData("method", "async")]
    [InlineData("method", "ref")]
    [InlineData("operator", "pure")]
    public void ASpecifiedPlacementBuildsWithoutADiagnostic(string declaration, string modifier)
    {
        var diagnostics = new DiagnosticBag();

        _ = Build(declaration, diagnostics, modifier switch
        {
            "readonly" => new ReadonlyModifierModifierNode(),
            "owned" => new OwnedModifierModifierNode(),
            "affine" => new AffineModifierModifierNode(),
            "async" => new AsyncModifierModifierNode(),
            "ref" => new RefModifierModifierNode(),
            _ => new PureModifierModifierNode(),
        });

        Assert.Empty(diagnostics.ToImmutableArray());
    }

    [Fact]
    public void PureAndAsyncOnAnEnumAreEachReportedOnce()
    {
        var diagnostics = new DiagnosticBag();

        _ = Build("enum", diagnostics, new PureModifierModifierNode(), new AsyncModifierModifierNode());

        Assert.Equal(
            ["MIST0321", "MIST0323"],
            diagnostics.ToImmutableArray().Select(diagnostic => diagnostic.Number.Value));
    }

    private static MemberModifiers Build(string declaration, DiagnosticBag diagnostics, params ModifierNode[] modifiers)
    {
        const string padding = "                              ";
        switch(declaration)
        {
            case "enum":
                var enumeration = ParsedSyntax.Parse(padding + "enum Shape { A }", MistParser.WithPositions.ParseEnumDeclaration);
                enumeration.Modifiers = [.. modifiers];
                return ModifierBuilder.Build(enumeration, diagnostics, declaringType: null);

            case "alias":
                var alias = ParsedSyntax.Parse(padding + "type Shape = int;", MistParser.WithPositions.ParseTypeAliasDeclaration);
                alias.Modifiers = [.. modifiers];
                return ModifierBuilder.Build(alias, diagnostics, declaringType: null);

            case "newtype":
                var newtype = ParsedSyntax.Parse(padding + "type Shape = new int;", MistParser.WithPositions.ParseNewtypeDeclaration);
                newtype.Modifiers = [.. modifiers];
                return ModifierBuilder.Build(newtype, diagnostics, declaringType: null);

            case "class":
            case "struct":
            case "abstract":
                var body = ParsedSyntax.Parse(padding + $"{declaration} Shape {{ }}", MistParser.WithPositions.ParseTypeBodyDeclaration);
                body.Modifiers = [.. modifiers];
                return ModifierBuilder.Build(body, diagnostics, declaringType: null);

            case "field":
                var field = ParsedSyntax.Parse(padding + "int Shape;", MistParser.WithPositions.ParseFieldDeclaration);
                field.Modifiers = [.. modifiers];
                return ModifierBuilder.ForMember(field, diagnostics, HandBuiltModel.Struct("Vec"));

            case "method":
                var method = ParsedSyntax.Parse(padding + "int Shape();", MistParser.WithPositions.ParseMethodDeclaration);
                method.Modifiers = [.. modifiers];
                return ModifierBuilder.ForMember(method, diagnostics, HandBuiltModel.Struct("Vec"));

            case "operator":
                const string operatorText = padding + "public static int operator +(int a, int b);";
                var plus = ParsedSyntax.Parse(operatorText, MistParser.WithPositions.ParseOperatorDeclaration);
                plus.Origin = new ParsedOrigin(new SourceText("hand-built.mist", operatorText));
                plus.Modifiers = [.. plus.Modifiers, .. modifiers];
                return ModifierBuilder.ForMember(plus, diagnostics, HandBuiltModel.Struct("Vec"));

            default:
                throw new ArgumentException("Unknown declaration", nameof(declaration));
        }
    }
}