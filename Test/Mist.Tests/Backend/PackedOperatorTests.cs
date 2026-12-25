using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "1")]
public sealed class PackedOperatorTests
{
    [Fact]
    public void AnOperatorWithAnotherOperandTypeDoesNotReplaceAutomaticEquality()
    {
        var owner = HandBuiltModel.Struct("Packed");
        var other = HandBuiltModel.Struct("Other");
        owner.OperatorsList.Add(new Operator(OperatorKind.EqualEqual, other,
            [new Parameter("left", owner), new Parameter("right", other)], default));
        Assert.False(PackedEmitter.HasSameTypeOperator(owner, OperatorKind.EqualEqual));

        owner.OperatorsList.Add(new Operator(OperatorKind.EqualEqual, other,
            [new Parameter("left", owner), new Parameter("right", owner)], default));
        Assert.True(PackedEmitter.HasSameTypeOperator(owner, OperatorKind.EqualEqual));
    }
}