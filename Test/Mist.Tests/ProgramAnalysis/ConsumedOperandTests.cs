using Mist.ProgramAnalysis;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.OwnedSlotFragments;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class ConsumedOperandTests
{
    private readonly OwnedSlotFragments f = new();

    [Fact]
    public void ACloneNewtypeConversionThatCopiesAnOwnedValueTakesItsOperand()
    {
        var pass = Class("Pass", new MemberModifiers { Discipline = SubstructuralDiscipline.Linear });
        var copy = new CastOperator(pass, new Parameter("value", f.Ticket), isImplicit: false, default) { DeclaringType = pass, CopiesClone = true };
        var operand = Ref(Local("t", f.Ticket));

        var pair = Assert.Single(CallArguments.Of(Cast(copy, operand, pass), f.Clones())!);

        Assert.True(pair.Converted);
        Assert.Equal(OwnershipKind.Owned, pair.Taken.Ownership);
        Assert.Same(operand, pair.Argument);
    }

    [Theory]
    [InlineData("a copyable operand")]
    [InlineData("a conversion through Clone")]
    public void AConversionThatCopiesNothingOwnedOrClonesTakesNothing(string shape)
    {
        var target = Class("Copy", new MemberModifiers { IsOwned = true });
        var clone = f.Method(f.Engine, "Clone", null);
        var conversion = shape == "a copyable operand"
            ? new CastOperator(target, new Parameter("value", f.Int32), isImplicit: false, default) { DeclaringType = target, CopiesClone = true }
            : new CastOperator(target, new Parameter("value", f.Engine), isImplicit: false, default) { DeclaringType = target, CopiesClone = true, ClonesThrough = clone };
        Expression operand = shape == "a copyable operand" ? HandBuiltModel.Literal(f.Int32, 1L) : Ref(Local("e", f.Engine, OwnershipKind.Owned));

        var pair = Assert.Single(CallArguments.Of(Cast(conversion, operand, target), f.Clones())!);

        Assert.False(pair.Converted);
        Assert.NotEqual(OwnershipKind.Owned, pair.Taken.Ownership);
    }

    [Theory]
    [InlineData("owned this", true)]
    [InlineData("own Drop of an owned value", true)]
    [InlineData("borrowed this", false)]
    public void AReceiverIsConsumedByAnOwnedThisOrByItsOwnDrop(string callee, bool consumed)
    {
        var method = callee switch
        {
            "owned this" => f.Method(f.Engine, "Burn", ThisTier.Owned),
            "own Drop of an owned value" => f.Method(f.Engine, "Drop", null),
            _ => f.Rev,
        };
        var receiver = Access(This(f.Rig), f.First);

        var found = Consumers.Receiver(CallOn(receiver, method), new ThisTiers(), f.Clones());

        Assert.Equal(consumed, ReferenceEquals(found, receiver));
    }

    private static CastExpression Cast(CastOperator conversion, Expression operand, IMistType target)
    {
        return new CastExpression(HandBuiltModel.Node(), operand, target, [new ConversionFunction(conversion, conversion.SourceParameter.Type, target)], target);
    }
}