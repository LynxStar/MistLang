using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class InheritedSlotLookupTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void LookupRetainsTheUnfilledDefaultOverloadInEitherClosingOrder(bool filledFirst)
    {
        var shape = new QualifiedFixture(withDefault: true);
        shape.Slot.ParametersList.Add(new("value", shape.Slot.ReturnType));
        var parent = shape.Fragment.Class("Parent");
        var filler = DeclarationFragments.Method(parent, "Pick", shape.Integer, shape.Integer);
        shape.Concrete.BaseType = parent;
        if(!filledFirst)
        {
            shape.Concrete.BaseAbstractTypes.Reverse();
        }

        var group = Assert.IsType<MethodGroupResult>(
            TypeMemberLookup.Find(shape.Concrete, LookupRequest.Member("Pick", MemberVisibility.InstanceOnly, null)));

        Assert.Contains(filler, group.Methods);
        Assert.Contains(shape.Slot, group.Methods);
        Assert.Same(shape.OfText, Assert.Single(group.Paths![shape.Slot]));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void LookupKeepsTheInheritedFillerThroughItsClosedBase(bool constrained)
    {
        var shape = new QualifiedFixture(withDefault: true);
        shape.Slot.ParametersList.Add(new("value", shape.Integer));
        var parent = shape.Fragment.Class("Parent");
        var parameter = DeclarationFragments.Parameter(parent, parent.Scope, "U");
        var filler = DeclarationFragments.Method(parent, "Pick", parameter, parameter);
        var closedParent = new ConstructedType(parent, [shape.Integer]);
        var middle = shape.Fragment.Class("Middle");
        middle.BaseType = closedParent;
        middle.BaseAbstractTypes.Add(shape.OfText);
        shape.Concrete.BaseType = middle;
        _ = shape.Concrete.BaseAbstractTypes.Remove(shape.OfText);
        shape.Concrete.BaseAbstractTypes.Add(new ConstructedType(shape.Contract, [shape.Fragment.Built.Type("Boolean")]));
        var constrainedType = new TypeParameter("TValue", 0, shape.Concrete.Scope, shape.Concrete);
        constrainedType.ConstraintsList.Add(new TypeConstraint(shape.Concrete));
        IMistType receiver = constrained ? constrainedType : shape.Concrete;

        var group = Assert.IsType<MethodGroupResult>(TypeMemberLookup.Find(receiver, LookupRequest.Member("Pick", MemberVisibility.InstanceOnly, null)));

        Assert.Same(filler, Assert.Single(group.Methods));
        Assert.Same(closedParent, Assert.Single(Assert.Single(group.Paths!).Value));
    }
}