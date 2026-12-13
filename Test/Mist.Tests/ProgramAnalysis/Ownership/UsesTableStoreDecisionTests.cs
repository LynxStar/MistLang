using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.StoreFragments;
using static Mist.Tests.Helpers.UsesFragments;

namespace Mist.Tests.ProgramAnalysis.Ownership;

[Trait("Tier", "1")]
public sealed class UsesTableStoreDecisionTests
{
    private readonly StoreFragments f = new();
    private readonly UsesFragments u;
    private readonly LocalVariable a;
    private readonly LocalVariable b;

    public UsesTableStoreDecisionTests()
    {
        u = f.U;
        a = u.Local("a", u.F.Engine);
        b = u.Local("b", u.F.Engine);
    }

    // ownership-v3 Glossary "Lease name" and Requirement 21.9: 'this' in a member whose level is borrowed, frozen or
    // readonly ref is a Lease name, and a Lease name is never assigned.
    [Theory]
    [InlineData(nameof(Holder.Borrowed))]
    [InlineData(nameof(Holder.Frozen))]
    [InlineData(nameof(Holder.ReadonlyRef))]
    public void ThisInAMemberWhoseLevelLendsItIsALeaseNameAndIsNeverAssigned(string tier)
    {
        var level = Enum.Parse<Holder>(tier);
        u.This = level;
        var self = new ThisExpression(HandBuiltModel.Node(), u.Blade);
        var assigned = Assign(self, Ref(u.Local("spare", u.Blade)));

        var refused = Assert.Single(Assert.Single(f.At(assigned)).Refused);

        Assert.Equal([["!LeaseNameAssigned"]], f.Told(assigned));
        Assert.Same(self, refused.At);
        Assert.Equal(level, refused.Holder);
    }

    [Fact]
    public void ABorrowedCopyableStructReceiverCannotBeReassigned()
    {
        var plain = HandBuiltModel.OwnedStruct("Plain");
        u.This = Holder.Borrowed;
        var self = new ThisExpression(HandBuiltModel.Node(), plain);
        var assigned = Assign(self, Ref(u.Local("spare", plain)));

        var refused = Assert.Single(Assert.Single(f.At(assigned)).Refused);

        Assert.Equal(RowReason.LeaseNameAssigned, refused.Reason);
        Assert.Same(self, refused.At);
    }

    // The same store where 'this' is held as its owner holds it -- an owned member, or the type's own Drop() -- is an
    // Owning_Slot assigned an Owned_Value: a Replace (ownership-v3 Requirement 21.3 and 21.4).
    [Theory]
    [InlineData(nameof(Holder.Owner))]
    [InlineData(nameof(Holder.Dropping))]
    public void ThisHeldByItsOwnerIsAnOwningSlotThatAnAssignmentReplaces(string tier)
    {
        u.This = Enum.Parse<Holder>(tier);
        var assigned = Assign(new ThisExpression(HandBuiltModel.Node(), u.Blade), Ref(u.Local("spare", u.Blade)));

        Assert.Equal([["spare:Move", "this:Replace"]], f.Told(assigned));
    }

    // A destination whose type did not resolve says nothing about whether it may hold an Owned_Value, so the value
    // rule keeps its indeterminate-type guard and does not add a second complaint (Program Analysis AGENTS.md).
    [Fact]
    public void AnOwnedValueStoredWhereTheDestinationTypeFailedToResolveIsNotReportedAsShared()
    {
        var broken = u.Local("broken", ErrorType.Instance);
        var plain = u.Local("plain", u.Top);
        TupleLiteralExpression pair(IMistType first)
        {
            return new TupleLiteralExpression(HandBuiltModel.Node(), [Ref(a), Ref(b)], [null, null], new TupleType([first, u.F.Engine]));
        }

        Assert.Empty(Refused(f.At(Assign(Ref(broken), Ref(a)))));
        Assert.Empty(Refused(f.At(Replace(Ref(broken), Ref(a)))));
        Assert.Empty(Refused(f.At(pair(ErrorType.Instance))));
        Assert.Equal([RowReason.Shared], Refused(f.At(Assign(Ref(plain), Ref(a)))));
        Assert.Equal([RowReason.Shared], Refused(f.At(Replace(Ref(plain), Ref(a)))));
        Assert.Equal([RowReason.Shared], Refused(f.At(pair(u.Top))));
    }

    // An assignment whose target Stage 5 refuses only reads its value, so a tuple literal reaching it through an
    // implicit conversion reads its parts too, while the same literal stored in a local moves them.
    [Fact]
    public void ATupleLiteralConvertedIntoARefusedAssignmentReadsItsParts()
    {
        var type = new TupleType([u.F.Engine, u.F.Engine]);
        var refusedLiteral = Tuple(Ref(b), Ref(a));
        var refused = Assign(Tuple(Ref(a), Ref(b)), new ImplicitConversionExpression(HandBuiltModel.Node(), refusedLiteral, type, []));
        var storedLiteral = Tuple(Ref(b), Ref(a));
        var stored = Assign(Ref(u.Local("t", type)), new ImplicitConversionExpression(HandBuiltModel.Node(), storedLiteral, type, []));

        Assert.Equal([["b:Read", "a:Read", "+tmp"]], f.Told(refusedLiteral, refused));
        Assert.Equal([["b:Move", "a:Move", "+tmp"]], f.Told(storedLiteral, stored));
    }
}