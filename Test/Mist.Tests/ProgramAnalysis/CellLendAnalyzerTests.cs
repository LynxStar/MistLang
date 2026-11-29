using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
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
/// task completes, since the lender stays lent until then (<see cref="LeaseHoleFlowTests"/>), except where the C# backend
/// cannot hold the location in a delegate while the task is held. It refuses an async member's parameter taken by reference
/// that no cell or copy may hold.
/// </summary>
[Trait("Tier", "2")]
public sealed class CellLendAnalyzerTests
{
    private static readonly IMistType Ticket = LendingConventionTests.Type("linear struct");
    private static readonly MemberModifiers Asynchronous = new() { IsStatic = true, IsAsync = true, Accessibility = Accessibility.Public };
    private readonly PendingTaskFragments f = new();

    [Theory]
    [InlineData("an owned local held in a local", false)]
    [InlineData("an owned local discarded in async code", false)]
    [InlineData("a value made for the lend held in a local", false)]
    [InlineData("the caller's own cell held in a local", false)]
    [InlineData("an owned local suppressed and held", false)]
    [InlineData("a ref parameter completed by a sync context", false)]
    [InlineData("a ref parameter suppressed and held", true)]
    public void ACellLendIsRefusedOnlyWhereTheBackendCannotHoldItsLocationWhileTheTaskIsHeld(string site, bool refused)
    {
        var holder = HandBuiltModel.OwnedClass("Ops");
        var punch = new Method("Punch", f.Task, [PendingTaskFragments.Tiered("t", Ticket, OwnershipKind.Borrowed)], Asynchronous) { DeclaringType = holder };
        var synchronous = site.StartsWith("a ref parameter", StringComparison.Ordinal) || site.Contains("suppressed", StringComparison.Ordinal);
        var own = PendingTaskFragments.Tiered("p", Ticket, OwnershipKind.Borrowed, isRef: synchronous);

        var t = Local("t", Ticket, OwnershipKind.Owned);
        Expression lent = site switch
        {
            "a value made for the lend held in a local" => New(Ticket),
            "the caller's own cell held in a local" or "a ref parameter completed by a sync context" or "a ref parameter suppressed and held" => Ref(Bound(own), 37),
            _ => Ref(t, 37),
        };
        var call = PendingTaskFragments.Invoke(punch, !synchronous, lent);
        Statement use = site switch
        {
            "an owned local discarded in async code" or "a ref parameter completed by a sync context" => Run(call),
            _ when site.Contains("suppressed", StringComparison.Ordinal) => Declare(Local("j", f.Task), new AsyncExpression(HandBuiltModel.Node(), call, f.Task, isLift: false)),
            _ => Declare(Local("j", f.Task), call),
        };
        var modifiers = synchronous ? Asynchronous with { IsAsync = false } : Asynchronous;
        var go = new Method("Go", f.Task, [own], modifiers) { DeclaringType = holder, Body = HandBuiltModel.Block(Declare(t, New(Ticket)), use) };
        holder.MethodsList.AddRange([punch, go]);

        var found = f.Owned.Model.Analyze(new SlotBorrowAnalyzer(), go.Body, types: [holder], member: go);

        if(refused)
        {
            var diagnostic = Assert.Single(found);
            Assert.Equal("MIST0581", diagnostic.Number.Value);
            Assert.Equal(37, Assert.IsType<SourceRange>(diagnostic.Location).Offset);
        }
        else
        {
            Assert.Empty(found);
        }
    }

    [Theory]
    [InlineData("returned")]
    [InlineData("held and returned")]
    public void ACellLendWhoseTaskLeavesItsScopeIsRefusedAsTheEscapeAndAsTheBackendShortfall(string shape)
    {
        var holder = HandBuiltModel.OwnedClass("Ops");
        var punch = new Method("Punch", f.Task, [PendingTaskFragments.Tiered("t", Ticket, OwnershipKind.Borrowed)], Asynchronous) { DeclaringType = holder };
        var own = PendingTaskFragments.Tiered("p", Ticket, OwnershipKind.Borrowed, isRef: true);
        var lift = new AsyncExpression(HandBuiltModel.Node(), PendingTaskFragments.Invoke(punch, false, Ref(Bound(own))), f.Task, isLift: false);
        var j = Local("j", f.Task);
        Statement[] body = shape == "returned"
            ? [new ReturnStatement(lift, f.Task)]
            : [Declare(j, lift), new ReturnStatement(Ref(j), f.Task)];
        var go = new Method("Go", f.Task, [own], Asynchronous with { IsAsync = false }) { DeclaringType = holder, Body = HandBuiltModel.Block(body) };
        holder.MethodsList.AddRange([punch, go]);

        IProgramAnalyzer[] analyzers = [new SlotBorrowAnalyzer(), new OwnershipAnalyzer()];
        var found = analyzers.SelectMany(analyzer => f.Owned.Model.Analyze(analyzer, go.Body, types: [holder], member: go));

        Assert.Equal(["MIST0581", "MIST0601"], found.Select(diagnostic => diagnostic.Number.Value));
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