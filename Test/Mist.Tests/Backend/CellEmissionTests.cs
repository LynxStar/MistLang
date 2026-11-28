using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.Backend;

/// <summary>
/// How C# carries what an async member takes by location (<see cref="CellEmitter"/>): a cell parameter, read through its
/// value and forwarded as itself; a lend into a cell written back when the task ends where the location can be captured, and
/// through a <c>ref</c> after completing the task at the call where it cannot; each class reference a lent field is reached
/// through, and each array and index a lent element is reached through, held once; a value made for the lend completed at
/// the call; a struct receiver changed by an async member lent to a static member's cell, spelled over the struct that emits
/// the member, and an extension member's receiver taken as its cell.
/// </summary>
public sealed class CellEmissionTests
{
    private static readonly CloneDerivation Clones = new([]);
    private readonly LifetimeFragments f = new();
    private readonly StructType ticket = Linear("Ticket");
    private readonly Parameter count;
    private readonly Method fill;

    public CellEmissionTests()
    {
        count = new Parameter("n", ticket, new ParameterModifier(false, true, OwnershipKind.Unrestricted, ByRefDirection.Ref)) { DeclarationNode = DeclarationFragments.At<ParameterNode>(0) };
        fill = new Method("Fill", f.Task, [count], new MemberModifiers { IsStatic = true, IsAsync = true }) { DeclaringType = f.Sink };
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("public static System.Runtime.CompilerServices.StrongBox<T> Lend<T>(T value, out System.Runtime.CompilerServices.StrongBox<T> cell) { cell = new System.Runtime.CompilerServices.StrongBox<T>(value); return cell; }")]
    [InlineData("public static T Hold<T>(T value, out T held) { held = value; return value; }")]
    [InlineData("public static T Then<A, T>(A first, T value) { _ = first; return value; }")]
    [InlineData("public static R Back<R, T>(R completed, System.Runtime.CompilerServices.StrongBox<T> cell, ref T slot) { slot = cell.Value!; return completed; }")]
    [InlineData("public static async System.Threading.Tasks.Task WriteBack<T>(System.Threading.Tasks.Task task, System.Runtime.CompilerServices.StrongBox<T> cell, System.Action<T> back) { try { await task; } finally { back(cell.Value!); } }")]
    [InlineData("public static async System.Threading.Tasks.Task<R> WriteBack<R, T>(System.Threading.Tasks.Task<R> task, System.Runtime.CompilerServices.StrongBox<T> cell, System.Action<T> back) { try { return await task; } finally { back(cell.Value!); } }")]
    public void TheCellRuntimeLendsPinsAndWritesBack(string helper)
    {
        var writer = new CSharpWriter();
        CellEmitter.Emit(writer);

        Assert.Contains(helper, writer.ToString(), StringComparison.Ordinal);
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData(true, "System.Runtime.CompilerServices.StrongBox<Ticket> n", "")]
    [InlineData(false, "ref Ticket n", "ref ")]
    public void AnAsyncMemberTakesARefParameterAsACell(bool asynchronous, string declared, string passed)
    {
        var method = new Method("Fill", f.Task, [count], new MemberModifiers { IsStatic = true, IsAsync = asynchronous });

        using var pending = PendingTasks.Enter([method], [], Clones);

        Assert.Equal(declared, ParameterEmitter.Emit([count], new DiagnosticBag()));
        Assert.Equal(passed, ArgumentKeywords.For(count));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void ALocationAnAsyncContextLendsIsWrittenBackWhenTheTaskEnds()
    {
        var n = f.Local("n", ticket);
        var body = HandBuiltModel.Block(Declare(n, HandBuiltModel.Literal(f.Int32, 1L)), Run(Invoke(fill, Ref(n))));

        using var pending = PendingTasks.Enter([fill], [(body, null)], Clones);

        Assert.Matches(@"MistCells\.WriteBack\(Sink\.Fill\(MistCells\.Lend\(n, out var (__e\d+)\)\), \1, (__e\d+) => n = \2\)", Emitted(body));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void ARefParameterOfASyncBodyIsWrittenBackThroughTheRefAfterTheTaskCompletesAtTheCall()
    {
        var own = new Parameter("n", ticket, count.Modifier) { DeclarationNode = DeclarationFragments.At<ParameterNode>(0) };
        var method = new Method("Sync", f.Void, [own], new MemberModifiers { IsStatic = true })
        {
            DeclaringType = f.Sink,
            Body = HandBuiltModel.Block(Run(Invoke(fill, Ref(own)))),
            DeclarationNode = HandBuiltModel.Node(),
        };

        using var pending = PendingTasks.Enter([fill, method], [(method.Body!, null)], Clones);

        Assert.Matches(@"MistCells\.Back\(MistTasks\.Settle\(Sink\.Fill\(MistCells\.Lend\(n, out var (__e\d+)\)\)\), \1, ref n\)", EmittedMethod(method));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void ACellParameterIsReadThroughItsValueAndForwardedAsItself()
    {
        var own = new Parameter("n", ticket, count.Modifier) { DeclarationNode = DeclarationFragments.At<ParameterNode>(0) };
        var n = Ref(own);
        var method = new Method("Go", f.Task, [own], new MemberModifiers { IsStatic = true, IsAsync = true })
        {
            DeclaringType = f.Sink,
            Body = HandBuiltModel.Block(Run(new AssignmentExpression(HandBuiltModel.Node(), n, HandBuiltModel.Literal(f.Int32, 5L), f.Int32)), Run(Invoke(fill, new LocalReferenceExpression(HandBuiltModel.Node(), n.Local)))),
            DeclarationNode = HandBuiltModel.Node(),
        };

        using var pending = PendingTasks.Enter([fill, method], [(method.Body!, null)], Clones);
        var emitted = EmittedMethod(method);

        Assert.Contains("n.Value = 5;", emitted, StringComparison.Ordinal);
        Assert.Contains("Sink.Fill(n)", emitted, StringComparison.Ordinal);
        Assert.DoesNotContain("MistCells", emitted, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void TheClassReferenceALentFieldIsReachedThroughIsHeldWhereTheCallLends()
    {
        var box = HandBuiltModel.Class("Box");
        var value = new Field("V", ticket, OwnershipKind.Unrestricted, default) { DeclaringType = box };
        box.FieldsList.Add(value);
        var b = f.Local("b", box);
        var field = new MemberAccessExpression(HandBuiltModel.Node(), Ref(b), "V", ticket, member: new FieldResult(value, box, []));
        var body = HandBuiltModel.Block(Declare(b, null), Run(Invoke(fill, field)));

        using var pending = PendingTasks.Enter([fill], [(body, null)], Clones);

        Assert.Matches(
            @"MistCells\.Lend\(MistCells\.Then\(MistCells\.Hold\(b, out var (__e\d+)\), \1\.V\), out var (__e\d+)\)\), \2, (__e\d+) => \1\.V = \3\)",
            Emitted(body));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AStructReceiverAnAsyncMemberChangesIsLentToTheCellOfAStaticMember()
    {
        var gauge = Linear("Gauge");
        var reading = new Field("N", f.Int32, OwnershipKind.Unrestricted, default) { DeclaringType = gauge };
        gauge.FieldsList.Add(reading);
        var write = new AssignmentExpression(HandBuiltModel.Node(), new FieldReferenceExpression(HandBuiltModel.Node(), reading), HandBuiltModel.Literal(f.Int32, 2L), f.Int32);
        var tick = new Method("Tick", f.Task, [], new MemberModifiers { Accessibility = Accessibility.Public, IsAsync = true })
        {
            DeclaringType = gauge,
            DeclaredThisTier = ThisTier.Borrowed,
            Body = HandBuiltModel.Block(Run(write)),
            DeclarationNode = HandBuiltModel.Node(),
        };
        gauge.MethodsList.Add(tick);
        var g = f.Local("g", gauge);
        var call = new InvocationExpression(HandBuiltModel.Node(), new MemberAccessExpression(HandBuiltModel.Node(), Ref(g), "Tick", f.Task), [], f.Task, tick, []) { InAsyncContext = true };
        var body = HandBuiltModel.Block(Declare(g, null), Run(call));

        using var pending = PendingTasks.Enter([tick], [(body, null)], Clones);
        var declared = new CSharpWriter();
        MethodEmitter.Emit(tick, emitReadonly: false, declared, new DiagnosticBag(), gauge);

        Assert.True(PendingTasks.CellsThis(tick));
        Assert.Contains("static async", declared.ToString(), StringComparison.Ordinal);
        Assert.Contains("Tick(System.Runtime.CompilerServices.StrongBox<Gauge> @this)", declared.ToString(), StringComparison.Ordinal);
        Assert.Contains("@this.Value.N = 2;", declared.ToString(), StringComparison.Ordinal);
        Assert.Matches(@"MistCells\.WriteBack\(Gauge\.Tick\(MistCells\.Lend\(g, out var (__e\d+)\)\), \1, (__e\d+) => g = \2\)", Emitted(body));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AnInheritedMemberHoldingItsReceiverInACellIsSpelledOverTheStructThatEmitsIt()
    {
        var gauge = Linear("Gauge");
        var tick = new Method("Tick", f.Task, [], new MemberModifiers { Accessibility = Accessibility.Public, IsAsync = true })
        {
            DeclaringType = gauge,
            DeclaredThisTier = ThisTier.Borrowed,
            Body = HandBuiltModel.Block(),
        };
        gauge.MethodsList.Add(tick);

        using var pending = PendingTasks.Enter([tick], [], Clones);
        var declared = new CSharpWriter();
        MethodEmitter.Emit(tick, emitReadonly: false, declared, new DiagnosticBag(), Linear("Derived"));

        Assert.Contains("Tick(System.Runtime.CompilerServices.StrongBox<Derived> @this)", declared.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AnExtensionMemberHoldingItsReceiverInACellTakesTheCellAsItsReceiver()
    {
        var gauge = Linear("Gauge");
        var reading = new Field("N", f.Int32, OwnershipKind.Unrestricted, default) { DeclaringType = gauge };
        gauge.FieldsList.Add(reading);
        var block = new ExtensionBlock("self", "Probe", new Scope(null), new ExtensionBlockDeclarationNode())
        {
            CarrierName = "GaugeExtensions",
            ResolvedReceiverType = gauge,
            Receiver = new LocalVariable("self", gauge) { IsReceiver = true },
        };
        var field = new MemberAccessExpression(HandBuiltModel.Node(), Ref(block.Receiver), "N", f.Int32, member: new FieldResult(reading, gauge, []));
        var tick = new Method("Tick", f.Task, [], new MemberModifiers { Accessibility = Accessibility.Public, IsAsync = true })
        {
            DeclaringBlock = block,
            DeclaredThisTier = ThisTier.Borrowed,
            Body = HandBuiltModel.Block(Run(new AssignmentExpression(HandBuiltModel.Node(), field, HandBuiltModel.Literal(f.Int32, 2L), f.Int32))),
        };
        block.MethodsList.Add(tick);

        using var pending = PendingTasks.Enter([tick], [], Clones);
        var writer = new CSharpWriter();
        var any = false;
        BodyEmitter.ResetTemporaries();
        ExtensionBlockEmitter.Emit(block, writer, new DiagnosticBag(), ref any);

        Assert.Contains("Tick(this System.Runtime.CompilerServices.StrongBox<Gauge> self)", writer.ToString(), StringComparison.Ordinal);
        Assert.Contains("self.Value.N = 2;", writer.ToString(), StringComparison.Ordinal);
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(false, @"MistCells\.Back\(MistTasks\.Settle\(Sink\.Punch\(MistCells\.Lend\(MistOwnership\.Lent\(ref (__e\d+), new Ticket\(\)\), out var (__e\d+)\)\)\), \2, ref \1\)")]
    [InlineData(true, @"MistCells\.Back\(\(await MistTasks\.SettleAsync\(Sink\.Punch\(MistCells\.Lend\(MistOwnership\.Lent\(ref (__e\d+), new Ticket\(\)\), out var (__e\d+)\)\)\)\), \2, ref \1\)")]
    public void AValueMadeForALendToACellCompletesItsTaskAtTheCall(bool inAsync, string expected)
    {
        var lent = new Parameter("t", ticket, new ParameterModifier(false, false, OwnershipKind.Borrowed)) { DeclarationNode = DeclarationFragments.At<ParameterNode>(0) };
        var punch = new Method("Punch", f.Task, [lent], new MemberModifiers { IsStatic = true, IsAsync = true }) { DeclaringType = f.Sink };
        var made = new NewExpression(HandBuiltModel.Node(), ticket, [], constructor: null, initializer: [], parameterTypes: null);
        var call = f.Call(punch, made);
        var method = new Method("Make", f.Task, [], new MemberModifiers { IsStatic = inAsync, IsAsync = inAsync })
        {
            DeclaringType = inAsync ? f.Sink : Linear("Holder"),
            Body = HandBuiltModel.Block(Run(new InvocationExpression(call.Node, call.Receiver, call.Arguments, call.Type, punch, call.ParameterTypes) { InAsyncContext = inAsync })),
            DeclarationNode = HandBuiltModel.Node(),
        };

        using var pending = PendingTasks.Enter([punch, method], [(method.Body!, null)], Clones);

        Assert.Matches(expected, EmittedMethod(method));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void TheArrayAndTheIndexOfALentElementAreHeldWhereTheCallLends()
    {
        var xs = f.Local("xs", f.Sink);
        var i = f.Local("i", f.Int32);
        var element = new IndexExpression(HandBuiltModel.Node(), Ref(xs), Ref(i), ticket);
        var body = HandBuiltModel.Block(Declare(xs, null), Declare(i, HandBuiltModel.Literal(f.Int32, 0L)), Run(Invoke(fill, element)));

        using var pending = PendingTasks.Enter([fill], [(body, null)], Clones);

        Assert.Matches(
            @"MistCells\.Lend\(MistCells\.Then\(MistCells\.Hold\(xs, out var (__e\d+)\), MistCells\.Then\(MistCells\.Hold\(i, out var (__e\d+)\), \1\[\2\]\)\), out var (__e\d+)\)\), \3, (__e\d+) => \1\[\2\] = \4\)",
            Emitted(body));
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData(ThisTier.Borrowed, false)]
    [InlineData(ThisTier.Frozen, true)]
    public void AMemberTakingItsReceiverByLocationCompletesItsTasksWithoutAnAwait(ThisTier tier, bool awaits)
    {
        var ticket = HandBuiltModel.OwnedStruct("Ticket");
        ticket.Modifiers = ticket.Modifiers with { Discipline = SubstructuralDiscipline.Linear };
        var block = new ExtensionBlock("self", "Probe", new Scope(null), null)
        {
            ResolvedReceiverType = ticket,
            Receiver = new LocalVariable("self", ticket) { IsReceiver = true },
        };
        var punch = new Method("Punch", f.Void, [], DeclarationFragments.Public)
        {
            DeclaringBlock = block,
            DeclaredThisTier = tier,
            Body = HandBuiltModel.Block(),
        };
        block.MethodsList.Add(punch);

        Assert.Equal(awaits, TaskReleases.CanAwait(punch));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(true)]
    [InlineData(false)]
    public void ALocalFunctionTakingAStructsReceiverIsNeverPromoted(bool reachesThis)
    {
        var model = new HandBuiltModel();
        var gauge = HandBuiltModel.OwnedStruct("Gauge");
        var reading = new Field("N", f.Int32, OwnershipKind.Unrestricted, default) { DeclaringType = gauge };
        gauge.FieldsList.Add(reading);
        Statement reads = reachesThis ? Run(new FieldReferenceExpression(HandBuiltModel.Node(), reading)) : Run(HandBuiltModel.Literal(f.Int32, 1L));
        var inner = new Method("Inner", f.Void, [], default) { Body = HandBuiltModel.Block(reads) };
        var spin = new Method("Spin", f.Void, [], DeclarationFragments.Public)
        {
            DeclaringType = gauge,
            Body = HandBuiltModel.Block(new LocalFunctionStatement(inner, [])),
        };
        gauge.MethodsList.Add(spin);
        var unit = new CompilationUnit { SourcePath = "hand-built.mist" };
        unit.Types.Add(gauge);
        model.Model.AddSelfAssembly("Probe").CompilationUnits.Add(unit);
        model.Model.TaskDrops.RecordDrop(inner);

        using var promotion = AsyncPromotion.Enter(model.Model);

        Assert.Equal(reachesThis, AsyncPromotion.TakesReceiver(inner));
        Assert.Equal(!reachesThis, AsyncPromotion.IsPromoted(inner));
    }

    private static StructType Linear(string name)
    {
        var type = HandBuiltModel.OwnedStruct(name);
        type.Modifiers = type.Modifiers with { Discipline = SubstructuralDiscipline.Linear };
        return type;
    }

    private InvocationExpression Invoke(Method method, params Expression[] arguments)
    {
        var call = f.Call(method, arguments);
        return new InvocationExpression(call.Node, call.Receiver, call.Arguments, call.Type, method, call.ParameterTypes) { InAsyncContext = true };
    }
}