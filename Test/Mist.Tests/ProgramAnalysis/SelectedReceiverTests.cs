using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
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

    private (SwitchExpression Choice, Expression Yielded, LocalVariable Binding) Yielding(IMistType type, Expression scrutinee)
    {
        var binding = f.Local("selected", type, OwnershipKind.Owned);
        var yielded = Ref(binding);
        var arm = new SwitchArm(HandBuiltModel.Node(), new CatchAllPattern(HandBuiltModel.Node(), type, binding), null, yielded);
        return (new SwitchExpression(HandBuiltModel.Node(), scrutinee, [arm], type), yielded, binding);
    }

    private InvocationExpression Bump(Expression receiver)
    {
        var bump = new Method("Bump", f.Int32, [], default) { DeclaringType = (MemberType)receiver.Type };
        var callee = new MemberAccessExpression(HandBuiltModel.Node(), receiver, bump.Name, f.Int32);
        return new InvocationExpression(HandBuiltModel.Node(), callee, [], f.Int32, bump, []);
    }
}