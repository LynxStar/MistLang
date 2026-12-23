using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class YieldedReadsTests
{
    private readonly LifetimeFragments f = new();

    private readonly ClassType owner = HandBuiltModel.Class("C");

    private readonly Field held;

    public YieldedReadsTests()
    {
        held = new Field("held", f.Shared, OwnershipKind.Unrestricted, default) { DeclaringType = owner };
    }

    [Theory]
    [InlineData("makes", true)]
    [InlineData("calls", true)]
    [InlineData("makes-or-stores", true)]
    [InlineData("stored", false)]
    [InlineData("filled", false)]
    [InlineData("auto", false)]
    [InlineData("forwards-auto", false)]
    [InlineData("forwards-itself", false)]
    [InlineData("no-getter", false)]
    public void AGetterYieldsUnlessItsHolderKeepsWhatItReturns(string body, bool yields)
    {
        var property = Declared(Getter(body));

        Assert.Equal(yields, YieldedReads.Yields(Read(property)));
        Assert.Equal(yields, YieldedReads.Yields(new PropertyReferenceExpression(HandBuiltModel.Node(), property)));
    }

    [Fact]
    public void TwoGettersThatReadEachOtherAreSettled()
    {
        var bodies = new[] { new PropertyAccessor(), new PropertyAccessor() };
        var (first, second) = (Declared(bodies[0]), Declared(bodies[1]));
        (bodies[0].ExpressionBody, bodies[1].ExpressionBody) = (Read(second), Read(first));

        Assert.False(YieldedReads.Yields(Read(first)));
    }

    [Theory]
    [InlineData("ref")]
    [InlineData("clr")]
    [InlineData("intrinsic")]
    public void AGetterThatLendsOrHasNoMistBodyYieldsNothing(string modifier)
    {
        var modifiers = new MemberModifiers { IsRef = modifier == "ref", IsClrProjected = modifier == "clr", IsIntrinsic = modifier == "intrinsic" };

        Assert.False(YieldedReads.Yields(Read(Declared(Getter("makes"), modifiers))));
    }

    [Fact]
    public void AnAbstractGetterYieldsBecauseItsAnswerIsUnknown()
    {
        var declaring = new AbstractType("I", "P", new Scope(null), null, null);
        var property = new Property("R", f.Shared, default) { DeclaringType = declaring, Getter = Getter("auto") };

        Assert.True(YieldedReads.Yields(Read(property)));
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void AnOperatorYieldsUnlessItIsIntrinsic(bool intrinsic, bool yields)
    {
        var plus = new Operator(OperatorKind.Plus, f.Shared, [new Parameter("a", owner), new Parameter("b", owner)], new MemberModifiers { IsStatic = true, IsIntrinsic = intrinsic });
        var operand = Ref(f.Local("v", owner));

        Assert.Equal(yields, YieldedReads.Yields(new BinaryExpression(HandBuiltModel.Node(), operand, BinaryOperatorKind.Add, operand, f.Shared) { Operator = plus }));
    }

    [Theory]
    [InlineData("makes", true)]
    [InlineData("auto", false)]
    public void ADiscardedRelevantReadEndsAtItsStatementUnderAnyCast(string body, bool ends)
    {
        var lifetime = ends ? DiscardedLifetime.Statement : DiscardedLifetime.None;
        var read = Read(Declared(Getter(body)));
        var hidden = new CastExpression(HandBuiltModel.Node(), read, f.Model.Type("Object"), [], f.Model.Type("Object"));

        Assert.Equal(lifetime, EndedValues.Discard(read));
        Assert.Equal(lifetime, EndedValues.Discard(hidden));
    }

    [Fact]
    public void ADiscardedTaskReadIsAwaitedAtItsScopesEndUnderAnyCast()
    {
        var made = new PropertyAccessor { ExpressionBody = Fresh(f.Task) };
        var read = Read(new Property("W", f.Task, default) { DeclaringType = owner, Getter = made });
        var hidden = new CastExpression(HandBuiltModel.Node(), read, f.Model.Type("Object"), [], f.Model.Type("Object"));

        Assert.Equal([read], EndedValues.AwaitedAtExit(read));
        Assert.Equal([read], EndedValues.AwaitedAtExit(hidden));
        Assert.Empty(EndedValues.AwaitedAtExit(Ref(f.Local("t", f.Task))));
    }

    private Property Declared(PropertyAccessor? getter, MemberModifiers modifiers = default)
    {
        return new Property("R", f.Shared, modifiers) { DeclaringType = owner, Getter = getter };
    }

    private MemberAccessExpression Read(Property property)
    {
        return new MemberAccessExpression(HandBuiltModel.Node(), Ref(f.Local("c", owner)), property.Name, property.Type, member: new PropertyResult(property, owner, []));
    }

    private PropertyAccessor? Getter(string body)
    {
        var forwarding = new PropertyAccessor();
        switch(body)
        {
            case "no-getter":
                return null;
            case "auto":
                return new PropertyAccessor { IsAuto = true };
            case "stored":
                return new PropertyAccessor { ExpressionBody = Ref(held) };
            case "filled":
                return new PropertyAccessor { ExpressionBody = Store(held, Fresh(f.Shared)) };
            case "calls":
                return new PropertyAccessor { ExpressionBody = f.Call(new Method("Mk", f.Shared, [], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink }) };
            case "makes-or-stores":
                return new PropertyAccessor { Body = HandBuiltModel.Block(f.If(HandBuiltModel.Block(Return(Fresh(f.Shared)))), Return(Ref(held))) };
            case "forwards-auto":
                return new PropertyAccessor { ExpressionBody = Read(Declared(Getter("auto"))) };
            case "forwards-itself":
                forwarding.ExpressionBody = Read(Declared(forwarding));
                return forwarding;
            default:
                return new PropertyAccessor { Body = HandBuiltModel.Block(Return(Fresh(f.Shared))) };
        }
    }
}