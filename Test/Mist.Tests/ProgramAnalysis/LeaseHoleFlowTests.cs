using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.OwnedSlotFragments;

namespace Mist.Tests.ProgramAnalysis;

/// <summary>
/// Uses of a lender while its lease is outstanding, over hand-built bodies: a use inside a loop is reported as a use outside
/// one is, a write of a field of a lent struct is a write of the struct, and a location an async member holds in a cell stays
/// lent until the task the call made completes, wherever that task is held. A use reported on every path into a join is not
/// reported again after it.
/// </summary>
[Trait("Tier", "2")]
public sealed class LeaseHoleFlowTests
{
    private readonly PendingTaskFragments p = new();
    private readonly StructType gauge;
    private readonly Field n;
    private readonly Method punch;
    private readonly Method swap;

    public LeaseHoleFlowTests()
    {
        gauge = HandBuiltModel.OwnedStruct("Gauge");
        gauge.Modifiers = gauge.Modifiers with { Discipline = SubstructuralDiscipline.Linear };
        n = Hold(gauge, "N", f.Int32);
        punch = f.Method(gauge, "Punch", ThisTier.Borrowed);
        swap = PendingTaskFragments.Async("Swap", p.Task, PendingTaskFragments.Tiered("g", gauge, OwnershipKind.Borrowed));
    }

    private OwnedSlotFragments f => p.Owned;

    [Theory]
    [InlineData("a read inside a loop", 1)]
    [InlineData("two reads inside a loop", 2)]
    [InlineData("a read inside a for loop", 1)]
    [InlineData("a read outside a loop", 1)]
    [InlineData("a read on one branch and after it", 2)]
    [InlineData("a read on both branches and after them", 3)]
    [InlineData("a loop after the lease's block", 0)]
    public void AReadOfABorrowedLenderIsReportedInsideALoopAsOutsideOne(string shape, int reports)
    {
        var h = Local("h", f.Engine, OwnershipKind.Owned);
        var b = Local("b", f.Engine, OwnershipKind.Borrowed);
        Statement read = Run(Access(Ref(h, 37), f.Rpm));
        Statement lease = Declare(b, Ref(h));
        Statement bump = Run(CallOn(Ref(b), f.Rev));
        Statement[] statements = shape switch
        {
            "a read inside a loop" => [lease, new WhileStatement(Condition(), HandBuiltModel.Block(read)), bump],
            "two reads inside a loop" => [lease, new WhileStatement(Condition(), HandBuiltModel.Block(read, Run(Access(Ref(h, 41), f.Rpm)))), bump],
            "a read inside a for loop" => [lease, new ForStatement(null, Condition(), null, HandBuiltModel.Block(read)), bump],
            "a read outside a loop" => [lease, read, bump],
            "a read on one branch and after it" => [lease, new IfStatement(Condition(), HandBuiltModel.Block(read), null), Run(Access(Ref(h, 37), f.Rpm)), bump],
            "a read on both branches and after them" =>
                [lease, new IfStatement(Condition(), HandBuiltModel.Block(read), HandBuiltModel.Block(Run(Access(Ref(h, 37), f.Rpm)))), Run(Access(Ref(h, 37), f.Rpm)), bump],
            _ => [HandBuiltModel.Block(lease, bump), new WhileStatement(Condition(), HandBuiltModel.Block(read))],
        };

        AssertLeaseAt37(Flow([Declare(h, New(f.Engine)), .. statements]), reports, "access");
    }

