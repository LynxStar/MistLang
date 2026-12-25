using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "1")]
public sealed class HiddenClassBoundDecisionTests
{
    [Fact]
    public void ClassBoundReturnsTheClosedDeclaringTypeOfTheSelectedBaseOverload()
    {
        var model = new HandBuiltModel();
        var integer = model.Type("Int32");
        var longInteger = model.Type("Int64");
        var ancestor = HandBuiltModel.Class("Base<>");
        ancestor.TypeParametersList.Add(new TypeParameter("T", 0, ancestor.Scope, ancestor));
        var derived = HandBuiltModel.Class("Derived<>");
        var derivedParameter = new TypeParameter("T", 0, derived.Scope, derived);
        derived.TypeParametersList.Add(derivedParameter);
        derived.BaseType = new ConstructedType(ancestor, [derivedParameter]);
        var receiver = new TypeParameter("TReceiver", 0, derived.Scope, derived);
        receiver.ConstraintsList.Add(new TypeConstraint(new ConstructedType(derived, [integer])));
        var modifiers = new MemberModifiers { Accessibility = Accessibility.Public };
        var selected = new Method("Read", integer, [new Parameter("value", integer)], modifiers) { DeclaringType = ancestor };
        ancestor.MethodsList.Add(selected);
        derived.MethodsList.Add(new Method("Read", integer, [new Parameter("value", longInteger)], modifiers) { DeclaringType = derived });

        var cast = Assert.IsType<ConstructedType>(HiddenBaseCall.ReceiverType(receiver, selected));

        Assert.Same(ancestor, cast.Definition);
        Assert.Same(integer, Assert.Single(cast.TypeArguments));
    }

    [Theory]
    [InlineData("overload", true)]
    [InlineData("arity", false)]
    [InlineData("none", false)]
    public void AnAbstractReceiverIsReadAsTheParentWhoseSlotItsOwnOverloadHides(string own, bool casts)
    {
        var fragment = new DeclarationFragments();
        var (integer, wide) = (fragment.Built.Type("Int32"), fragment.Built.Type("Int64"));
        var parent = fragment.Abstract("IParent");
        var selected = DeclarationFragments.Method(parent, "Add", integer, integer);
        var child = fragment.Abstract("IChild");
        child.BaseAbstractTypes.Add(parent);
        if(own != "none")
        {
            _ = DeclarationFragments.Method(child, "Add", integer, own == "arity" ? [wide, wide] : [wide]);
        }

        Assert.Same(casts ? parent : null, HiddenBaseCall.ReceiverType(child, selected));
        Assert.Null(HiddenBaseCall.ReceiverType(parent, selected));
    }

    [Theory]
    [InlineData(0, 2, true)]
    [InlineData(0, 1, true)]
    [InlineData(1, 3, true)]
    [InlineData(1, 0, false)]
    public void AParentsParamsSlotIsHiddenByAnOverloadOfAnyCountItExpandsTo(int before, int own, bool casts)
    {
        var fragment = new DeclarationFragments();
        var (integer, wide) = (fragment.Built.Type("Int32"), fragment.Built.Type("Int64"));
        var parent = fragment.Abstract("IParent");
        var selected = DeclarationFragments.Method(parent, "Add", integer, [.. Enumerable.Repeat(integer, before)]);
        selected.ParametersList.Add(new Parameter("rest", SizedSequenceTypes.ArrayOf(integer, null)) { IsFlattened = true });
        var child = fragment.Abstract("IChild");
        child.BaseAbstractTypes.Add(parent);
        _ = DeclarationFragments.Method(child, "Add", integer, [.. Enumerable.Repeat(wide, own)]);

        Assert.Same(casts ? parent : null, HiddenBaseCall.ReceiverType(child, selected));
    }

    [Fact]
    public void ATypeParameterAnAbstractBoundsKeepsItsReceiverSoAStructIsNotBoxed()
    {
        var fragment = new DeclarationFragments();
        var (integer, wide) = (fragment.Built.Type("Int32"), fragment.Built.Type("Int64"));
        var parent = fragment.Abstract("IParent");
        var selected = DeclarationFragments.Method(parent, "Add", integer, integer);
        var child = fragment.Abstract("IChild");
        child.BaseAbstractTypes.Add(parent);
        _ = DeclarationFragments.Method(child, "Add", integer, wide);
        var receiver = new TypeParameter("T", 0, child.Scope, child);
        receiver.ConstraintsList.Add(new TypeConstraint(child));

        Assert.Null(HiddenBaseCall.ReceiverType(receiver, selected));
    }
}