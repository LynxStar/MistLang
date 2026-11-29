using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.OwnedSlotFragments;

namespace Mist.Tests.ProgramAnalysis;

/// <summary>
/// ownership-v3 Requirements 7.3 and 8.3 over hand-built bodies: a swap moves only values between Owning_Slots, so two slots
/// the caller holds may be swapped and no lease is stored. What stays refused is an operand that is not an Owning_Slot and a
/// lease put into a slot, each once for the statement.
/// </summary>
[Trait("Tier", "2")]
public sealed class CallerSlotExchangeTests
{
    private readonly OwnedSlotFragments f = new();
    private readonly ClassType node = Class("Node", new MemberModifiers { IsOwned = true });
    private readonly ClassType car = Class("Car", new MemberModifiers { IsOwned = true });
    private readonly UnionType optional;
    private readonly Field next;
    private readonly Field main;
    private readonly Field spare;

    public CallerSlotExchangeTests()
    {
        optional = new UnionType([node, f.Void]);
        next = Hold(node, "Next", optional);
        main = Hold(car, "Main", node);
        spare = Hold(car, "Spare", node);
    }

    [Theory]
    [InlineData("two borrowed ref parameters")]
    [InlineData("a borrowed ref parameter and a field of a borrowed parameter")]
    [InlineData("a borrowed ref parameter and a field of this")]
    [InlineData("fields of two borrowed parameters")]
    public void ASwapOfTwoSlotsTheCallerHoldsIsAdmitted(string shape)
    {
        var a = Bound(Parameter("a", node, OwnershipKind.Borrowed, isRef: true));
        var b = Bound(Parameter("b", node, OwnershipKind.Borrowed, isRef: true));
        var c = Bound(Parameter("c", car, OwnershipKind.Borrowed));
        var d = Bound(Parameter("d", car, OwnershipKind.Borrowed));
        var (left, right) = shape switch
        {
            "two borrowed ref parameters" => ((Expression)Ref(a), (Expression)Ref(b)),
            "a borrowed ref parameter and a field of a borrowed parameter" => (Ref(a), Access(Ref(c), main)),
            "a borrowed ref parameter and a field of this" => (Ref(a), Access(This(car), main)),
            _ => (Access(Ref(c), main), Access(Ref(d), spare)),
        };
        var member = f.Body(car, "Exchange", ThisTier.Borrowed, Run(new SwapExpression(HandBuiltModel.Node(), left, right, f.Void)));

        Assert.Empty(Everything(member));
    }

    [Fact]
    public void ASwapWithABorrowedParametersOwnLocationIsRefusedOnce()
    {
        var a = Bound(Parameter("a", node, OwnershipKind.Borrowed, isRef: true));
        var c = Bound(Parameter("c", node, OwnershipKind.Borrowed));
        var member = f.Body(car, "Exchange", null, Run(new SwapExpression(HandBuiltModel.Node(), Ref(a), Ref(c, 37), f.Void)));

        var refused = Assert.Single(Everything(member));

        Assert.Equal("MIST0576", refused.Number.Value);
        Assert.Equal(37, Assert.IsType<SourceRange>(refused.Location).Offset);
    }

    [Fact]
    public void ALeasePutIntoABorrowedRefSlotIsRefusedOnce()
    {
        var a = Bound(Parameter("a", node, OwnershipKind.Borrowed, isRef: true));
        var c = Bound(Parameter("c", node, OwnershipKind.Borrowed));
        var replace = new ReplaceExpression(HandBuiltModel.Node(), Ref(a), Ref(c, 37), node);
        var member = f.Body(car, "Exchange", null, Declare(Local("old", node, OwnershipKind.Owned), replace));

        var refused = Assert.Single(Everything(member));

        Assert.Equal("MIST0264", refused.Number.Value);
        Assert.Equal(37, Assert.IsType<SourceRange>(refused.Location).Offset);
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(2, 2)]
    public void ASwapThroughFrozenHoldersIsRefusedOncePerHolder(int holders, int expected)
    {
        var c = Bound(Parameter("c", car, OwnershipKind.Frozen));
        var d = Bound(Parameter("d", car, OwnershipKind.Frozen));
        var swap = new SwapExpression(HandBuiltModel.Node(), Access(Ref(c), main), Access(Ref(holders == 1 ? c : d), spare), f.Void);
        var member = f.Body(car, "Exchange", null, Run(swap));

        var found = Everything(member);

        Assert.Equal(expected, found.Count);
        Assert.All(found, diagnostic => Assert.Equal("MIST0576", diagnostic.Number.Value));
    }

    [Fact]
    public void ASwapOfAHolderWithAFieldOfItsInferredPatternVariableIsRefusedByTheExchangeAndItsTier()
    {
        var x = Local("x", optional, OwnershipKind.Owned);
        var n = Local("n", node, infers: true);
        var swap = new SwapExpression(HandBuiltModel.Node(37), Ref(x), Access(Ref(n), next), f.Void);
        var test = new IsPatternExpression(HandBuiltModel.Node(), Ref(x), new TypeTestPattern(HandBuiltModel.Node(), node, n), f.Model.Type("Boolean"));
        var member = f.Body(car, "M", ThisTier.Borrowed, Declare(x, New(node)), new IfStatement(test, HandBuiltModel.Block(Run(swap)), null));

        var refused = Everything(member);

        Assert.Equal(["MIST0583", "MIST0576", "MIST0229", "MIST0229", "MIST0569"], refused.Select(diagnostic => diagnostic.Number.Value));
        Assert.Equal(37, Assert.IsType<SourceRange>(refused[0].Location).Offset);
    }

    private IReadOnlyList<Diagnostic> Everything(Method member)
    {
        IProgramAnalyzer[] analyzers = [new ExchangeAnalyzer(), new OwnershipAnalyzer(), new SlotMoveAnalyzer(), new TierAnalyzer(), new HandOutAnalyzer(), new TierInferenceAnalyzer()];
        return [.. analyzers.SelectMany(analyzer => f.Model.Analyze(analyzer, member.Body!, [.. f.Types, node, car], car, member))];
    }
}