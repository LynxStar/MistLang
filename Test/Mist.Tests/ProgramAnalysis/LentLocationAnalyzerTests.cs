using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.FieldLeaseFragments;
using static Mist.Tests.Helpers.OwnedSlotFragments;

namespace Mist.Tests.ProgramAnalysis;

/// <summary>
/// <see cref="SlotBorrowAnalyzer"/> reports each backend shortfall of lending by location once, where it is written: an
/// argument the backend cannot take a reference to, an assignment that would overwrite the caller's value, a declaration C#
/// gives no <c>ref</c>, and a location an async member would hold across an await.
/// </summary>
[Trait("Tier", "2")]
public sealed class LentLocationAnalyzerTests
{
    private readonly HandBuiltModel model = new();

    private static readonly IMistType Ticket = LendingConventionTests.Type("linear struct");

    [Fact]
    public void ASelectionLentByLocationIsReportedOnceAtTheArgument()
    {
        var punch = Static("Punch", Ticket, Tiered("t", Ticket, OwnershipKind.Borrowed));
        var selection = new CoalesceExpression(HandBuiltModel.Node(37), Ref(Local("t", Ticket)), Ref(Local("u", Ticket)), Ticket);
        var body = HandBuiltModel.Block(Run(Pass(punch, selection)));

        var found = Assert.Single(model.Analyze(new SlotBorrowAnalyzer(), body));
        Assert.Equal("MIST0582", found.Number.Value);
        Assert.Equal(37, Assert.IsType<SourceRange>(found.Location).Offset);
    }

    [Fact]
    public void ALocationOrAValueMadeForTheLendIsNotReported()
    {
        var punch = Static("Punch", Ticket, Tiered("t", Ticket, OwnershipKind.Borrowed));
        var body = HandBuiltModel.Block(Run(Pass(punch, Ref(Local("t", Ticket)))), Run(Pass(punch, New(Ticket))));

        Assert.Empty(model.Analyze(new SlotBorrowAnalyzer(), body));
    }

    [Fact]
    public void AssigningAByLocationParameterIsReportedOnce()
    {
        var parameter = Tiered("t", Ticket, OwnershipKind.Borrowed);
        var body = HandBuiltModel.Block(Run(Assign(Ref(Bound(parameter), 37), Ref(Local("u", Ticket)))));

        Assert.Equal("MIST0582", Assert.Single(model.Analyze(new SlotBorrowAnalyzer(), body)).Number.Value);
    }

    [Fact]
    public void AnAsyncMemberTakingALocationIsReportedAtTheParameter()
    {
        var holder = HandBuiltModel.OwnedClass("Ops");
        var parameter = Tiered("t", Ticket, OwnershipKind.Borrowed);
        var method = new Method("Punch", Ticket, [parameter], DeclarationFragments.Public with { IsStatic = true, IsAsync = true }) { DeclaringType = holder };
        holder.MethodsList.Add(method);

        var found = Assert.Single(model.Analyze(new SlotBorrowAnalyzer(), HandBuiltModel.Block(), types: [holder]));
        Assert.Equal("MIST0581", found.Number.Value);
        Assert.Equal(37, Assert.IsType<SourceRange>(found.Location).Offset);
    }

    [Fact]
    public void AnOperatorTakingALocationIsReportedAtEachParameter()
    {
        var holder = HandBuiltModel.OwnedClass("Ops");
        holder.OperatorsList.Add(new Operator(OperatorKind.EqualEqual, Ticket, [Tiered("a", Ticket, OwnershipKind.Borrowed), Tiered("b", Ticket, OwnershipKind.Borrowed)], DeclarationFragments.Public with { IsStatic = true }) { DeclaringType = holder });

        Assert.All(model.Analyze(new SlotBorrowAnalyzer(), HandBuiltModel.Block(), types: [holder]), found => Assert.Equal("MIST0582", found.Number.Value));
        Assert.Equal(2, model.Analyze(new SlotBorrowAnalyzer(), HandBuiltModel.Block(), types: [holder]).Count);
    }

    [Fact]
    public void AValueMadeForALendHeldWhileALaterArgumentAwaitsIsReportedOnce()
    {
        var count = new Method("Count", Ticket, [], DeclarationFragments.Public with { IsStatic = true, IsAsync = true });
        var read = Static("Read", Ticket, Tiered("t", Ticket, OwnershipKind.Borrowed), Tiered("n", Ticket, OwnershipKind.Frozen));
        var body = HandBuiltModel.Block(Run(Pass(read, New(Ticket), Call(count))));

        Assert.Equal("MIST0581", Assert.Single(model.Analyze(new SlotBorrowAnalyzer(), body)).Number.Value);
    }
}