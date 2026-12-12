using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "1")]
public sealed class OverloadPinningOpenTargetTests
{
    [Theory]
    [InlineData(false, "global::Probe.Pair<Marker, global::Probe.Box<Marker>>")]
    [InlineData(true, null)]
    public void OnlyClosedNestedTargetsSupplyACast(bool openTarget, string? expected)
    {
        var marker = HandBuiltModel.Class("Marker");
        var box = HandBuiltModel.Class("Box<>");
        _ = AddParameter(box, "Item");
        var pair = HandBuiltModel.Class("Pair<,>");
        _ = AddParameter(pair, "First");
        _ = AddParameter(pair, "Second");

        var receiver = HandBuiltModel.Class("Receiver<>");
        var receiverParameter = AddParameter(receiver, "A");
        var closedTarget = new ConstructedType(pair, [marker, new ConstructedType(box, [marker])]);
        var target = openTarget
            ? new ConstructedType(pair, [marker, new ConstructedType(box, [receiverParameter])])
            : closedTarget;

        var caller = HandBuiltModel.Class("Caller<>");
        var callerParameter = AddParameter(caller, "T");
        callerParameter.ConstraintsList.Add(new TypeConstraint(closedTarget));
        var argument = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("value", callerParameter));

        Assert.Equal(expected, OverloadPinning.CastFor(argument, target, overloaded: true));
    }

    private static TypeParameter AddParameter(ClassType owner, string name)
    {
        var parameter = new TypeParameter(name, owner.TypeParametersList.Count, owner.Scope, owner);
        owner.TypeParametersList.Add(parameter);
        return parameter;
    }
}