    [Theory]
    [InlineData("a field write", "mutate")]
    [InlineData("a field write and a read after it", "mutate")]
    [InlineData("a compound field write", "mutate")]
    [InlineData("a field write of a class lender", "access")]
    public void AWriteOfAFieldOfABorrowedLenderIsReportedAndSoIsEachLaterUse(string shape, string verb)
    {
        var lender = shape.EndsWith("class lender", StringComparison.Ordinal);
        var t = Local("t", lender ? f.Engine : gauge, lender ? OwnershipKind.Owned : OwnershipKind.Unrestricted);
        var b = Local("b", t.Type, OwnershipKind.Borrowed);
        var field = lender ? f.Rpm : n;
        Expression written = Access(Ref(t, 37), field);
        Statement write = shape == "a compound field write"
            ? Run(new CompoundAssignmentExpression(HandBuiltModel.Node(), written, BinaryOperatorKind.Add, Five(), f.Int32, null, IncrementForm.None))
            : Run(Assign(written, Five()));
        Statement[] after = shape == "a field write and a read after it" ? [Run(Access(Ref(t, 41), field))] : [];

        AssertLeaseAt37(Flow([Declare(t, New(t.Type)), Declare(b, Ref(t)), write, Run(CallOn(Ref(b), lender ? f.Rev : punch)), .. after]), 1 + after.Length, verb);
    }

    [Fact]
    public void AFieldOfALinearStructWrittenBeforeItIsLentIsAdmitted()
    {
        var t = Local("t", gauge);
        var b = Local("b", gauge, OwnershipKind.Borrowed);

        Assert.Empty(Flow(Declare(t, New(gauge)), Run(Assign(Access(Ref(t), n), Five())), HandBuiltModel.Block(Declare(b, Ref(t)), Run(CallOn(Ref(b), punch)))));
    }

    [Theory]
    [InlineData("a field written while a copy of it is read later", 1)]
    [InlineData("a field written after the copy's last read", 0)]
    public void AWriteOfAFieldOfAStructUnderACopiedLeaseIsAWriteOfTheStruct(string shape, int reports)
    {
        var t = Local("t", gauge, OwnershipKind.Owned);
        var b = Local("b", gauge, infers: true);
        Statement written = Run(Assign(Access(Ref(t, 37), n), Five()));
        Statement read = Run(Access(Ref(b), n));
        Statement[] statements = shape.EndsWith("read later", StringComparison.Ordinal) ? [written, read] : [read, written];

        AssertLeaseAt37(Flow([Declare(t, New(gauge)), Declare(b, Ref(t)), .. statements]), reports, "mutate");
    }

    [Theory]
    [InlineData("a suppressed call written to before it is awaited", 1)]
    [InlineData("a suppressed call awaited before the write", 0)]
    [InlineData("an async block written to before it is awaited", 1)]
    [InlineData("an async block awaited before the write", 0)]
    public void ALocationLentToACellByASuppressedCallOrAnAsyncBlockStaysLentUntilItsTaskCompletes(string shape, int reports)
    {
        var t = Local("t", gauge);
        var j = Local("j", p.Task);
        Expression task = shape.StartsWith("a suppressed call", StringComparison.Ordinal)
            ? new AsyncExpression(HandBuiltModel.Node(), Lend(Ref(t)), p.Task, isLift: false)
            : new AsyncBlockExpression(HandBuiltModel.Node(), HandBuiltModel.Block(Run(p.Await(Lend(Ref(t))))), p.Task, isValueTask: false);
        Statement awaited = Run(p.Await(Ref(j)));
        Statement written = Run(Assign(Access(Ref(t, 37), n), Five()));
        Statement[] statements = reports == 1 ? [written, awaited] : [awaited, written];

        AssertLeaseAt37(Flow([Declare(t, New(gauge)), Declare(j, task), .. statements]), reports, "mutate");
    }

