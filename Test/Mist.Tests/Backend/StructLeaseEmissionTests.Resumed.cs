using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.CloneFragments;

namespace Mist.Tests.Backend;

public sealed partial class StructLeaseEmissionTests
{
    [Theory]
    [InlineData(false, "new Chit()")]
    [InlineData(true, "Make()")]
    public void AComputedLenderBecomesAValueLocalEvenWithALaterAwait(bool call, string expected)
    {
        var structure = Affine();
        var lease = Binding(structure);
        Expression value = call ? Call(Static("Make", structure), null, 0)
            : new NewExpression(HandBuiltModel.Node(), structure, [], null, [], []);
        var body = HandBuiltModel.Block(new LocalDeclarationStatement(lease, value), EmitAwait(), Return(Access(Ref(lease), IntegerField(structure))));

        var (code, diagnostics) = Emit(body, Tiers(lease, Holder.Borrowed));

        Assert.Empty(diagnostics);
        Assert.Contains($"Chit lease = {expected};\nawait pending;", code, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false, "local")]
    [InlineData(true, "local")]
    [InlineData(false, "switch")]
    [InlineData(false, "coalesce")]
    [InlineData(false, "mixed coalesce")]
    [InlineData(false, "assignment")]
    public void ALocationLeaseWithALaterAwaitRequiresAReusableLender(bool promoted, string sourceKind)
    {
        var structure = Affine();
        var lease = Binding(structure);
        var lender = Ref(new LocalVariable("lender", structure));
        var source = sourceKind switch
        {
            "local" => (Expression)lender,
            "switch" => Select(Ref(new LocalVariable("first", model.Type("Boolean"))), lender, Ref(new LocalVariable("other", structure))),
            "coalesce" => Coalesce(lender),
            "mixed coalesce" => Coalesce(Call(Static("Make", structure), null, 0)),
            "assignment" => new AssignmentExpression(HandBuiltModel.Node(), lender, Call(Static("Make", structure), null, 0), structure),
            _ => throw new ArgumentOutOfRangeException(nameof(sourceKind)),
        };
        var declaration = new LocalDeclarationStatement(lease, source);
        var following = Static("Next", model.Type("Int32"));
        model.Model.TaskDrops.RecordDrop(following);
        var wait = promoted ? new ExpressionStatement(Call(following, null, 10)) : EmitAwait();
        var body = HandBuiltModel.Block(declaration, wait, Return(Access(Ref(lease), IntegerField(structure))));

        using var promotion = AsyncPromotion.Enter(model.Model);
        var (code, diagnostics) = Emit(body, Tiers(lease, Holder.Borrowed));

        Assert.Contains(promoted ? "await Next();" : "await pending;", code, StringComparison.Ordinal);
        if(sourceKind == "local")
        {
            Assert.Empty(diagnostics);
            Assert.Contains("return lender.N;", code, StringComparison.Ordinal);
            Assert.DoesNotContain("Chit lease", code, StringComparison.Ordinal);
            return;
        }

        var refusal = Assert.Single(diagnostics);
        Assert.Equal("MIST0581", refusal.Number.Value);
        Assert.Equal(DiagnosticCategory.Bck, refusal.Descriptor.Category);
        Assert.Equal(new EnumValue(LenderReason), refusal.Arguments[1]);
        Assert.Equal(3, Assert.IsType<SourceRange>(refusal.Location).Offset);
    }

    private const string LenderReason = "its lender must be a directly named, unnarrowed, non-stack-only value local with its own storage, not a lease, ref alias, parameter or other indirect location";

