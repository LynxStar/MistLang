using Mist.ProgramModel.Construction.Binding;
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
    [InlineData("String", "Int32", false)]
    [InlineData("String", "String", true)]
    [InlineData("Int64", "Int32", true)]
    [InlineData("Int64", "Int64", false)]
    public void OverloadResolutionUsesTheParameterTypesOfEachClosing(string otherType, string argumentType, bool reversed)
    {
        var shape = new QualifiedFixture(withDefault: true);
        shape.Slot.ParametersList.Add(new("value", shape.Slot.ReturnType));
        var other = otherType == "String" ? shape.Text : shape.Fragment.Built.Type(otherType);
        var otherClosing = shape.Interner.GetOrCreateConstructedType(shape.Contract, [other]);
        shape.Concrete.BaseAbstractTypes[1] = otherClosing;
        if(reversed)
        {
            shape.Concrete.BaseAbstractTypes.Reverse();
        }

        var receiver = new TypeParameter("TValue", 0, shape.Concrete.Scope, shape.Concrete);
        receiver.ConstraintsList.Add(new TypeConstraint(shape.Concrete));
        var group = Assert.IsType<MethodGroupResult>(
            TypeMemberLookup.Find(receiver, LookupRequest.Member("Pick", MemberVisibility.InstanceOnly, null)));
        var type = argumentType == "Int32" ? shape.Integer : other;
        var choice = OverloadResolution.Select(group.Methods, [HandBuiltModel.Literal(type)], null, null, shape.Interner, paths: group.Paths);

        Assert.Same(shape.Slot, choice.Selected?.DefaultDeclaration);
        Assert.Equal(type == shape.Integer ? shape.OfInt : otherClosing, choice.Selected?.DefaultClosing);
        Assert.Same(type, choice.Substitution.Apply(shape.Slot.ReturnType, shape.Interner));
    }

    [Fact]
    public void OverloadResolutionRetainsOnlyTheTiedApplicableClosings()
    {
        var shape = new QualifiedFixture(withDefault: true);
        shape.Slot.ParametersList.Add(new("value", shape.Slot.ReturnType));
        var signed = shape.Interner.GetOrCreateConstructedType(shape.Contract, [shape.Fragment.Built.Type("Int16")]);
        var unsigned = shape.Interner.GetOrCreateConstructedType(shape.Contract, [shape.Fragment.Built.Type("UInt16")]);
        shape.Concrete.BaseAbstractTypes[0] = signed;
        shape.Concrete.BaseAbstractTypes.Add(unsigned);
        var group = Assert.IsType<MethodGroupResult>(
            TypeMemberLookup.Find(shape.Concrete, LookupRequest.Member("Pick", MemberVisibility.InstanceOnly, null)));
        var value = HandBuiltModel.Literal(shape.Fragment.Built.Type("Byte"));
        var choice = OverloadResolution.Select(group.Methods, [value], null, null, shape.Interner, paths: group.Paths);

        Assert.Null(choice.Selected);
        Assert.Equal([signed, unsigned], DefaultOverloads.TiedClosings(choice.Ambiguous));
    }

    [Fact]
    public void OverloadResolutionRetainsEveryClosingThatSharesATiedSignature()
    {
        var shape = new QualifiedFixture(withDefault: true);
        shape.Slot.ParametersList.Add(new("value", shape.Fragment.Built.Type("Int16")));
        var other = shape.Fragment.Abstract("IH");
        var unsigned = QualifiedFixture.Default(other, "Pick", shape.Integer);
        unsigned.ParametersList.Add(new("value", shape.Fragment.Built.Type("UInt16")));
        shape.Concrete.BaseAbstractTypes.Add(other);
        var group = Assert.IsType<MethodGroupResult>(
            TypeMemberLookup.Find(shape.Concrete, LookupRequest.Member("Pick", MemberVisibility.InstanceOnly, null)));
        var value = HandBuiltModel.Literal(shape.Fragment.Built.Type("Byte"));

        var choice = OverloadResolution.Select(group.Methods, [value], null, null, shape.Interner, paths: group.Paths);

        Assert.Null(choice.Selected);
        Assert.Equal([shape.OfInt, shape.OfText, other], DefaultOverloads.TiedClosings(choice.Ambiguous));
    }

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