    [Theory]
    [InlineData("a field written while the task is held", 1)]
    [InlineData("lent again in a loop while the task is held", 2)]
    [InlineData("read while a discarded task runs", 1)]
    [InlineData("used after the held task is awaited", 0)]
    [InlineData("lent in a loop and awaited each time", 0)]
    public void ALocationLentToACellStaysLentUntilItsTaskCompletes(string shape, int reports)
    {
        var t = Local("t", gauge);
        var j = Local("j", p.Task);
        Statement awaited = Run(p.Await(Ref(j)));
        Statement written = Run(Assign(Access(Ref(t, 37), n), Five()));
        Statement[] statements = shape switch
        {
            "a field written while the task is held" => [Declare(j, Lend(Ref(t))), written, awaited],
            "lent again in a loop while the task is held" =>
                [Declare(j, Lend(Ref(t))), new WhileStatement(Condition(), HandBuiltModel.Block(Run(Assign(Ref(j), Lend(Ref(t, 37)))))), awaited],
            "read while a discarded task runs" => [Run(Lend(Ref(t))), Run(Access(Ref(t, 37), n))],
            "used after the held task is awaited" => [Declare(j, Lend(Ref(t))), awaited, written],
            _ => [new WhileStatement(Condition(), HandBuiltModel.Block(Declare(j, Lend(Ref(t))), awaited)), written],
        };

        AssertLeaseAt37(Flow([Declare(t, New(gauge)), .. statements]), reports, shape.StartsWith("a field", StringComparison.Ordinal) ? "mutate" : "access");
    }

    [Theory]
    [InlineData("lent borrowed while the lease is read later", "MIST0229")]
    [InlineData("lent borrowed after the lease's last use in its block", "MIST0229")]
    [InlineData("lent borrowed while a lease of a borrowed parameter is read later", "MIST0229")]
    [InlineData("lent frozen while the lease is read later", null)]
    [InlineData("lent borrowed after the lease's block", null)]
    [InlineData("lent borrowed beside a view inferred from its uses", null)]
    public void AFrozenLeaseRefusesItsLenderLentBorrowedByACall(string shape, string? expected)
    {
        var x = Local("x", f.Engine, OwnershipKind.Owned);
        var c = Bound(Parameter("c", f.Engine, OwnershipKind.Borrowed));
        var frozen = Local("fz", f.Engine, OwnershipKind.Frozen);
        var d = Local("d", f.Engine, infers: true);
        var tune = Static("Tune", f.Void, Parameter("e", f.Engine, OwnershipKind.Borrowed));
        var peek = Static("Peek", f.Void, Parameter("e", f.Engine, OwnershipKind.Frozen));
        Statement read = Run(Access(Ref(frozen), f.Rpm));
        Statement[] statements = shape switch
        {
            "lent borrowed while the lease is read later" => [Declare(x, New(f.Engine)), Declare(frozen, Ref(x)), Run(Invoke(tune, Ref(x, 37))), read],
            "lent borrowed after the lease's last use in its block" => [Declare(x, New(f.Engine)), Declare(frozen, Ref(x)), read, Run(Invoke(tune, Ref(x, 37)))],
            "lent borrowed while a lease of a borrowed parameter is read later" => [Declare(frozen, Ref(c)), Run(Invoke(tune, Ref(c, 37))), read],
            "lent frozen while the lease is read later" => [Declare(x, New(f.Engine)), Declare(frozen, Ref(x)), Run(Invoke(peek, Ref(x, 37))), read],
            "lent borrowed after the lease's block" => [Declare(x, New(f.Engine)), HandBuiltModel.Block(Declare(frozen, Ref(x)), read), Run(Invoke(tune, Ref(x, 37)))],
            _ => [Declare(x, New(f.Engine)), Declare(d, Ref(x)), Run(Access(Ref(d), f.Rpm)), Run(Invoke(tune, Ref(x, 37))), Run(Access(Ref(d), f.Rpm))],
        };

        var found = Flow(statements);

        Assert.Equal(expected is null ? [] : [(expected, 37)], found.Select(diagnostic => (diagnostic.Number.Value, Assert.IsType<SourceRange>(diagnostic.Location).Offset)));
    }