    [Theory]
    [InlineData("lease")]
    [InlineData("ref alias")]
    [InlineData("parameter")]
    [InlineData("field")]
    [InlineData("element")]
    public void AResumedLeaseRequiresStorageBelongingToItsLender(string kind)
    {
        var structure = Affine();
        var lease = Binding(structure);
        var box = HandBuiltModel.Class("Box");
        var receiver = Ref(new LocalVariable("box", box));
        var field = new Field("Kept", structure, default, Public) { DeclaringType = box };
        var integer = model.Type("Int32");
        Expression source = kind switch
        {
            "lease" => Ref(new LocalVariable("first", structure) { Ownership = OwnershipKind.Borrowed }),
            "ref alias" => Ref(new LocalVariable("alias", structure) { IsRef = true }),
            "parameter" => Ref(new LocalVariable("g", structure) { Parameter = new Parameter("g", structure) }),
            "field" => Access(receiver, field),
            "element" => new IndexExpression(HandBuiltModel.Node(), receiver, HandBuiltModel.Literal(integer, 0L), structure)
            {
                Indexer = new Indexer(structure, [new Parameter("i", integer)], Public with { IsRef = true }) { DeclaringType = box },
                ParameterType = integer,
            },
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };
        var body = HandBuiltModel.Block(new LocalDeclarationStatement(lease, source), EmitAwait(), Return(Access(Ref(lease), IntegerField(structure))));
        var tiers = Tiers(lease, Holder.Borrowed);
        using var lifetimes = LifetimeLowering.Enter(new LifetimePlan(new Dictionary<LocalVariable, LocalDeclarationStatement>()) { Tiers = tiers });
        var (_, diagnostics) = Emit(body, tiers);

        AssertLeaseReason(diagnostics, LenderReason);
    }

    [Fact]
    public void ANestedFunctionCapturesTheLenderInsteadOfARefLocal()
    {
        var structure = HandBuiltModel.OwnedStruct("Plain");
        var lease = Binding(structure);
        var field = IntegerField(structure);
        var lender = new LocalVariable("lender", structure);
        var nested = new Method("Read", field.Type, [], default) { Body = HandBuiltModel.Block(Return(Access(Ref(lease), field))) };
        var body = HandBuiltModel.Block(new LocalDeclarationStatement(lease, Ref(lender)), new LocalFunctionStatement(nested, []));

        var (code, diagnostics) = Emit(body, Tiers(lease, Holder.Borrowed));

        Assert.Empty(diagnostics);
        Assert.Contains("return lender.N;", code, StringComparison.Ordinal);
        Assert.DoesNotContain("ref Plain lease", code, StringComparison.Ordinal);
    }

