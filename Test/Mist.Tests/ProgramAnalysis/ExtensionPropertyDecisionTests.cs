using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model.Members;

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
        AccessorDeclarationNode accessor = form switch
        {
            "block set" => new BlockSetAccessorAccessorDeclarationNode(),
            "expression set" => new ExpressionSetAccessorAccessorDeclarationNode(),
            "block init" => new BlockInitAccessorAccessorDeclarationNode(),
            "expression init" => new ExpressionInitAccessorAccessorDeclarationNode(),
            _ => throw new ArgumentException("Unknown accessor form", nameof(form)),
        };

        Assert.Same(ProgramAnalysisDiagnostics.ReadonlyExtensionProperty, ExtensionPropertyDecision.Declaration(Extension(accessor)));
    }

    [Fact]
    public void AFollowingAutoAccessorDoesNotHideTheBodiedAccessor()
    {
        var property = Extension(new BlockSetAccessorAccessorDeclarationNode(), new AutoInitAccessorAccessorDeclarationNode());

        Assert.Same(ProgramAnalysisDiagnostics.ReadonlyExtensionProperty, ExtensionPropertyDecision.Declaration(property));
    }

    [Fact]
    public void AGetterOnlyPropertyAndAutoAccessorsProduceNoFindingFromThisRule()
    {
        Assert.Null(ExtensionPropertyDecision.Declaration(Extension(new BlockGetAccessorAccessorDeclarationNode())));
        Assert.Null(ExtensionPropertyDecision.Declaration(Extension(new ExpressionGetAccessorAccessorDeclarationNode())));
        Assert.Null(ExtensionPropertyDecision.Declaration(Extension(new AutoSetAccessorAccessorDeclarationNode())));
        Assert.Null(ExtensionPropertyDecision.Declaration(Extension(new AutoInitAccessorAccessorDeclarationNode())));
    }

    [Fact]
    public void AnOrdinaryPropertyMayDeclareABodiedSetter()
    {
        var fragments = new ExtensionSignatureFragments();
        var property = new Property("Value", fragments.Integer, default)
        {
            DeclarationNode = new BlockPropertyPropertyDeclarationNode { Accessors = [new BlockSetAccessorAccessorDeclarationNode()] },
        };

        Assert.Null(ExtensionPropertyDecision.Declaration(property));
    }

    private static Property Extension(params AccessorDeclarationNode[] accessors)
    {
        var fragments = new ExtensionSignatureFragments();
        return new Property("Value", fragments.Integer, default)
        {
            DeclaringBlock = fragments.Block(fragments.Integer),
            DeclarationNode = new BlockPropertyPropertyDeclarationNode { Accessors = [.. accessors] },
        };
    }
}