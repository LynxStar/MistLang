using Mist.ProgramAnalysis;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.OwnedSlotFragments;

namespace Mist.Tests.ProgramAnalysis;

/// <summary>
/// A write of a field changes its holder whether the field is copyable or not, so a candidate written through asks for
/// borrowed access (ownership-v3 Requirement 7.5 and 13), by a store, a writable <c>ref</c> or a slot borrow, directly or
/// through a writable <c>ref</c> local naming it; a read of a copyable field asks nothing; and a candidate stored into a
/// <c>borrowed ref</c> slot, an Owning_Slot, is asked to be owned (6.5).
/// </summary>
[Trait("Tier", "2")]
public sealed class CandidateWriteDemandTests
{
    private readonly OwnedSlotFragments f = new();
    private readonly ClassType session;
    private readonly Field next;
    private readonly Field count;

    public CandidateWriteDemandTests()
    {
        session = Class("Session", new MemberModifiers { IsOwned = true });
        next = Hold(session, "Next", session);
        count = Hold(session, "Count", f.Int32);
    }

    [Fact]
    public void ACopyableStoreThroughACandidateAsksForBorrowed()
    {
        Assert.Equal(ThisTier.Borrowed, Demanded((t, _) => Run(Assign(Access(Ref(t), count), HandBuiltModel.Literal(f.Int32, 8)))));
    }

    [Fact]
    public void ACopyableFieldLentByRefThroughACandidateAsksForBorrowed()
    {
        var inc = Static("Inc", f.Void, new Parameter("n", f.Int32, new ParameterModifier(IsReadonly: false, IsRef: true, OwnershipKind.Unrestricted)));

        Assert.Equal(ThisTier.Borrowed, Demanded((t, _) => Run(Pass(inc, Access(Ref(t), count)))));
    }

    [Fact]
    public void ACopyableReadThroughACandidateAsksNothing()
    {
        Assert.Equal(ThisTier.None, Demanded((t, _) => Run(Pass(Look(), Access(Ref(t), count)))));
    }

    [Fact]
    public void AWriteThroughARefLocalOverACandidateIsAWriteOfTheCandidate()
    {
        Assert.Equal(ThisTier.Borrowed, Demanded((_, r) => Run(Assign(Access(Ref(r), count), HandBuiltModel.Literal(f.Int32, 8)))));
        Assert.Equal(ThisTier.Borrowed, Demanded((_, r) => Run(Assign(Access(Ref(r), next), New(session)))));
        Assert.Equal(ThisTier.None, Demanded((_, r) => Run(Pass(Look(), Access(Ref(r), count)))));
    }

    [Theory]
    [InlineData("borrowed", true, ThisTier.Owned)]
    [InlineData("borrowed", false, ThisTier.Borrowed)]
    [InlineData("unrestricted", true, ThisTier.None)]
    public void ACandidateStoredIntoAParameterIsAskedForWhatThatPlaceHoldsAndABorrowedRefSlotHoldsOwned(string slotTier, bool isRef, ThisTier demanded)
    {
        var slot = new LocalVariable("slot", session)
        {
            IsRef = isRef,
            Ownership = slotTier == "borrowed" ? OwnershipKind.Borrowed : OwnershipKind.Unrestricted,
            Parameter = Parameter("slot", session, slotTier == "borrowed" ? OwnershipKind.Borrowed : OwnershipKind.Unrestricted, isRef),
        };

        Assert.Equal(demanded, Demanded((t, _) => Run(Assign(Ref(slot), Ref(t)))));
    }

    private Method Look()
    {
        return Static("Look", f.Void, new Parameter("n", f.Int32, new ParameterModifier(IsReadonly: false, IsRef: false, OwnershipKind.Unrestricted)));
    }

    private ThisTier Demanded(Func<LocalVariable, LocalVariable, Statement> use)
    {
        var c = Local("c", session, OwnershipKind.Owned);
        var t = Local("t", session, infers: true);
        var r = new LocalVariable("r", session) { IsRef = true };
        var body = HandBuiltModel.Block(Declare(c, New(session)), Declare(t, Ref(c)), Declare(r, Ref(t)), use(t, r));

        return LocalDemands.Of(body, new ThisTiers()).Required(t);
    }

    private static InvocationExpression Pass(Method method, params Expression[] arguments)
    {
        return new InvocationExpression(
            HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), method), arguments, method.ReturnType, method,
            [.. method.ParametersList.Select(parameter => parameter.Type)]);
    }
}