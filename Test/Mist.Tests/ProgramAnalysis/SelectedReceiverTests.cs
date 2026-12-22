using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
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

    private InvocationExpression Bump(Expression receiver)
    {
        var bump = new Method("Bump", f.Int32, [], default) { DeclaringType = (MemberType)receiver.Type };
        var callee = new MemberAccessExpression(HandBuiltModel.Node(), receiver, bump.Name, f.Int32);
        return new InvocationExpression(HandBuiltModel.Node(), callee, [], f.Int32, bump, []);
    }
}