using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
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

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("switch")]
    [InlineData("coalesce")]
    public void ASelectedReceiverHoldsItsFreshLeafAndLeavesAPlaceToItsOwner(string shape)
    {
        var made = f.New(1);
        var call = f.CallOn(f.Selected(shape, made, Ref(f.Local("kept", f.Token, OwnershipKind.Owned))), conditional: false);

        Assert.Same(made, Assert.Single(LentValues.HeldReceiver(call)));
        Assert.Same(made, Assert.Single(LentValues.HeldReceivers(Run(call))));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void ASelectedReceiverLeavesAPropagatedLeafToTheResultThatCarriesIt()
    {
        var shapes = new ResultModel();
        var get = new Method("Get", shapes.Result(f.Token, f.Int32), [], new MemberModifiers { IsStatic = true, IsOwned = true }) { DeclaringType = f.Sink };
        var made = f.New(1);
        var carrier = f.Call(get);
        var propagated = shapes.Propagate(carrier, null);

        var held = LentValues.Once(Run(f.CallOn(f.Selected("switch", made, propagated), conditional: false)));

        Assert.Contains(made, held);
        Assert.Contains(carrier, held);
        Assert.DoesNotContain(propagated, held);
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("class", "MistOwnership.Taken(__e1 = new Value(), ref __e2)")]
    [InlineData("struct", "ref MistOwnership.Lent(ref __e1, new Value(), ref __e2)")]
    public void TheLoweringRunsTheMemberOnTheHeldLeafAndReleasesItOnceAfterward(string shape, string hold)
    {
        var type = f.DisciplinedValue(shape, SubstructuralDiscipline.Linear);
        var first = Fresh(type);
        var second = Fresh(type);

        var emitted = Emitted(HandBuiltModel.Block([Run(Bump(f.Selected("switch", first, second)))]));

        var held = emitted.IndexOf(hold, StringComparison.Ordinal);
        var called = emitted.IndexOf(".Bump()", StringComparison.Ordinal);
        var released = emitted.IndexOf("__e1.Drop();", StringComparison.Ordinal);
        Assert.True(held >= 0 && held < called && called < released, emitted);
        Assert.Equal(released, emitted.LastIndexOf("__e1.Drop();", StringComparison.Ordinal));
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData(true)]
    [InlineData(false)]
    public void AReceiverHoldsAnArmsBindingOnlyWhereTheArmOwnsIt(bool fresh)
    {
        var (choice, yielded, _) = Yielding(f.Token, fresh ? f.New(1) : Ref(f.Local("kept", f.Token, OwnershipKind.Owned)));

        Assert.Equal(fresh, LentValues.HeldReceiver(f.CallOn(choice, conditional: false)).Contains(yielded));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("class", "MistOwnership.Taken(__e1 = selected, ref __e2)")]
    [InlineData("struct", "ref MistOwnership.Lent(ref __e1, selected, ref __e2)")]
    public void AYieldedBindingHandsItsReleaseToTheStatementThatCallsOnIt(string shape, string hold)
    {
        var type = f.DisciplinedValue(shape, SubstructuralDiscipline.Linear);
        var (choice, _, binding) = Yielding(type, Fresh(type));
        var body = HandBuiltModel.Block([Run(Bump(choice))]);

        Assert.Equal(LifetimeRelease.None, LocalLifetimes.Plan(body).ReleaseOf(binding));

        var emitted = Emitted(body);
        var held = emitted.IndexOf(hold, StringComparison.Ordinal);
        var called = emitted.IndexOf(".Bump()", StringComparison.Ordinal);
        var released = emitted.IndexOf("__e1.Drop();", StringComparison.Ordinal);
        Assert.True(held >= 0 && held < called && called < released, emitted);
        Assert.DoesNotContain("selected.Drop()", emitted, StringComparison.Ordinal);
        Assert.DoesNotContain("new Value[]", emitted, StringComparison.Ordinal);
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

        var held = position == "argument" ? LentValues.Of(f.Call(f.Peek, choice)).Select(lent => lent.Value)
            : LentValues.HeldReceiver(f.CallOn(choice, conditional: false));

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

        Assert.Same(owner, Assert.Single(LentValues.Of(f.Call(f.Peek, choice))).Value);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void TheLoweringReleasesTheOwnerOfALentFieldOnceAfterTheCall()
    {
        f.Holder.MethodsList.Add(new Method("Drop", f.Void, [], default) { DeclaringType = f.Holder });
        var (choice, _, _) = Yielding(f.Holder, Fresh(f.Holder), First);

        var emitted = Emitted(HandBuiltModel.Block([Run(f.Call(f.Peek, choice))]));

        var held = emitted.IndexOf("MistOwnership.Taken(__e1 = selected, ref __e2).First", StringComparison.Ordinal);
        var called = emitted.IndexOf("Sink.Peek(", StringComparison.Ordinal);
        var released = emitted.IndexOf("__e1.Drop();", StringComparison.Ordinal);
        Assert.True(held >= 0 && held < called && called < released, emitted);
        Assert.DoesNotContain("selected.Drop()", emitted, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Tier", "1")]
    public void ADeclarationEndsTheOwnerOfALentFieldWithItsInitializer()
    {
        f.Holder.MethodsList.Add(new Method("Drop", f.Void, [], default) { DeclaringType = f.Holder });
        var (field, owner, _) = Yielding(f.Holder, Fresh(f.Holder), First);
        var (whole, _, _) = Yielding(f.Token, f.New(1));

        Assert.Same(owner, Assert.Single(LentValues.InitializerReceivers(f.Call(f.Peek, field))));
        Assert.Empty(LentValues.InitializerReceivers(f.Call(f.Peek, whole)));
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

    private InvocationExpression Bump(Expression receiver)
    {
        var bump = new Method("Bump", f.Int32, [], default) { DeclaringType = (MemberType)receiver.Type };
        var callee = new MemberAccessExpression(HandBuiltModel.Node(), receiver, bump.Name, f.Int32);
        return new InvocationExpression(HandBuiltModel.Node(), callee, [], f.Int32, bump, []);
    }
}