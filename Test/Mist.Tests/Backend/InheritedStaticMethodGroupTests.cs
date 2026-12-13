using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "1")]
public sealed class InheritedStaticMethodGroupTests
{
    [Theory]
    [InlineData(false, false, "() => global::Probe.Base.Read(5)")]
    [InlineData(true, false, "() => global::Probe.Base<int>.Read(5)")]
    [InlineData(true, true, "() => global::Probe.Base<int>.Read(5)")]
    public void AnUnqualifiedStaticGroupCallsTheInheritedClosing(bool retainsTypeParameter, bool throughMiddle, string expected)
    {
        var slots = new HandBuiltSlots();
        var ancestor = HandBuiltSlots.Generic(HandBuiltModel.Class(retainsTypeParameter ? "Base<,>" : "Base<>"), "N", slots.Int);
        var outer = (ClassType)HandBuiltSlots.Generic(HandBuiltModel.Class("Outer<>"), "M", slots.Int);
        var five = slots.Literal(5);
        if(retainsTypeParameter)
        {
            ancestor.TypeParametersList.Add(new TypeParameter("T", 1, ancestor.Scope, ancestor));
        }

        if(throughMiddle)
        {
            var middle = (ClassType)HandBuiltSlots.Generic(HandBuiltModel.Class("Middle<,>"), "K", slots.Int);
            var forwarded = new TypeParameter("U", 1, middle.Scope, middle);
            middle.TypeParametersList.Add(forwarded);
            middle.BaseType = slots.Closed(ancestor, middle.TypeParametersList[0], forwarded);
            outer.BaseType = slots.Closed(middle, five, slots.Int);
        }
        else
        {
            outer.BaseType = retainsTypeParameter ? slots.Closed(ancestor, five, slots.Int) : slots.Closed(ancestor, five);
        }

        var method = new Method("Read", slots.Int, [], new MemberModifiers { IsStatic = true }) { DeclaringType = ancestor };
        var group = new FunctionReferenceExpression(HandBuiltModel.Node(), null, method, new FunctionType([], slots.Int));
        using var routes = SlotRoutes.Enter([ancestor.TypeParametersList[0], outer.TypeParametersList[0]]);
        using var enclosing = BodyEmitter.Within(outer);

        Assert.Equal(expected, RespelledGroups.BoundLambda(group, captured: null, receiverType: null, unitResult: false));
    }

    [Fact]
    public void AnUnqualifiedStaticGroupUsesTheEmittingClassOutsideAMethod()
    {
        var slots = new HandBuiltSlots();
        var ancestor = HandBuiltSlots.Generic(HandBuiltModel.Class("Base<,>"), "N", slots.Int);
        ancestor.TypeParametersList.Add(new TypeParameter("T", 1, ancestor.Scope, ancestor));
        var outer = HandBuiltModel.Class("Outer", slots.Closed(ancestor, slots.Literal(5), slots.Int));
        var method = new Method("Read", slots.Int, [], new MemberModifiers { IsStatic = true }) { DeclaringType = ancestor };
        var group = new FunctionReferenceExpression(HandBuiltModel.Node(), null, method, new FunctionType([], slots.Int));
        using var routes = SlotRoutes.Enter([ancestor.TypeParametersList[0]]);
        using var holding = FieldReceiver.Holding(outer, "global::Probe.Outer", []);

        Assert.Equal("() => global::Probe.Base<int>.Read(5)",
            RespelledGroups.BoundLambda(group, captured: null, receiverType: null, unitResult: false));
    }
}