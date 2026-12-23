using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "1")]
public sealed class InheritedStaticMethodGroupTests
{
    [Theory]
    [InlineData(false, false, "() => Probe.Base.Read(5)")]
    [InlineData(true, false, "() => Probe.Base<int>.Read(5)")]
    [InlineData(true, true, "() => Probe.Base<int>.Read(5)")]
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

    [Theory]
    [InlineData(true, false, "() => Read(__closing_T)")]
    [InlineData(true, true, "() => Lone.Read(MistClosing<int>.Plain)")]
    [InlineData(false, false, "() => Lone.Read(__closing_T)")]
    public void AStaticGroupOfAStructSplitByLengthCallsTheAbsorbingStructsCopy(bool onlyForLengths, bool qualified, string expected)
    {
        var slots = new HandBuiltSlots();
        var ancestor = HandBuiltModel.Struct("Box<>");
        var parameter = new TypeParameter("T", 0, ancestor.Scope, ancestor);
        ancestor.TypeParametersList.Add(parameter);
        var absorbing = HandBuiltModel.Struct("Lone");
        absorbing.BaseType = slots.Closed(ancestor, slots.Int);
        var method = new Method("Read", slots.Int, [], new MemberModifiers { IsStatic = true }) { DeclaringType = ancestor };
        var receiver = qualified ? new TypeReferenceExpression(HandBuiltModel.Node(), absorbing) : null;
        var group = new FunctionReferenceExpression(HandBuiltModel.Node(), receiver, method, new FunctionType([], slots.Int));
        using var routes = SlotRoutes.Enter([]);
        using var witnesses = ClosingWitnesses.Enter([parameter], sizedParameters: [parameter], plainParameters: onlyForLengths ? [parameter] : []);
        using var holding = FieldReceiver.Holding(absorbing, "Probe.Lone", []);
        using var inherited = TypeEmitter.Substituting([(ConstructedType)absorbing.BaseType]);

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
        using var holding = FieldReceiver.Holding(outer, "Probe.Outer", []);

        Assert.Equal("() => Probe.Base<int>.Read(5)",
            RespelledGroups.BoundLambda(group, captured: null, receiverType: null, unitResult: false));
    }

    [Theory]
    [InlineData(false, "() => Probe.Derived<U>.Read(__construct_U_0)")]
    [InlineData(true, "() => Probe.Derived<U>.Read((() => new U()))")]
    public void AnUnqualifiedStaticGroupThatBuildsTCallsTheDerivedStructsCopy(bool inStaticStorage, string expected)
    {
        var slots = new HandBuiltSlots();
        var ancestor = Constructed("Base<>", "T");
        var derived = Constructed("Derived<>", "U");
        derived.BaseType = slots.Closed(ancestor, derived.TypeParametersList[0]);
        var method = new Method("Read", slots.Int, [], new MemberModifiers { IsStatic = true }) { DeclaringType = ancestor };
        var group = new FunctionReferenceExpression(HandBuiltModel.Node(), null, method, new FunctionType([], slots.Int));
        using var routes = SlotRoutes.Enter([]);
        using var holding = FieldReceiver.Holding(derived, "Probe.Derived<U>", []);
        using var storage = inStaticStorage ? ConstructorWitnesses.NativeScope() : null;
        using var inherited = TypeEmitter.Substituting([(ConstructedType)derived.BaseType]);

        Assert.Equal(expected, RespelledGroups.BoundLambda(group, captured: null, receiverType: null, unitResult: false));
    }

    private static StructType Constructed(string name, string parameter)
    {
        var type = HandBuiltModel.Struct(name);
        type.TypeParametersList.Add(new TypeParameter(parameter, 0, type.Scope, type));
        type.TypeParametersList[0].ConstraintsList.Add(new ConstructorConstraint([]));
        return type;
    }
}