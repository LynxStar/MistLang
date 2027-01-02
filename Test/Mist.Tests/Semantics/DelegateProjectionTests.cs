using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Tests.Semantics;

public sealed class DelegateProjectionTests
{
    [Theory]
    [Trait("Tier", "1")]
    [InlineData("System", "MulticastDelegate", true)]
    [InlineData("Other", "MulticastDelegate", false)]
    [InlineData("System", "Delegate", false)]
    public void OnlyExactAncestrySelectsTheFirstInvokeOnTheDefinition(string space, string name, bool accepted)
    {
        var parent = Type("Middle");
        parent.BaseType = Type(name, space);
        var owner = Type("Callback");
        owner.BaseType = parent;
        var first = new Method("Invoke", owner, [], default);
        owner.MethodsList.Add(new Method("invoke", parent, [], default));
        owner.MethodsList.Add(first);
        owner.MethodsList.Add(new Method("Invoke", parent, [], default));

        Assert.Same(accepted ? first : null, DelegateShape.InvokeOf(owner));
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("A,B", "A", true)]
    [InlineData("A", "A", false)]
    [InlineData("B,A", "A", false)]
    [InlineData("Other.A,B", "A", false)]
    [InlineData("A,B", "Other.A", false)]
    public void ShapeUsesOrderedQualifiedNames(string inputs, string result, bool same)
    {
        var left = new FunctionType([Type("A"), Type("B")], Type("A"));
        var right = new FunctionType(inputs.Split(',').Select(slot).ToArray(), slot(result));

        Assert.Equal(same, DelegateShape.SameShape(left, right));

        static IMistType slot(string name)
        {
            return name == "Other.A" ? Type("A", "Other") : Type(name);
        }
    }

    [Fact]
    [Trait("Tier", "1")]
    public void AConstructedBaseIsNotUnwrappedDuringTheWalk()
    {
        var parent = Type("Middle");
        parent.BaseType = Type("MulticastDelegate", "System");
        var owner = Type("Callback");
        owner.BaseType = new ConstructedType(parent, [Type("Argument")]);
        owner.MethodsList.Add(new Method("Invoke", owner, [], default));

        Assert.Null(DelegateShape.InvokeOf(owner));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void InheritedInvokeCannotSupplyAMissingSignature()
    {
        var parent = Type("Middle");
        parent.BaseType = Type("MulticastDelegate", "System");
        parent.MethodsList.Add(new Method("Invoke", parent, [], new MemberModifiers { IsRef = true }));
        var owner = Type("Callback");
        owner.BaseType = parent;

        Assert.Null(DelegateShape.Of(owner));
        Assert.False(DelegateShape.UsesReferences(owner));
        Assert.Same(owner, DelegateShape.Projected(owner, new TypeInterner()));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void ExistingFunctionsKeepTheirIdentity()
    {
        var function = new FunctionType([], Type("Result"), isPure: true);

        Assert.Same(function, DelegateShape.Of(function));
        Assert.Same(function, DelegateShape.Projected(function, new TypeInterner()));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void ProjectionInternsTheClosedSignatureWithItsOriginalReceiver()
    {
        var owner = Type("Callback");
        owner.BaseType = Type("MulticastDelegate", "System");
        var t = new TypeParameter("T", 0, owner.Scope, owner);
        var u = new TypeParameter("U", 1, owner.Scope, owner);
        owner.TypeParametersList.AddRange([t, u]);
        var invoke = new Method("Invoke", t, [new Parameter("first", u), new Parameter("second", t)],
            new MemberModifiers { IsRef = true });
        owner.MethodsList.Add(invoke);
        var a = Type("A");
        var b = Type("B");
        var receiver = new ConstructedType(owner, [a, b]);
        var interner = new TypeInterner();

        var shape = Assert.IsType<FunctionType>(DelegateShape.Of(receiver));
        Assert.Same(invoke, DelegateShape.InvokeOf(receiver));
        Assert.Same(b, shape.ParameterTypes[0]);
        Assert.Same(a, shape.ParameterTypes[1]);
        Assert.Same(a, shape.ReturnType);
        Assert.Null(shape.ClrDelegateType);
        Assert.True(DelegateShape.UsesReferences(receiver));
        Assert.True(DelegateShape.SameShape(shape, new FunctionType([b, a], a)));
        var projected = Assert.IsType<FunctionType>(DelegateShape.Projected(receiver, interner));
        Assert.Same(receiver, projected.ClrDelegateType);
        Assert.Same(interner.GetOrCreateFunctionType([b, a], a, clrDelegateType: receiver), projected);
    }

    private static ClassType Type(string name, string space = "Probe")
    {
        return new ClassType(name, space, null, null, null);
    }
}