    [Theory]
    [InlineData("a frozen local read after the block", "MIST0227")]
    [InlineData("a borrowed local written after the block", "MIST0227")]
    [InlineData("a frozen parameter read after the block", "MIST0227")]
    [InlineData("a frozen local read after the loop that points it", "MIST0227")]
    [InlineData("an inferred copy read after the block", "MIST0227")]
    [InlineData("a frozen local read inside the block only", null)]
    [InlineData("a frozen local pointed at a live owner after the block", null)]
    [InlineData("a frozen local pointed and read in each iteration", null)]
    [InlineData("a frozen local pointed at an owner whose type has no scope-exit Drop", null)]
    [InlineData("an inferred copy read inside the block only", null)]
    public void ALeasePointedAtAnOwnerItsBlockDropsHoldsADroppedValueAfterTheBlock(string shape, string? expected)
    {
        var ticket = Class("Stub", new MemberModifiers { Discipline = SubstructuralDiscipline.Linear });
        var id = Hold(ticket, "Id", f.Int32);
        var type = shape.Contains("no scope-exit Drop", StringComparison.Ordinal) ? f.Engine : ticket;
        var field = type == ticket ? id : f.Rpm;
        var t = Local("t", type, OwnershipKind.Owned);
        var other = Local("u", type, OwnershipKind.Owned);
        var c = Local("c", type, OwnershipKind.Owned);
        var lease = shape switch
        {
            "a borrowed local written after the block" => Local("o", type, OwnershipKind.Borrowed),
            "a frozen parameter read after the block" => Bound(Parameter("o", type, OwnershipKind.Frozen)),
            "an inferred copy read after the block" or "an inferred copy read inside the block only" => Local("o", type, infers: true),
            _ => Local("o", type, OwnershipKind.Frozen),
        };
        Statement point = Run(Assign(Ref(lease), Ref(c)));
        Statement after = shape == "a borrowed local written after the block"
            ? Run(Assign(Access(Ref(lease, 37), field), HandBuiltModel.Literal(f.Int32, 5L)))
            : Run(Access(Ref(lease, 37), field));
        List<Statement> statements = [Declare(t, New(type)), Declare(other, New(type))];
        if(lease.Parameter is null)
        {
            statements.Add(Declare(lease, Ref(t)));
        }

        statements.AddRange(shape switch
        {
            "a frozen local read after the loop that points it" => [new WhileStatement(Condition(), HandBuiltModel.Block(Declare(c, New(type)), point)), after],
            "a frozen local read inside the block only" or "an inferred copy read inside the block only" => [HandBuiltModel.Block(Declare(c, New(type)), point, after)],
            "a frozen local pointed at a live owner after the block" => [HandBuiltModel.Block(Declare(c, New(type)), point), Run(Assign(Ref(lease), Ref(other))), after],
            "a frozen local pointed and read in each iteration" => [new WhileStatement(Condition(), HandBuiltModel.Block(Declare(c, New(type)), point, after))],
            _ => [HandBuiltModel.Block(Declare(c, New(type)), point), after],
        });

        var found = Flow([.. statements]);

        Assert.Equal(expected is null ? [] : [(expected, 37)], found.Select(diagnostic => (diagnostic.Number.Value, Assert.IsType<SourceRange>(diagnostic.Location).Offset)));
    }

    private static InvocationExpression Invoke(Method method, params Expression[] arguments)
    {
        return new InvocationExpression(
            HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), method), arguments, method.ReturnType, method,
            [.. method.ParametersList.Select(parameter => parameter.Type)]);
    }

    private InvocationExpression Lend(Expression lent)
    {
        return PendingTaskFragments.Invoke(swap, inAsync: true, lent);
    }

    private LiteralExpression Five()
    {
        return new LiteralExpression(HandBuiltModel.Node(), 5L, f.Int32);
    }

    private LocalReferenceExpression Condition()
    {
        return Ref(Local("c", f.Int32));
    }

    private IReadOnlyList<Diagnostic> Flow(params Statement[] statements)
    {
        return f.Model.Analyze(new OwnershipAnalyzer(), HandBuiltModel.Block(statements));
    }

    private static void AssertLeaseAt37(IReadOnlyList<Diagnostic> found, int reports, string verb)
    {
        Assert.Equal(reports, found.Count);
        Assert.All(found, lease => Assert.Equal("MIST0229", lease.Number.Value));
        if(found.Count > 0)
        {
            Assert.Equal(37, Assert.IsType<SourceRange>(found[0].Location).Offset);
            Assert.StartsWith($"Cannot {verb} ", found[0].Message, StringComparison.Ordinal);
        }
    }
}