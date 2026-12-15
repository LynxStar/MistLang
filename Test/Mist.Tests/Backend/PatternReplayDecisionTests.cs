using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "1")]
public sealed class PatternReplayDecisionTests
{
    [Theory]
    [InlineData(false, false, true)]
    [InlineData(false, true, false)]
    [InlineData(true, false, false)]
    public void OnlyASimpleInstanceFieldUpdateCanReplayThePatternField(bool indirect, bool isStatic, bool replays)
    {
        var node = HandBuiltModel.Node();
        var type = HandBuiltModel.OwnedStruct("Gauge");
        var field = new Field("Count", type, OwnershipKind.Unrestricted, new MemberModifiers { IsStatic = isStatic });
        var binding = new LocalReferenceExpression(node, new LocalVariable("g", type));
        Expression receiver = indirect ? new MemberAccessExpression(node, binding, "Nested", type) : binding;
        var target = new MemberAccessExpression(node, receiver, field.Name, type, member: new FieldResult(field, type, []));
        var update = new CompoundAssignmentExpression(node, target, BinaryOperatorKind.Add, binding, type, null, IncrementForm.None);

        Assert.Equal(replays, UnitHoisting.ReplayableCompound(update));
    }
}