using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.OwnedSlotFragments;

namespace Mist.Tests.ProgramAnalysis;

/// <summary>
/// A loan never conflicts with an access made through the local that holds it.
/// </summary>
[Trait("Tier", "2")]
public sealed class LoanHolderAccessTests
{
    private readonly OwnedSlotFragments f = new();

    [Theory]
    [InlineData("an inferred copy of the parameter", new string[0])]
    [InlineData("a declared borrowed lease of the parameter", new string[0])]
    [InlineData("the parameter while a lease of it is read later", new[] { "MIST0229", "MIST0229" })]
    public void LendingTheSlotOfAFieldThroughTheLeaseThatHoldsItConflictsWithNoLoanOfIt(string through, string[] expected)
    {
        var c = Bound(Parameter("c", f.Rig, OwnershipKind.Borrowed));
        var d = through == "an inferred copy of the parameter" ? Local("d", f.Rig, infers: true) : Local("d", f.Rig, OwnershipKind.Borrowed);
        var turn = Static("Turn", f.Void, Parameter("e", f.Engine, OwnershipKind.Borrowed, isRef: true));
        var look = Static("Look", f.Void, Parameter("r", f.Rig, OwnershipKind.Frozen));
        Statement[] statements = through == "the parameter while a lease of it is read later"
            ? [Declare(d, Ref(c)), Run(Call(turn, Access(Ref(c), f.First, 37))), Run(Call(look, Ref(d)))]
            : [Declare(d, Ref(c)), Run(Call(turn, Access(Ref(d), f.First, 37)))];
        var body = HandBuiltModel.Block(statements);
        FlowGraphs.Shared.Register(body);

        var found = f.Model.Analyze(new OwnershipAnalyzer(), body);
        Assert.True(expected.SequenceEqual(found.Select(diagnostic => diagnostic.Number.Value)), string.Join(" | ", found.Select(diagnostic => diagnostic.Message)));
    }

    [Theory]
    [InlineData("a slot of its field lent through the copy", "MIST0229")]
    [InlineData("its field written through the copy", "MIST0229")]
    [InlineData("its field exchanged through the copy", "MIST0229")]
    [InlineData("the copy lent borrowed", "MIST0229")]
    [InlineData("the root lent borrowed", "MIST0229")]
    [InlineData("the copy lent frozen", null)]
    [InlineData("the root lent frozen", null)]
    public void AFrozenLeaseTakenFromALeaseCopyIsALeaseOfItsRoot(string access, string? expected)
    {
        var c = Bound(Parameter("c", f.Rig, OwnershipKind.Borrowed));
        var d = Local("d", f.Rig, infers: true);
        var frozen = Local("fz", f.Rig, OwnershipKind.Frozen);
        Statement act = access switch
        {
            "a slot of its field lent through the copy" => Run(Call(Turn, Access(Ref(d), f.First, 37))),
            "its field written through the copy" => Run(Assign(Access(Access(Ref(d), f.First, 37), f.Rpm), HandBuiltModel.Literal(f.Int32, 4L))),
            "its field exchanged through the copy" => Declare(Local("old", f.Engine, OwnershipKind.Owned), new ReplaceExpression(HandBuiltModel.Node(), Access(Ref(d), f.First, 37), New(f.Engine), f.Engine)),
            "the copy lent borrowed" => Run(Call(Steal, Ref(d, 37))),
            "the root lent borrowed" => Run(Call(Steal, Ref(c, 37))),
            "the copy lent frozen" => Run(Call(Look, Ref(d, 37))),
            _ => Run(Call(Look, Ref(c, 37))),
        };

        var found = Analyze(Declare(d, Ref(c)), Declare(frozen, Ref(d)), act, Run(Call(Look, Ref(frozen))));

        Assert.Equal(expected is null ? [] : [(expected, 37)], found.Select(diagnostic => (diagnostic.Number.Value, Assert.IsType<SourceRange>(diagnostic.Location).Offset)));
    }

