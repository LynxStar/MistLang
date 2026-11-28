using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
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
/// gives no <c>ref</c>, and a location an async member would hold across an await; and <see cref="PositionAnalyzer"/> refuses
/// readonly storage lent by location as it refuses it for a <c>ref</c>.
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

    [Theory]
    [InlineData(true, "MIST0207")]
    [InlineData(false, null)]
    public void AReadonlyLocalLentByLocationIsReportedOnceAsReadonlyStorage(bool isReadonly, string? expected)
    {
        var punch = Static("Punch", Ticket, Tiered("t", Ticket, OwnershipKind.Borrowed));
        var held = new LocalVariable("t", Ticket) { Ownership = OwnershipKind.Owned, IsReadonly = isReadonly };
        var body = HandBuiltModel.Block(Run(Pass(punch, Ref(held, 37))));

        var found = model.Analyze(new PositionAnalyzer(), body);
        Assert.Equal(expected, found.SingleOrDefault()?.Number.Value);
        Assert.All(found, diagnostic => Assert.Equal(37, Assert.IsType<SourceRange>(diagnostic.Location).Offset));
    }

    [Theory]
    [InlineData("=")]
    [InlineData("+=")]
    public void AssigningAByLocationParameterIsReportedOnce(string written)
    {
        var parameter = Tiered("t", Ticket, OwnershipKind.Borrowed);
        Expression assignment = written == "=" ? Assign(Ref(Bound(parameter), 37), Ref(Local("u", Ticket)))
            : new CompoundAssignmentExpression(HandBuiltModel.Node(), Ref(Bound(parameter), 37), BinaryOperatorKind.Add, Ref(Local("u", Ticket)), Ticket, @operator: null, IncrementForm.None);
        var body = HandBuiltModel.Block(Run(assignment));

        var found = Assert.Single(model.Analyze(new SlotBorrowAnalyzer(), body));
        Assert.Equal("MIST0582", found.Number.Value);
        Assert.Equal(37, Assert.IsType<SourceRange>(found.Location).Offset);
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
        var a = new Parameter("a", Ticket, new ParameterModifier(false, false, OwnershipKind.Borrowed)) { DeclarationNode = DeclarationFragments.At<ParameterNode>(37) };
        var b = new Parameter("b", Ticket, new ParameterModifier(false, false, OwnershipKind.Borrowed)) { DeclarationNode = DeclarationFragments.At<ParameterNode>(41) };
        holder.OperatorsList.Add(new Operator(OperatorKind.EqualEqual, Ticket, [a, b], DeclarationFragments.Public with { IsStatic = true }) { DeclaringType = holder });

        var found = model.Analyze(new SlotBorrowAnalyzer(), HandBuiltModel.Block(), types: [holder]);
        Assert.All(found, diagnostic => Assert.Equal("MIST0582", diagnostic.Number.Value));
        Assert.Equal([37, 41], found.Select(diagnostic => Assert.IsType<SourceRange>(diagnostic.Location).Offset));
    }

    [Fact]
    public void ABorrowedOptionalOfALinearStructIsNotReportedWhereItIsDeclared()
    {
        var holder = HandBuiltModel.OwnedClass("Ops");
        var optional = LendingConventionTests.Type("optional linear struct");
        holder.MethodsList.Add(new Method("Look", Ticket, [Tiered("t", optional, OwnershipKind.Borrowed)], DeclarationFragments.Public with { IsStatic = true }) { DeclaringType = holder });

        Assert.Empty(model.Analyze(new SlotBorrowAnalyzer(), HandBuiltModel.Block(), types: [holder]));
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