using Mist.Backends.CSharpTranspiler.Staged.Tree;
using Mist.ProgramModel.Model.Members;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend.Staged.Tree;

[Trait("Tier", "1")]
public sealed class OverrideModifierTests
{
    [Fact]
    public void OnlyASealedFillClosesTheSlot()
    {
        var method = new Method("Fill", HandBuiltModel.Class("Item"), [], new MemberModifiers { IsSealed = true });

        Assert.True(TreeBuilder.SealedOverride(method, true));
        Assert.False(TreeBuilder.SealedOverride(method, false));
    }
}