    [Fact]
    public void AClosureCapturesTheBorrowedFieldThroughItsReceiver()
    {
        var structure = HandBuiltModel.OwnedStruct("Plain");
        var lease = Binding(structure);
        var box = HandBuiltModel.Class("Box");
        var field = new Field("Kept", structure, default, Public) { DeclaringType = box };
        var source = Access(Ref(new LocalVariable("box", box)), field);
        var body = HandBuiltModel.Block(new LocalDeclarationStatement(lease, source), CaptureWrite(lease, IntegerField(structure)));

        var (code, diagnostics) = Emit(body, Tiers(lease, Holder.Borrowed));

        Assert.Empty(diagnostics);
        Assert.Contains("box.Kept.N = 2;", code);
        Assert.DoesNotContain("ref Plain lease", code);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AClosureAndItsMethodUseOneLocalAndRestoreTheBorrowedParameterOnExit(bool reborrowed)
    {
        var structure = HandBuiltModel.OwnedStruct("Plain");
        var parameter = new Parameter("p", structure, new ParameterModifier(false, false, OwnershipKind.Borrowed));
        var local = new LocalVariable("p", structure) { Parameter = parameter };
        var field = IntegerField(structure);
        var lease = new LocalVariable("lease", structure) { Ownership = OwnershipKind.Borrowed };
        var body = HandBuiltModel.Block(reborrowed
            ? HandBuiltModel.Block(new LocalDeclarationStatement(lease, Ref(local)), CaptureWrite(lease, field))
            : CaptureWrite(local, field), Return(Access(Ref(local), field)));
        var method = new Method("Read", field.Type, [parameter], Public with { IsStatic = true }) { Body = body };
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag(PipelineStage.Backend);
        BodyEmitter.ResetTemporaries();

        BodyEmitter.EmitMethodBody(method, body, writer, diagnostics);

        Assert.Empty(diagnostics.ToImmutableArray());
        var code = writer.ToString().ReplaceLineEndings("\n");
        Assert.Contains("var __e1 = p;\ntry", code);
        Assert.Contains("__e1.N = 2;", code);
        Assert.Contains("return __e1.N;", code);
        Assert.Contains("finally\n{\n    p = __e1;", code);
    }

    [Fact]
    public void AClosureKeepsTheArrayAndIndexSelectedAtBorrowTime()
    {
        var structure = HandBuiltModel.OwnedStruct("Plain");
        var lease = Binding(structure);
        var array = new LocalVariable("items", SizedSequenceTypes.ArrayOf(structure, 2));
        var source = new IndexExpression(HandBuiltModel.Node(), Ref(array), Ref(new LocalVariable("i", model.Type("Int32"))), structure);
        var body = HandBuiltModel.Block(new LocalDeclarationStatement(lease, source), CaptureWrite(lease, IntegerField(structure)));

        var (code, diagnostics) = Emit(body, Tiers(lease, Holder.Borrowed));

        Assert.Empty(diagnostics);
        Assert.Contains("(items, i) is var __e1", code);
        Assert.Contains("__e1.Item1[__e1.Item2].N = 2;", code);
        Assert.DoesNotContain("ref Plain lease", code);
    }

    [Fact]
    public void AReturnedLambdaReachesTheCallerThroughTheLendersAccessor()
    {
        var structure = HandBuiltModel.OwnedStruct("Plain");
        var parameter = new Parameter("p", structure, new ParameterModifier(false, false, OwnershipKind.Borrowed));
        var local = new LocalVariable("p", structure) { Parameter = parameter };
        var capture = CaptureWrite(local, IntegerField(structure));
        var body = HandBuiltModel.Block(Return(capture.Initializer!));
        var method = new Method("Save", capture.Local.Type, [parameter], Public with { IsStatic = true }) { Body = body };
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag(PipelineStage.Backend);
        BodyEmitter.ResetTemporaries();

        MethodEmitter.Emit(method, false, writer, diagnostics);

        Assert.Empty(diagnostics.ToImmutableArray());
        var code = writer.ToString();
        Assert.Contains("global::MistLender<Plain>", code);
        Assert.Contains("?? MistOwnership.Capture(", code);
        Assert.Contains("__e1().N = 2;", code);
    }

    private LocalDeclarationStatement CaptureWrite(LocalVariable local, Field field)
    {
        var type = new FunctionType([], model.Type("Void"));
        var lambda = new LambdaExpression(HandBuiltModel.Node(), [], null, HandBuiltModel.Block(Write(Ref(local), field)), false, type);
        return new LocalDeclarationStatement(new LocalVariable("write", type), lambda);
    }

    [Fact]
    public void APlainFieldBorrowKeepsAValueWhenTheLeaseCrossesAnAwait()
    {
        var structure = HandBuiltModel.OwnedStruct("Plain");
        var lease = Binding(structure);
        var box = HandBuiltModel.Class("Box");
        var field = new Field("Kept", structure, default, Public) { DeclaringType = box };
        var source = Access(Ref(new LocalVariable("box", box)), field);
        var body = HandBuiltModel.Block(new LocalDeclarationStatement(lease, source), EmitAwait(), Return(Access(Ref(lease), IntegerField(structure))));

        var (code, diagnostics) = Emit(body, Tiers(lease, Holder.Borrowed));

        Assert.Empty(diagnostics);
        Assert.Contains("Plain lease = box.Kept;\nawait pending;\nreturn lease.N;", code, StringComparison.Ordinal);
    }

    [Fact]
    public void AnAwaitAfterTheLastReadOfTheLeaseKeepsTheRefSpelling()
    {
        var structure = Affine();
        var lease = Binding(structure);
        var body = HandBuiltModel.Block(new LocalDeclarationStatement(lease, Ref(new LocalVariable("lender", structure))),
            Write(Ref(lease), IntegerField(structure)), EmitAwait());

        var (code, diagnostics) = Emit(body, Tiers(lease, Holder.Borrowed));

        Assert.Empty(diagnostics);
        Assert.Contains("ref Chit lease = ref lender;\nlease.N = 2;\nawait pending;", code, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AForInitializerLeaseIsRefusedOnlyWhenTheLoopAwaitsAndReadsIt(bool awaits)
    {
        var structure = Affine();
        var lease = Binding(structure);
        var initializer = new LocalDeclarationStatement(lease, Ref(new LocalVariable("lender", structure)));
        Statement[] waits = awaits ? [EmitAwait()] : [];
        var loop = new ForStatement(initializer, null, null, HandBuiltModel.Block([.. waits, Write(Ref(lease), IntegerField(structure)), new BreakStatement()]));

        var (code, diagnostics) = Emit(HandBuiltModel.Block(loop), Tiers(lease, Holder.Borrowed));

        if(awaits)
        {
            AssertLeaseReason(diagnostics, "it is used in a loop that awaits");
        }
        else
        {
            Assert.Empty(diagnostics);
        }

        Assert.Equal(!awaits, code.Contains("ref Chit lease = ref lender;", StringComparison.Ordinal));
    }

    [Fact]
    public void AwaitBeforeTheDeclarationOrOutsideItsScopeKeepsTheRefSpelling()
    {
        var structure = Affine();
        var lease = Binding(structure);
        var declaration = new LocalDeclarationStatement(lease, Ref(new LocalVariable("lender", structure)));
        var inner = HandBuiltModel.Block(declaration, Write(Ref(lease), IntegerField(structure)));
        var nested = new Method("Nested", model.Type("Void"), [], new MemberModifiers { IsAsync = true }) { Body = HandBuiltModel.Block(EmitAwait()) };
        inner.Statements = [.. inner.Statements, new LocalFunctionStatement(nested, [])];
        var body = HandBuiltModel.Block(EmitAwait(), inner, EmitAwait());

        var (code, diagnostics) = Emit(body, Tiers(lease, Holder.Borrowed));

        Assert.Empty(diagnostics);
        Assert.Contains("ref Chit lease = ref lender;", code, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("read in the condition, await in the branch", "ref")]
    [InlineData("read then await in the branch", "ref")]
    [InlineData("await then read in the branch", "alias")]
    [InlineData("read after a branch that awaits", "alias")]
    [InlineData("discarded task, then read", "ref")]
    [InlineData("task local, then read", "ref")]
    [InlineData("nested task local, then read", "alias")]
    [InlineData("nested discarded task, then read", "alias")]
    [InlineData("loop that reads, then awaits", "refused")]
    [InlineData("read after an else branch that awaits", "alias")]
    [InlineData("await then read in the else branch", "alias")]
    [InlineData("await, then a discarded task that reads", "alias")]
    [InlineData("await, then a task local that reads", "alias")]
    [InlineData("discarded lift lending the lease", "refused")]
    [InlineData("task local lift lending the lease", "refused")]
    [InlineData("nested discarded lift lending the lease", "refused")]
    public void ALocationLeaseReplaysSeparateReadsAfterAnAwait(string shape, string expected)
    {
        var structure = Affine();
        var lease = Binding(structure);
        var field = IntegerField(structure);
        var task = new LifetimeFragments().Task;
        var ready = Ref(new LocalVariable("ready", model.Type("Boolean")));
        var condition = Call(Static("Positive", model.Type("Boolean"), new Parameter("n", field.Type)), null, 0, Access(Ref(lease), field));
        var discarded = new ExpressionStatement(Call(Static("Log", task), null, 0));
        var local = new LocalDeclarationStatement(new LocalVariable("ticking", task), Call(Static("Tick", task), null, 0));
        var reading = Call(Static("Log", task, new Parameter("n", field.Type)), null, 0, Access(Ref(lease), field));
        var lift = new AsyncExpression(HandBuiltModel.Node(), Call(Bump(structure), null, 0, Ref(lease)), task, isLift: true);
        Statement[] after = shape switch
        {
            "read after an else branch that awaits" => [new IfStatement(ready, HandBuiltModel.Block(), HandBuiltModel.Block(EmitAwait())), Write(Ref(lease), field)],
            "await then read in the else branch" => [new IfStatement(ready, HandBuiltModel.Block(), HandBuiltModel.Block(EmitAwait(), Write(Ref(lease), field)))],
            "await, then a discarded task that reads" => [EmitAwait(), new ExpressionStatement(reading)],
            "await, then a task local that reads" => [EmitAwait(), new LocalDeclarationStatement(new LocalVariable("ticking", task), reading)],
            "discarded lift lending the lease" => [new ExpressionStatement(lift)],
            "task local lift lending the lease" => [new LocalDeclarationStatement(new LocalVariable("ticking", task), lift)],
            "nested discarded lift lending the lease" => [HandBuiltModel.Block(new ExpressionStatement(lift))],
            "read in the condition, await in the branch" => [new IfStatement(condition, HandBuiltModel.Block(EmitAwait()), null)],
            "read then await in the branch" => [new IfStatement(Ref(new LocalVariable("ready", model.Type("Boolean"))),
                HandBuiltModel.Block(Write(Ref(lease), field), EmitAwait()), null)],
            "await then read in the branch" => [new IfStatement(Ref(new LocalVariable("ready", model.Type("Boolean"))),
                HandBuiltModel.Block(EmitAwait(), Write(Ref(lease), field)), null)],
            "read after a branch that awaits" => [new IfStatement(Ref(new LocalVariable("ready", model.Type("Boolean"))),
                HandBuiltModel.Block(EmitAwait()), null), Write(Ref(lease), field)],
            "discarded task, then read" => [discarded, Write(Ref(lease), field)],
            "task local, then read" => [local, Write(Ref(lease), field)],
            "nested task local, then read" => [HandBuiltModel.Block(local), Write(Ref(lease), field)],
            "nested discarded task, then read" => [HandBuiltModel.Block(discarded), Write(Ref(lease), field)],
            "loop that reads, then awaits" => [new WhileStatement(Ref(new LocalVariable("ready", model.Type("Boolean"))),
                HandBuiltModel.Block(Write(Ref(lease), field), EmitAwait(), new BreakStatement()))],
            _ => throw new ArgumentOutOfRangeException(nameof(shape)),
        };
        var body = HandBuiltModel.Block([new LocalDeclarationStatement(lease, Ref(new LocalVariable("lender", structure))), .. after]);

        var (code, diagnostics) = Emit(body, Tiers(lease, Holder.Borrowed));

        if(expected == "refused")
        {
            AssertLeaseReason(diagnostics, shape.StartsWith("loop", StringComparison.Ordinal)
                ? "it is used in a loop that awaits"
                : "it is used inside a nested callable or async lift");
        }
        else
        {
            Assert.Empty(diagnostics);
        }

        Assert.Equal(expected == "ref", code.Contains("ref Chit lease = ref lender;", StringComparison.Ordinal));
        if(expected == "alias")
        {
            Assert.Contains("lender.N", code, StringComparison.Ordinal);
            Assert.DoesNotContain("lease.N", code, StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AForInitializerLeaseReadInTheLoopHeaderIsRefusedWhenOnlyTheBodyAwaits(bool iterator)
    {
        var structure = Affine();
        var lease = Binding(structure);
        var field = IntegerField(structure);
        var initializer = new LocalDeclarationStatement(lease, Ref(new LocalVariable("lender", structure)));
        var read = Call(Static("Positive", model.Type("Boolean"), new Parameter("n", field.Type)), null, 0, Access(Ref(lease), field));
        var loop = new ForStatement(initializer, iterator ? null : read, iterator ? read : null, HandBuiltModel.Block(EmitAwait(), new BreakStatement()));

        var (code, diagnostics) = Emit(HandBuiltModel.Block(loop), Tiers(lease, Holder.Borrowed));

        AssertLeaseReason(diagnostics, "it is used in a loop that awaits");
        Assert.DoesNotContain("ref Chit lease = ref lender;", code, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AResumedLeaseNamesTheOriginalLocalBeforeAndAfterSuspension(bool readOnly)
    {
        var structure = Affine();
        var lender = new LocalVariable("lender", structure);
        var lease = Binding(structure);
        var field = IntegerField(structure);
        var scope = HandBuiltModel.Block(
            new LocalDeclarationStatement(lease, Ref(lender)),
            Write(Ref(readOnly ? lender : lease), field),
            EmitAwait(),
            new ExpressionStatement(Call(Static("Read", field.Type, new Parameter("n", field.Type)), null, 0, Access(Ref(lease), field))));
        var body = HandBuiltModel.Block(scope, Return(Access(Ref(lender), field)));

        var (code, diagnostics) = Emit(body, Tiers(lease, readOnly ? Holder.ReadonlyRef : Holder.Borrowed));

        Assert.Empty(diagnostics);
        Assert.Contains("lender.N = 2;\n    await pending;\n    Read(lender.N);", code, StringComparison.Ordinal);
        Assert.Contains("return lender.N;", code, StringComparison.Ordinal);
        Assert.DoesNotContain("Chit lease", code, StringComparison.Ordinal);
    }

    [Fact]
    public void AReadInASuspendingExpressionStillRefusesTheLease()
    {
        var structure = Affine();
        var lease = Binding(structure);
        var field = IntegerField(structure);
        var next = Static("Next", field.Type);
        model.Model.TaskDrops.RecordDrop(next);
        var sum = new BinaryExpression(HandBuiltModel.Node(), Access(Ref(lease), field), BinaryOperatorKind.Add,
            Call(next, null, 10), field.Type);
        var body = HandBuiltModel.Block(new LocalDeclarationStatement(lease, Ref(new LocalVariable("lender", structure))), Return(sum));

        using var promotion = AsyncPromotion.Enter(model.Model);
        var (_, diagnostics) = Emit(body, Tiers(lease, Holder.Borrowed));

        AssertLeaseReason(diagnostics, "it is used in the same expression as an await");
    }

    [Fact]
    public void ALocalFunctionUsingAResumedLeaseReportsTheNestedCallable()
    {
        var structure = Affine();
        var lease = Binding(structure);
        var field = IntegerField(structure);
        var lender = new LocalVariable("lender", structure);
        var nested = new Method("Read", field.Type, [], default) { Body = HandBuiltModel.Block(Return(Access(Ref(lease), field))) };
        var body = HandBuiltModel.Block(new LocalDeclarationStatement(lease, Ref(lender)), EmitAwait(), new LocalFunctionStatement(nested, []));
        var tiers = Tiers(lease, Holder.Borrowed);
        using var lifetimes = LifetimeLowering.Enter(new LifetimePlan(new Dictionary<LocalVariable, LocalDeclarationStatement>()) { Tiers = tiers });
        var (_, diagnostics) = Emit(body, tiers);

        AssertLeaseReason(diagnostics, "it is used inside a nested callable or async lift");
    }

    private static void AssertLeaseReason(IReadOnlyList<Diagnostic> diagnostics, string reason)
    {
        var diagnostic = Assert.Single(diagnostics);
        Assert.Equal(BackendDiagnostics.LentLocationInAsync.Number, diagnostic.Number);
        Assert.Equal(new EnumValue(reason), diagnostic.Arguments[1]);
    }
}