using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model.Members;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class ExtensionPropertyDecisionTests
{
    [Theory]
    [InlineData("block set")]
    [InlineData("expression set")]
    [InlineData("block init")]
    [InlineData("expression init")]
    public void ADeclaredBodiedWriteAccessorIsRefused(string form)
    {
        var accessor = form switch
        {
            "block set" => "set {}",
            "expression set" => "set => value;",
            "block init" => "init {}",
            "expression init" => "init => value;",
            _ => throw new ArgumentException("Unknown accessor form", nameof(form)),
        };

        Assert.Same(ProgramAnalysisDiagnostics.ReadonlyExtensionProperty, ExtensionPropertyDecision.Declaration(Extension(accessor)));
    }

    [Fact]
    public void AFollowingAutoAccessorDoesNotHideTheBodiedAccessor()
    {
        var property = Extension("set {} init;");

        Assert.Same(ProgramAnalysisDiagnostics.ReadonlyExtensionProperty, ExtensionPropertyDecision.Declaration(property));
    }

    [Fact]
    public void AGetterOnlyPropertyAndAutoAccessorsProduceNoFindingFromThisRule()
    {
        Assert.Null(ExtensionPropertyDecision.Declaration(Extension("get {}")));
        Assert.Null(ExtensionPropertyDecision.Declaration(Extension("get => 0;")));
        Assert.Null(ExtensionPropertyDecision.Declaration(Extension("set;")));
        Assert.Null(ExtensionPropertyDecision.Declaration(Extension("init;")));
    }

    [Fact]
    public void AnOrdinaryPropertyMayDeclareABodiedSetter()
    {
        var fragments = new ExtensionSignatureFragments();
        var property = new Property("Value", fragments.Integer, default)
        {
            DeclarationNode = ParsedSyntax.Parse("Int32 Value { set {} }", MistParser.WithPositions.ParsePropertyDeclaration),
        };

        Assert.Null(ExtensionPropertyDecision.Declaration(property));
    }

    private static Property Extension(string accessors)
    {
        var fragments = new ExtensionSignatureFragments();
        return new Property("Value", fragments.Integer, default)
        {
            DeclaringBlock = fragments.Block(fragments.Integer),
            DeclarationNode = ParsedSyntax.Parse($"Int32 Value {{ {accessors} }}", MistParser.WithPositions.ParsePropertyDeclaration),
        };
    }
}