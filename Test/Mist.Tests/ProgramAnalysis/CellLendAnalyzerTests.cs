using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.OwnedSlotFragments;

namespace Mist.Tests.ProgramAnalysis;

/// <summary>
/// <see cref="SlotBorrowAnalyzer"/> admits a call that copies a caller's location into an async member's cell wherever its
/// task completes, since the lender stays lent until then (<see cref="LeaseHoleFlowTests"/>). It refuses an async member's
/// parameter taken by reference that no cell or copy may hold.
/// </summary>
[Trait("Tier", "2")]
public sealed class CellLendAnalyzerTests
{
    private static readonly IMistType Ticket = LendingConventionTests.Type("linear struct");
    private static readonly MemberModifiers Asynchronous = new() { IsStatic = true, IsAsync = true, Accessibility = Accessibility.Public };
    private readonly PendingTaskFragments f = new();

    [Theory]
    [InlineData("awaited at the call")]
    [InlineData("completed by a sync context")]
    [InlineData("a value made for the lend")]
    [InlineData("the caller's own cell")]
    [InlineData("held in a local")]
    [InlineData("discarded in async code")]
    [InlineData("awaited inside an async block that does not declare it")]
    public void ACellLendIsAdmittedWhereverItsTaskCompletes(string site)
    {
        var holder = HandBuiltModel.OwnedClass("Ops");
        var punch = new Method("Punch", f.Task, [PendingTaskFragments.Tiered("t", Ticket, OwnershipKind.Borrowed)], Asynchronous) { DeclaringType = holder };
        var own = PendingTaskFragments.Tiered("p", Ticket, OwnershipKind.Borrowed);

        var t = Local("t", Ticket, OwnershipKind.Owned);
        Expression lent = site switch
        {
            "a value made for the lend" => New(Ticket),
            "the caller's own cell" => Ref(Bound(own), 37),
            _ => Ref(t, 37),
        };
        var call = PendingTaskFragments.Invoke(punch, site != "completed by a sync context", lent);
        Statement use = site switch
        {
            "awaited at the call" => Run(f.Await(call)),
            "held in a local" or "a value made for the lend" or "the caller's own cell" => Declare(Local("j", f.Task), call),
            "awaited inside an async block that does not declare it" => Run(new AsyncBlockExpression(HandBuiltModel.Node(), HandBuiltModel.Block(Run(f.Await(call))), f.Task, isValueTask: false)),
            _ => Run(call),
        };
        var go = new Method("Go", f.Task, [own], Asynchronous) { DeclaringType = holder, Body = HandBuiltModel.Block(Declare(t, New(Ticket)), use) };
        holder.MethodsList.AddRange([punch, go]);

        Assert.Empty(f.Owned.Model.Analyze(new SlotBorrowAnalyzer(), go.Body, types: [holder], member: go));
    }

    [Theory]
    [InlineData("borrowed linear struct", true, false)]
    [InlineData("bare ref int", true, true)]
    [InlineData("readonly ref int", true, true)]
    [InlineData("bare ref int", false, false)]
    public void AnAsyncMemberTakingByReferenceWhatNoCellHoldsIsReportedAtTheParameter(string shape, bool asynchronous, bool refused)
    {
        var parameter = shape switch
        {
            "borrowed linear struct" => PendingTaskFragments.Tiered("t", Ticket, OwnershipKind.Borrowed),
            "bare ref int" => PendingTaskFragments.Tiered("n", f.Owned.Int32, OwnershipKind.Unrestricted, isRef: true),
            _ => PendingTaskFragments.Tiered("n", f.Owned.Int32, OwnershipKind.Unrestricted, isRef: true, isReadonly: true),
        };
        var holder = HandBuiltModel.OwnedClass("Ops");
        holder.MethodsList.Add(new Method("Fill", f.Task, [parameter], DeclarationFragments.Public with { IsStatic = true, IsAsync = asynchronous }) { DeclaringType = holder });

        var found = f.Owned.Model.Analyze(new SlotBorrowAnalyzer(), HandBuiltModel.Block(), types: [holder]);

        Assert.Equal(refused ? "MIST0581" : null, found.SingleOrDefault()?.Number.Value);
        Assert.All(found, diagnostic => Assert.Equal(41, Assert.IsType<SourceRange>(diagnostic.Location).Offset));
    }
}