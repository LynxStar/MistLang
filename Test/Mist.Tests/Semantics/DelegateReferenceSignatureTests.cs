using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Tests.Semantics;

[Trait("Tier", "1")]
public sealed class DelegateReferenceSignatureTests
{
    [Fact]
    public void AReferenceReturnMakesTheInvokeSignatureByReference()
    {
        var integer = new ClassType("Int32", "Standard", null, null, null);
        var invoke = new Method("Invoke", integer, [new Parameter("value", integer)],
            new MemberModifiers { IsClrProjected = true, IsRef = true });
        var callable = NamedDelegate(invoke);

        Assert.True(DelegateShape.UsesReferences(callable));
    }

    [Theory]
    [InlineData(ByRefDirection.Ref, 0)]
    [InlineData(ByRefDirection.Ref, 1)]
    [InlineData(ByRefDirection.In, 1)]
    [InlineData(ByRefDirection.Out, 1)]
    public void AnyReferenceParameterMakesTheInvokeSignatureByReference(ByRefDirection direction, int position)
    {
        var integer = new ClassType("Int32", "Standard", null, null, null);
        var modifier = new ParameterModifier(direction == ByRefDirection.In, true, OwnershipKind.Unrestricted, direction);
        var invoke = new Method("Invoke", integer,
            [new Parameter("first", integer, position == 0 ? modifier : default),
                new Parameter("second", integer, position == 1 ? modifier : default)],
            new MemberModifiers { IsClrProjected = true });
        var callable = NamedDelegate(invoke);

        Assert.True(DelegateShape.UsesReferences(callable));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AValueInvokeSignatureDoesNotUseReferencesEvenWithAnotherReferenceMember(bool hasOtherMember)
    {
        var integer = new ClassType("Int32", "Standard", null, null, null);
        var invoke = new Method("Invoke", integer, [new Parameter("value", integer)],
            new MemberModifiers { IsClrProjected = true });
        var callable = NamedDelegate(invoke);
        if(hasOtherMember)
        {
            var modifier = new ParameterModifier(false, true, OwnershipKind.Unrestricted, ByRefDirection.Ref);
            callable.MethodsList.Insert(0, new Method("Other", integer, [new Parameter("value", integer, modifier)],
                new MemberModifiers { IsClrProjected = true, IsRef = true }));
        }

        Assert.False(DelegateShape.UsesReferences(callable));
    }

    private static ClassType NamedDelegate(Method invoke)
    {
        var callable = new ClassType("Callback", "Probe", null, null, null)
        {
            BaseType = new ClassType("MulticastDelegate", "System", null, null, null),
        };
        callable.MethodsList.Add(invoke);
        return callable;
    }
}