    [Theory]
    [InlineData("a slot and a write through a copy of a copy")]
    [InlineData("slots of two sibling fields through one copy")]
    [InlineData("a slot through a lease parameter pointed at another value")]
    [InlineData("a slot through the copy, then the copy lent frozen")]
    [InlineData("a slot through the copy, then its sibling read in the same call")]
    public void AnAccessThroughEveryCopyOnItsWayToTheRootMeetsNoLoanThoseCopiesHold(string shape)
    {
        var second = Hold(f.Rig, "Second", f.Engine);
        var c = Bound(Parameter("c", f.Rig, OwnershipKind.Borrowed));
        var q = Bound(Parameter("q", f.Rig, OwnershipKind.Borrowed));
        var d = Local("d", f.Rig, infers: true);
        var e = Local("e", f.Rig, infers: true);
        var count = Static("Count", f.Void, Parameter("e", f.Engine, OwnershipKind.Borrowed, isRef: true), Parameter("n", f.Int32, OwnershipKind.Unrestricted));
        Statement[] statements = shape switch
        {
            "a slot and a write through a copy of a copy" => [Declare(d, Ref(c)), Declare(e, Ref(d)), Run(Call(Turn, Access(Ref(e), f.First))),
                Run(Assign(Access(Access(Ref(e), f.First), f.Rpm), HandBuiltModel.Literal(f.Int32, 1L)))],
            "slots of two sibling fields through one copy" => [Declare(d, Ref(c)), Run(Call(Turn, Access(Ref(d), f.First))), Run(Call(Turn, Access(Ref(d), second)))],
            "a slot through a lease parameter pointed at another value" => [Run(Assign(Ref(c), Ref(q))), Run(Call(Turn, Access(Ref(c), f.First)))],
            "a slot through the copy, then the copy lent frozen" => [Declare(d, Ref(c)), Run(Call(Turn, Access(Ref(d), f.First))), Run(Call(Look, Ref(d)))],
            _ => [Declare(d, Ref(c)), Run(Call(count, Access(Ref(d), f.First), Access(Access(Ref(d), second), f.Rpm)))],
        };

        var found = Analyze(statements);

        Assert.True(found.Count == 0, string.Join(" | ", found.Select(diagnostic => diagnostic.Message)));
    }

    [Theory]
    [InlineData("the slot first", "MIST0234")]
    [InlineData("the whole first", "MIST0229")]
    [InlineData("the slot first, the whole lent borrowed", "MIST0234")]
    public void ASlotOfAFieldAndItsHolderTakenThroughALeaseCopyInOneCallConflictAsThroughTheRoot(string order, string expected)
    {
        var c = Bound(Parameter("c", f.Rig, OwnershipKind.Borrowed));
        var d = Local("d", f.Rig, infers: true);
        var slotThenWhole = Static("Peek", f.Void, Parameter("e", f.Engine, OwnershipKind.Borrowed, isRef: true), Parameter("r", f.Rig, OwnershipKind.Frozen));
        var wholeThenSlot = Static("Keep", f.Void, Parameter("r", f.Rig, OwnershipKind.Frozen), Parameter("e", f.Engine, OwnershipKind.Borrowed, isRef: true));
        var slotThenBorrowed = Static("Change", f.Void, Parameter("e", f.Engine, OwnershipKind.Borrowed, isRef: true), Parameter("r", f.Rig, OwnershipKind.Borrowed));
        var call = order switch
        {
            "the slot first" => Call(slotThenWhole, Access(Ref(d), f.First), Ref(d, 37)),
            "the whole first" => Call(wholeThenSlot, Ref(d), Access(Ref(d), f.First, 37)),
            _ => Call(slotThenBorrowed, Access(Ref(d), f.First), Ref(d, 37)),
        };

        var found = Analyze(Declare(d, Ref(c)), Run(call));

        Assert.Equal([(expected, 37)], found.Select(diagnostic => (diagnostic.Number.Value, Assert.IsType<SourceRange>(diagnostic.Location).Offset)));
    }

    [Fact]
    public void ASlotThroughALeaseCopyWhileAFrozenLeaseTakenFromItIsPassedIsRefusedAtTheSlot()
    {
        var c = Bound(Parameter("c", f.Rig, OwnershipKind.Borrowed));
        var d = Local("d", f.Rig, infers: true);
        var frozen = Local("fz", f.Rig, OwnershipKind.Frozen);
        var peek = Static("Peek", f.Void, Parameter("e", f.Engine, OwnershipKind.Borrowed, isRef: true), Parameter("r", f.Rig, OwnershipKind.Frozen));

        var found = Analyze(Declare(d, Ref(c)), Declare(frozen, Ref(d)), Run(Call(peek, Access(Ref(d), f.First, 37), Ref(frozen))));

        Assert.Equal([("MIST0229", 37)], found.Select(diagnostic => (diagnostic.Number.Value, Assert.IsType<SourceRange>(diagnostic.Location).Offset)));
    }

    private Method Turn => Static("Turn", f.Void, Parameter("e", f.Engine, OwnershipKind.Borrowed, isRef: true));

    private Method Look => Static("Look", f.Void, Parameter("r", f.Rig, OwnershipKind.Frozen));

    private Method Steal => Static("Steal", f.Void, Parameter("r", f.Rig, OwnershipKind.Borrowed));

    private IReadOnlyList<Diagnostic> Analyze(params Statement[] statements)
    {
        var body = HandBuiltModel.Block(statements);
        FlowGraphs.Shared.Register(body);
        return f.Model.Analyze(new OwnershipAnalyzer(), body);
    }

    private static InvocationExpression Call(Method method, params Expression[] arguments)
    {
        return new InvocationExpression(
            HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), method), arguments, method.ReturnType, method,
            [.. method.ParametersList.Select(parameter => parameter.Type)]);
    }
}