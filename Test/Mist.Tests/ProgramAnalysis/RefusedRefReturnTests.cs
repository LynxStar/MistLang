using Mist.ProgramAnalysis;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.OwnedSlotFragments;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class RefusedRefReturnTests
{
    private readonly OwnedSlotFragments f = new();

    [Fact]
    public void ARefusedRefReturnOfAnOwnedValueGivesItsCallersNeitherAnAliasNorAnOwnedValue()
    {
        var slot = RefReturning("Slot", f.Engine, f.First);

        Assert.True(DeclarationTiers.RefusesRefReturn(slot));
        Assert.False(DeclarationTiers.GivesOwned(slot));
        Assert.Empty(RefAliases.Of(CallOn(This(f.Rig), slot), root: null));
    }

    [Fact]
    public void ARefReturnOfACopyableValueStillAliasesItsLocation()
    {
        var rpm = RefReturning("Rpm", f.Int32, Hold(f.Rig, "Count", f.Int32));

        Assert.False(DeclarationTiers.RefusesRefReturn(rpm));
        _ = Assert.Single(RefAliases.Of(CallOn(This(f.Rig), rpm), root: null));
    }

    private Method RefReturning(string name, IMistType type, Field field)
    {
        var method = new Method(name, type, [], DeclarationFragments.Public with { IsRef = true })
        {
            DeclaringType = f.Rig,
            DeclarationNode = HandBuiltModel.Node(37),
            Body = HandBuiltModel.Block(new ReturnStatement(Access(This(f.Rig), field), null, isRef: true)),
        };
        f.Rig.MethodsList.Add(method);
        return method;
    }
}