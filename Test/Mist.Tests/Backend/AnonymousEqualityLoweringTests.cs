using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;

namespace Mist.Tests.Backend;

[Trait("Tier", "1")]
public sealed class AnonymousEqualityLoweringTests
{
    private readonly ClassType named = new("Item", "Probe", null, null, null);

    [Fact]
    public void BothEqualityOperatorsSelectStructuralLoweringForAnonymousValues()
    {
        var anonymous = new AnonymousType(["Value"], [named]);

        Assert.True(AnonymousEquality.Applies(BinaryOperatorKind.Equal, anonymous, anonymous));
        Assert.True(AnonymousEquality.Applies(BinaryOperatorKind.NotEqual, anonymous, anonymous));
    }

    [Fact]
    public void AnAlreadyBoundEqualityWithOneAnonymousOperandSelectsStructuralLoweringInEitherOrder()
    {
        var anonymous = new AnonymousType(["Value"], [named]);
        var boxed = UnknownType.Instance;

        Assert.True(AnonymousEquality.Applies(BinaryOperatorKind.Equal, anonymous, boxed));
        Assert.True(AnonymousEquality.Applies(BinaryOperatorKind.Equal, boxed, anonymous));
        Assert.True(AnonymousEquality.Applies(BinaryOperatorKind.NotEqual, anonymous, boxed));
        Assert.True(AnonymousEquality.Applies(BinaryOperatorKind.NotEqual, boxed, anonymous));
    }

    [Fact]
    public void NamedReferenceEqualityDoesNotSelectAnonymousLowering()
    {
        Assert.False(AnonymousEquality.Applies(BinaryOperatorKind.Equal, named, named));
        Assert.False(AnonymousEquality.Applies(BinaryOperatorKind.NotEqual, named, named));
    }

    [Fact]
    public void OtherOperatorsDoNotSelectAnonymousLowering()
    {
        var anonymous = new AnonymousType(["Value"], [named]);

        Assert.False(AnonymousEquality.Applies(BinaryOperatorKind.Add, anonymous, anonymous));
        Assert.False(AnonymousEquality.Applies(BinaryOperatorKind.LessThan, anonymous, anonymous));
    }

    [Fact]
    public void EqualityCallsStructuralEqualsWithEachOperandExactlyOnceInOrder()
    {
        Assert.Equal("object.Equals(MakeLeft(), MakeRight())",
            AnonymousEquality.Call(BinaryOperatorKind.Equal, "MakeLeft()", "MakeRight()"));
    }

    [Fact]
    public void InequalityNegatesStructuralEqualsWithEachOperandExactlyOnceInOrder()
    {
        Assert.Equal("!object.Equals(MakeLeft(), MakeRight())",
            AnonymousEquality.Call(BinaryOperatorKind.NotEqual, "MakeLeft()", "MakeRight()"));
    }
}