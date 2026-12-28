using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.ProgramAnalysis;

/// <summary>
/// A temporary a selection hands to a member as its receiver ends with the full expression
/// (ownership-v3 Glossary, Place), and a place the selection may name stays with its owner.
/// </summary>
public sealed class SelectedReceiverTests
{
    private readonly LifetimeFragments f = new();
    private readonly ResultModel shapes = new();

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("switch")]
    [InlineData("coalesce")]
    public void ASelectedReceiverHoldsItsFreshLeafAndLeavesAPlaceToItsOwner(string shape)
    {
        var made = f.New(1);
        var call = f.CallOn(f.Selected(shape, made, Ref(f.Local("kept", f.Token, OwnershipKind.Owned))), conditional: false);

        Assert.Same(made, Assert.Single(LentValues.HeldReceiver(new FlowGraphs(), call)));
        Assert.Same(made, Assert.Single(LentValues.HeldReceivers(new FlowGraphs(), Run(call))));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(true)]
    [InlineData(false)]
    public void AResultHandsThePropagatedValueToTheHoldOfItsReceiver(bool selected)
    {
        var carrier = f.Call(GetsResult(f.Token));
        var propagated = shapes.Propagate(carrier, null);
        var call = f.CallOn(selected ? f.Selected("switch", f.New(1), propagated) : propagated, conditional: false);

        var held = LentValues.Once(new FlowGraphs(), Run(call));
        var handed = Assert.Single(LocalLifetimes.Plan(new FlowGraphs(), HandBuiltModel.Block([Run(call)])).MarksAfter(propagated));

        Assert.Contains(propagated, held);
        Assert.Contains(carrier, held);
        Assert.Same(carrier, handed.Owner);
        Assert.False(handed.Owned);
    }

    [Fact]
    [Trait("Tier", "1")]
    public void AValuePropagatedOutOfAPlaceStaysWithThePlacesOwner()
    {
        var place = Ref(f.Local("result", shapes.Result(f.Token, f.Int32), OwnershipKind.Owned));

        Assert.Empty(LentValues.HeldReceiver(new FlowGraphs(), f.CallOn(shapes.Propagate(place, null), conditional: false)));
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData(true)]
    [InlineData(false)]
    public void AReceiverHoldsAnArmsBindingOnlyWhereTheArmOwnsIt(bool fresh)
    {
        var (choice, yielded, _) = Yielding(f.Token, fresh ? f.New(1) : Ref(f.Local("kept", f.Token, OwnershipKind.Owned)));

        Assert.Equal(fresh, LentValues.HeldReceiver(new FlowGraphs(), f.CallOn(choice, conditional: false)).Contains(yielded));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public void ASwitchTakesThePropagatedValueItHoldsFromTheResult(bool freshResult, bool binds)
    {
        var get = f.Call(GetsResult(f.Token));
        var result = f.Local("result", get.Type, OwnershipKind.Owned);
        Expression carrier = freshResult ? get : Ref(result);
        var propagated = shapes.Propagate(carrier, null);
        var (choice, _, _) = binds ? Yielding(f.Token, propagated) : (Discarding(propagated, f.New(1)), null!, null!);
        var call = Run(f.CallOn(choice, conditional: false));

        var plan = LocalLifetimes.Plan(new FlowGraphs(), HandBuiltModel.Block(freshResult ? [call] : [Declare(result, get), call]));

        Assert.Equal(freshResult ? [carrier] : [], plan.MarksAfter(propagated).Where(mark => !mark.Owned).Select(mark => mark.Owner));
        Assert.Equal(LifetimeRelease.None, plan.ReleaseOf(result));
        Assert.True(plan.HoldsScrutinee(choice));
        Assert.Same(binds ? propagated : null, plan.Taken(choice.Arms[0])?.Holder);
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("argument", true)]
    [InlineData("argument", false)]
    [InlineData("receiver", true)]
    [InlineData("receiver", false)]
    public void AFieldOfAnArmsBindingHandedToACallHoldsTheBindingWhereTheArmOwnsIt(string position, bool fresh)
    {
        Expression scrutinee = fresh ? Fresh(f.Holder) : Ref(f.Local("kept", f.Holder, OwnershipKind.Owned));
        f.Holder.MethodsList.Add(new Method("Drop", f.Void, [], default) { DeclaringType = f.Holder });
        var (choice, yielded, _) = Yielding(f.Holder, scrutinee, First);

        var held = position == "argument" ? LentValues.Of(new FlowGraphs(), f.Call(f.Peek, choice)).Select(lent => lent.Value)
            : LentValues.HeldReceiver(new FlowGraphs(), f.CallOn(choice, conditional: false));

        Assert.Equal(fresh ? [yielded] : [], held);
    }

    [Fact]
    [Trait("Tier", "1")]
    public void AnInnerArmsLeaseIsFollowedToTheBindingThatOwnsTheValue()
    {
        f.Holder.MethodsList.Add(new Method("Drop", f.Void, [], default) { DeclaringType = f.Holder });
        var outer = f.Local("outer", f.Holder, OwnershipKind.Owned);
        var owner = Ref(outer);
        var (inner, _, _) = Yielding(f.Token, First(owner));
        var arm = new SwitchArm(HandBuiltModel.Node(), new CatchAllPattern(HandBuiltModel.Node(), f.Holder, outer), null, inner);
        var choice = new SwitchExpression(HandBuiltModel.Node(), Fresh(f.Holder), [arm], f.Token);

        Assert.Same(owner, Assert.Single(LentValues.Of(new FlowGraphs(), f.Call(f.Peek, choice))).Value);
    }

    [Fact]
    [Trait("Tier", "1")]
    public void ADeclarationEndsTheOwnerOfALentFieldWithItsInitializer()
    {
        f.Holder.MethodsList.Add(new Method("Drop", f.Void, [], default) { DeclaringType = f.Holder });
        var (field, owner, _) = Yielding(f.Holder, Fresh(f.Holder), First);
        var (whole, _, _) = Yielding(f.Token, f.New(1));

        Assert.Same(owner, Assert.Single(LentValues.InitializerReceivers(new FlowGraphs(), f.Call(f.Peek, field))));
        Assert.Empty(LentValues.InitializerReceivers(new FlowGraphs(), f.Call(f.Peek, whole)));
    }

    private Method GetsResult(IMistType success)
    {
        return new Method("Get", shapes.Result(success, f.Int32), [], new MemberModifiers { IsStatic = true, IsOwned = true }) { DeclaringType = f.Sink };
    }

    private MemberAccessExpression First(Expression holder)
    {
        return new MemberAccessExpression(HandBuiltModel.Node(), holder, "First", f.Token, member: new FieldResult(f.First, f.Holder, []));
    }

    private (SwitchExpression Choice, Expression Yielded, LocalVariable Binding) Yielding(
        IMistType type, Expression scrutinee, Func<Expression, Expression>? through = null)
    {
        var binding = f.Local("selected", type, OwnershipKind.Owned);
        var yielded = Ref(binding);
        var result = through?.Invoke(yielded) ?? yielded;
        var arm = new SwitchArm(HandBuiltModel.Node(), new CatchAllPattern(HandBuiltModel.Node(), type, binding), null, result);
        return (new SwitchExpression(HandBuiltModel.Node(), scrutinee, [arm], result.Type), yielded, binding);
    }

    private static SwitchExpression Discarding(Expression scrutinee, Expression result)
    {
        return new SwitchExpression(HandBuiltModel.Node(), scrutinee,
            [new SwitchArm(HandBuiltModel.Node(), new CatchAllPattern(HandBuiltModel.Node(), scrutinee.Type, null), null, result)], result.Type);
    }
}