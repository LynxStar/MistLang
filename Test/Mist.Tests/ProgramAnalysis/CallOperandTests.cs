using Mist.Generated;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.OwnedSlotFragments;
using Action = Mist.ProgramAnalysis.Rules.OwnershipFlow.Action;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class CallOperandTests
{
    private readonly OwnedSlotFragments f = new();

    [Theory]
    [InlineData(ThisTier.Borrowed, "Borrow")]
    [InlineData(ThisTier.Frozen, "Freeze")]
    [InlineData(ThisTier.ReadonlyRef, "View")]
    [InlineData(ThisTier.Owned, "Move")]
    public void TheReceiverIsTakenAtTheCalleesThisTier(ThisTier tier, string expected)
    {
        var e = Local("e", f.Engine, OwnershipKind.Owned);
        var call = CallOn(Ref(e), f.Method(f.Engine, "M", tier));

        var receiver = Assert.Single(CallOperands.Of(call, new ThisTiers()));

        Assert.Equal(Enum.Parse<Action>(expected), receiver.Action);
        Assert.False(receiver.Copied);
        Assert.False(receiver.ByLocation);
    }

    [Fact]
    public void AnInferredOwnedThisTierConsumesTheReceiver()
    {
        var consume = f.Method(f.Ticket, "Consume", ThisTier.Owned);
        var give = f.Body(f.Ticket, "Give", null, Run(Call(consume)));
        var t = Local("t", f.Ticket);

        Assert.Equal(Action.Move, Assert.Single(CallOperands.Of(CallOn(Ref(t), give), new ThisTiers())).Action);
    }

    [Theory]
    [InlineData(OwnershipKind.Frozen, "Freeze", true)]
    [InlineData(OwnershipKind.Owned, "Move", true)]
    [InlineData(OwnershipKind.Borrowed, "Borrow", false)]
    public void AnOwnedStructPassedByValueIsCopied(OwnershipKind tier, string expected, bool copied)
    {
        var m = Local("m", f.Margin, OwnershipKind.Owned);
        var callee = Static("Use", f.Void, Tiered("x", f.Margin, tier));

        var operand = Assert.Single(CallOperands.Of(Pass(callee, Ref(m)), new ThisTiers()));

        Assert.Equal(Enum.Parse<Action>(expected), operand.Action);
        Assert.Equal(copied, operand.Copied);
    }

    [Fact]
    public void AClassPassedFrozenIsNotCopied()
    {
        var e = Local("e", f.Engine, OwnershipKind.Owned);
        var callee = Static("Use", f.Void, Tiered("x", f.Engine, OwnershipKind.Frozen));

        Assert.False(Assert.Single(CallOperands.Of(Pass(callee, Ref(e)), new ThisTiers())).Copied);
    }

    [Fact]
    public void AnOperandThatIsOnlyReadIsLeftOutAndTheOrderIsReceiverThenArguments()
    {
        var e = Local("e", f.Engine, OwnershipKind.Owned);
        var other = Local("o", f.Engine, OwnershipKind.Owned);
        var member = f.Method(f.Engine, "Mix", ThisTier.Frozen, Tiered("n", f.Int32, OwnershipKind.Unrestricted), Tiered("x", f.Engine, OwnershipKind.Borrowed));
        var access = new MemberAccessExpression(HandBuiltModel.Node(), Ref(e), member.Name, member.ReturnType);
        var call = new InvocationExpression(HandBuiltModel.Node(), access, [HandBuiltModel.Literal(f.Int32, 1L), Ref(other)], f.Void, member, [f.Int32, f.Engine]);

        var operands = CallOperands.Of(call, new ThisTiers());

        Assert.Equal([Action.Freeze, Action.Borrow], operands.Select(operand => operand.Action));
        Assert.Same(call.Arguments[1], operands[1].Operand);
    }

    [Fact]
    public void AnArgumentToDotNetIsAMove()
    {
        var e = Local("e", f.Engine, OwnershipKind.Owned);
        var keep = new Method("Keep", f.Void, [new Parameter("o", f.Engine)], new MemberModifiers { IsStatic = true, IsClrProjected = true });

        Assert.Equal(Action.Move, Assert.Single(CallOperands.Of(Pass(keep, Ref(e)), new ThisTiers())).Action);
    }

    [Fact]
    public void ABareCallOfAnInstanceMemberIsOnThis()
    {
        var member = f.Method(f.Engine, "M", ThisTier.Borrowed);
        var local = new Method("Local", f.Void, [], default) { Body = HandBuiltModel.Block(Run(CallOn(This(f.Engine), f.Rev))) };
        var unreaching = new Method("Pure", f.Void, [], default) { Body = HandBuiltModel.Block() };

        Assert.True(CallOperands.OnThis(Call(member)));
        Assert.True(CallOperands.OnThis(Call(local)));
        Assert.False(CallOperands.OnThis(Call(unreaching)));
        Assert.False(CallOperands.OnThis(Call(Static("S", f.Void))));
    }

    private static Parameter Tiered(string name, IMistType type, OwnershipKind ownership)
    {
        return new Parameter(name, type, new ParameterModifier(false, false, ownership)) { DeclarationNode = DeclarationFragments.At<ParameterNode>(37) };
    }

    private static InvocationExpression Pass(Method method, params Expression[] arguments)
    {
        return new InvocationExpression(
            HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), method), arguments, method.ReturnType, method,
            [.. method.ParametersList.Select(parameter => parameter.Type)]);
    }
}