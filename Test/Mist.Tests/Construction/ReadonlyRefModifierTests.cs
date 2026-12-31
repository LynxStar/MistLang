using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Construction.Members;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Members;
using Mist.Tests.Helpers;

namespace Mist.Tests.Construction;

[Trait("Tier", "1")]
public sealed class ReadonlyRefModifierTests
{
    [Theory]
    [InlineData("class", true)]
    [InlineData("class", false)]
    [InlineData("static struct method", true)]
    [InlineData("static struct method", false)]
    [InlineData("extension", true)]
    [InlineData("extension", false)]
    public void EitherSpellingDeclaresAReadonlyRefReturn(string site, bool readonlyFirst)
    {
        var receiver = HandBuiltModel.Class("Box");
        IMethodHost host = site switch
        {
            "class" => receiver,
            "static struct method" => HandBuiltModel.Struct("Store"),
            "extension" => new ExtensionBlock("self", receiver.NamespaceName, receiver.Scope, null) { ResolvedReceiverType = receiver },
            _ => throw new ArgumentOutOfRangeException(nameof(site)),
        };

        var isStatic = site == "static struct method";
        var prefix = isStatic ? "static " : "";
        var written = readonlyFirst ? "readonly ref" : "ref readonly";
        var node = ParsedSyntax.Parse($"{prefix}{written} Int32 Read();", MistParser.WithPositions.ParseMethodDeclaration);

        var diagnostics = new DiagnosticBag();

        var modifiers = ModifierBuilder.ForMember(node, diagnostics, host);

        Assert.Equal(isStatic, modifiers.IsStatic);
        Assert.True(modifiers.IsRef);
        Assert.True(modifiers.ReturnsReadonlyRef);
        Assert.False(modifiers.IsReadonly);
        Assert.Empty(diagnostics.ToImmutableArray());
    }

    [Fact]
    public void APureClassDoesNotCallTheReadonlyOfAReadonlyRefReturnImpliedByPure()
    {
        var node = ParsedSyntax.Parse("readonly ref Int32 Read();", MistParser.WithPositions.ParseMethodDeclaration);
        var pure = HandBuiltModel.Class("Box");
        pure.Modifiers = new MemberModifiers { IsPure = true };
        var diagnostics = new DiagnosticBag();

        var modifiers = ModifierBuilder.ForMember(node, diagnostics, pure);

        Assert.True(modifiers.ReturnsReadonlyRef);
        Assert.Empty(diagnostics.ToImmutableArray());
    }

    [Fact]
    public void APureClassStillCallsAPlainReadonlyMemberImpliedByPure()
    {
        var node = ParsedSyntax.Parse("readonly Int32 Read();", MistParser.WithPositions.ParseMethodDeclaration);
        var pure = HandBuiltModel.Class("Box");
        pure.Modifiers = new MemberModifiers { IsPure = true };
        var diagnostics = new DiagnosticBag();

        var modifiers = ModifierBuilder.ForMember(node, diagnostics, pure);

        Assert.False(modifiers.ReturnsReadonlyRef);
        Assert.Equal("MIST0319", Assert.Single(diagnostics.ToImmutableArray()).Number.Value);
    }

    [Fact]
    public void TheStructInstanceSpellingRemainsAmbiguous()
    {
        var node = ParsedSyntax.Parse("readonly ref Int32 Read();", MistParser.WithPositions.ParseMethodDeclaration);
        var diagnostics = new DiagnosticBag();

        var modifiers = ModifierBuilder.ForMember(node, diagnostics, HandBuiltModel.Struct("Cell"));

        Assert.True(modifiers.IsRef);
        Assert.True(modifiers.IsReadonly);
        Assert.False(modifiers.ReturnsReadonlyRef);
        Assert.Empty(diagnostics.ToImmutableArray());
    }
}