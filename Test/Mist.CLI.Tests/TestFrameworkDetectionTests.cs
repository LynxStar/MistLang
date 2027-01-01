using System.Collections.Immutable;
using Mist.Driver;
using Mist.Driver.Contracts;
using Mist.Generated;
using Mist.Tests.Helpers;
using Storm.Runtime;
using SourceText = Mist.Common.Source.SourceText;

namespace Mist.CLI.Tests;

[Trait("Tier", "1")]
public sealed class TestFrameworkDetectionTests
{
    [Theory]
    [InlineData("Fact", "Trait", true)]
    [InlineData("Trait", "Fact", true)]
    [InlineData("Trait", "Example", false)]
    public void ShouldWarn_ChecksEveryAttributeInAList(string first, string second, bool expected)
    {
        var method = ParsedSyntax.Parse($"[{first}, {second}] void Check() {{}}", MistParser.WithPositions.ParseMethodDeclaration);
        var unit = Unit(method);

        Assert.Equal(expected, TestFrameworkDetection.ShouldWarn([unit], []));
    }

    [Fact]
    public void ShouldWarn_WhenOnlyOneOfSeveralFilesHasATestAttribute()
    {
        var empty = Unit(ParsedSyntax.Parse("", MistParser.WithPositions.ParseCompilationUnit));
        var test = Unit(ParsedSyntax.Parse("[Fact] void Check() {}", MistParser.WithPositions.ParseMethodDeclaration));
        ImmutableArray<CompilationUnit> units = [empty, test];

        Assert.True(TestFrameworkDetection.ShouldWarn(units, []));
        Assert.False(TestFrameworkDetection.ShouldWarn(units, [new NuGetPackageReference("xunit", "2.9.3")]));
    }

    [Fact]
    public void ShouldWarn_WhenNoPackageListWasGiven()
    {
        ImmutableArray<NuGetPackageReference> packages = default;

        var method = ParsedSyntax.Parse("[Fact] void Check() {}", MistParser.WithPositions.ParseMethodDeclaration);
        Assert.True(TestFrameworkDetection.ShouldWarn([Unit(method)], packages));
    }

    [Fact]
    public void ShouldWarn_IgnoresTestAttributesOutsideRootProjectMethods()
    {
        var method = ParsedSyntax.Parse("[Fact] void Check() {}", MistParser.WithPositions.ParseMethodDeclaration);
        var testUnit = Unit(method);
        var type = ParsedSyntax.Parse("[Fact] class Checks {}", MistParser.WithPositions.ParseTypeBodyDeclaration);

        Assert.False(TestFrameworkDetection.ShouldWarn(
            [Unit(type), testUnit with { IsStdlib = true }, testUnit with { OriginProjectPath = "reference" }], []));
    }

    internal static CompilationUnit Unit(SyntaxNode syntax)
    {
        return new CompilationUnit(new SourceText("Tests.mist", ""), "Tests", ".") { Ast = syntax };
    }

    internal static MethodDeclarationNode Method(string first, params string[] rest)
    {
        return new MethodDeclarationNode
        {
            Attributes = [new AttributeListNode { Attribute = Attribute(first), Attributes = [.. rest.Select(Attribute)] }],
        };
    }

    private static AttributeNode Attribute(string name)
    {
        var parts = name.Split('.');
        return new AttributeNode
        {
            Name = new QualifiedIdentifierNode { IDENTIFIER = Identifier(parts[0]), IDENTIFIERs = [.. parts.Skip(1).Select(Identifier)] },
        };
    }

    private static Token Identifier(string name)
    {
        return new Token((int)TokenKind.IDENTIFIER, default, default, default, TokenChannel.Default, name);
    }
}