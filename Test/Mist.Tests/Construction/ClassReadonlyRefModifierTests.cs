using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Construction.Members;
using Mist.ProgramModel.Model.Members;
using Mist.Tests.Helpers;

namespace Mist.Tests.Construction;

[Trait("Tier", "1")]
public sealed class ClassReadonlyRefModifierTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void EitherSpellingDeclaresAReadonlyRefReturnNotAReceiverPromise(bool readonlyFirst)
    {
        var node = BindingFragments.At<MethodDeclarationNode>();
        var read = new ReadonlyModifierModifierNode();
        var reference = new RefModifierModifierNode();
        node.Modifiers = readonlyFirst ? [read, reference] : [reference, read];
        var diagnostics = new DiagnosticBag();

        var modifiers = ModifierBuilder.ForMember(node, diagnostics, HandBuiltModel.Class("Program"));

        Assert.True(modifiers.IsRef);
        Assert.True(modifiers.ReturnsReadonlyRef);
        Assert.False(modifiers.IsReadonly);
        Assert.Empty(diagnostics.ToImmutableArray());
    }

    [Fact]
    public void APureClassDoesNotCallTheReadonlyOfAReadonlyRefReturnImpliedByPure()
    {
        var node = BindingFragments.At<MethodDeclarationNode>();
        node.Modifiers = [new ReadonlyModifierModifierNode(), new RefModifierModifierNode()];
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
        var node = BindingFragments.At<MethodDeclarationNode>();
        node.Modifiers = [new ReadonlyModifierModifierNode()];
        var pure = HandBuiltModel.Class("Box");
        pure.Modifiers = new MemberModifiers { IsPure = true };
        var diagnostics = new DiagnosticBag();

        var modifiers = ModifierBuilder.ForMember(node, diagnostics, pure);

        Assert.False(modifiers.ReturnsReadonlyRef);
        Assert.Equal("MIST0319", Assert.Single(diagnostics.ToImmutableArray()).Number.Value);
    }

    [Fact]
    public void TheStructSpellingRemainsAmbiguous()
    {
        var node = BindingFragments.At<MethodDeclarationNode>();
        node.Modifiers = [new ReadonlyModifierModifierNode(), new RefModifierModifierNode()];
        var diagnostics = new DiagnosticBag();

        var modifiers = ModifierBuilder.ForMember(node, diagnostics, HandBuiltModel.Struct("Cell"));

        Assert.True(modifiers.IsRef);
        Assert.True(modifiers.IsReadonly);
        Assert.False(modifiers.ReturnsReadonlyRef);
        Assert.Empty(diagnostics.ToImmutableArray());
    }
}