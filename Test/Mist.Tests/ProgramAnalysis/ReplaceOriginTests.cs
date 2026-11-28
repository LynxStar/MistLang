using Mist.ProgramAnalysis;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.OwnedSlotFragments;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class ReplaceOriginTests
{
    private readonly OwnedSlotFragments f = new();

    [Theory]
    [InlineData("a borrowed ref parameter")]
    [InlineData("a field of this")]
    [InlineData("a take from a field")]
    public void AReplaceOfAnOwnedValueYieldsTheOldValueOwned(string slot)
    {
        var s = Bound(Parameter("s", f.Engine, OwnershipKind.Borrowed, isRef: true));
        var replace = slot switch
        {
            "a borrowed ref parameter" => new ReplaceExpression(HandBuiltModel.Node(), Ref(s), New(f.Engine), f.Engine),
            "a field of this" => new ReplaceExpression(HandBuiltModel.Node(), Access(This(f.Rig), f.First), New(f.Engine), f.Engine),
            _ => new ReplaceExpression(HandBuiltModel.Node(), Access(This(f.Rig), f.First), new DefaultExpression(HandBuiltModel.Node(), f.Engine), f.Engine, isTake: true),
        };
        var body = HandBuiltModel.Block(Run(replace));

        Assert.Equal(Origin.Own, new Origins(body, null, ScopeKind.Readonly).Of(replace));
    }

    [Fact]
    public void AReplaceOfAnOrdinaryValueYieldsWhatItsSlotHeld()
    {
        var counter = Bound(Parameter("c", f.Counter, OwnershipKind.Unrestricted));
        var replace = new ReplaceExpression(HandBuiltModel.Node(), Ref(counter), New(f.Counter), f.Counter);
        var origins = new Origins(HandBuiltModel.Block(Run(replace)), null, ScopeKind.Readonly);

        Assert.Equal(origins.Of(replace.Slot), origins.Of(replace));
        Assert.NotEqual(Origin.Own, origins.Of(replace));
    }
}