using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class ReceiverReleaseEmissionTests
{
    private const string Release = "if (__e2)\n{\n__e2 = false;\n__e1.Drop();\n}";

    private readonly LifetimeFragments f = new();

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnIfConditionsReceiverEndsAtTheHeadOfEachBranch(bool otherwise)
    {
        var emitted = Emit(new IfStatement(Ready(1), Branch("then"), otherwise ? Branch("other") : null));

        var test = emitted.IndexOf("if (MistOwnership.Taken(__e1 = new Token(1), ref __e2).Ready())", StringComparison.Ordinal);
        var first = emitted.IndexOf(Release, StringComparison.Ordinal);
        var then = emitted.IndexOf("Sink.Take(then);", StringComparison.Ordinal);
        Assert.True(test >= 0 && test < first && first < then, emitted);
        Assert.Equal(otherwise ? 2 : 1, emitted.Split(Release).Length - 1);
        if(otherwise)
        {
            var second = emitted.LastIndexOf(Release, StringComparison.Ordinal);
            Assert.True(then < second && second < emitted.IndexOf("Sink.Take(other);", StringComparison.Ordinal), emitted);
        }

        Assert.EndsWith("finally\n{\nif (__e2)\n{\n__e1.Drop();\n}\n}", emitted);
    }

    [Fact]
    public void AnElseIfRunsItsConditionOnlyAfterTheEarlierConditionsReceiverHasEnded()
    {
        var emitted = Emit(new IfStatement(Ready(1), Branch("then"), new IfStatement(Ready(2), Branch("next"), null)));

        var otherwise = emitted.IndexOf("else\n{\n" + Release, StringComparison.Ordinal);
        var second = emitted.IndexOf("new Token(2)", StringComparison.Ordinal);
        Assert.True(otherwise >= 0 && otherwise < second, emitted);
    }

    [Fact]
    public void AConditionThatBindsKeepsItsReceiverForTheWholeStatement()
    {
        var emitted = Emit(new IfStatement(Ready(1), Branch("then"), null, conditionBinds: true));

        Assert.DoesNotContain(Release, emitted, StringComparison.Ordinal);
        Assert.EndsWith("finally\n{\nif (__e2)\n{\n__e1.Drop();\n}\n}", emitted);
    }

    [Theory]
    [InlineData("with")]
    [InlineData("deconstruction")]
    [InlineData("declaration")]
    public void AStatementThatRunsOnEndsItsReceiverWhereItEnds(string statement)
    {
        var count = new Field("Count", f.Int32, default, default) { DeclaringType = f.Token };
        var read = new MemberAccessExpression(HandBuiltModel.Node(), f.New(1), "Count", f.Int32, member: new FieldResult(count, f.Token, []));
        Statement first = statement switch
        {
            "with" => With(read, Branch("inside")),
            "deconstruction" => new TupleDeconstructionStatement([f.Local("a", f.Int32), f.Local("b", f.Int32)], f.Tuple(read, HandBuiltModel.Literal(f.Int32, 2))),
            _ => Declare(f.Local("kept", f.Int32), read),
        };

        var emitted = Emit(first, Run(f.Call(f.Take, Ref(f.Local("after")))));

        var made = emitted.IndexOf("MistOwnership.Taken(__e1 = new Token(1), ref __e2).Count", StringComparison.Ordinal);
        var ended = emitted.IndexOf("__e1.Drop();", StringComparison.Ordinal);
        var after = emitted.IndexOf("Sink.Take(after);", StringComparison.Ordinal);
        Assert.True(made >= 0 && made < ended && ended < after, emitted);
        if(statement == "with")
        {
            Assert.True(emitted.IndexOf("Sink.Take(inside);", StringComparison.Ordinal) < ended, emitted);
        }
    }

    [Fact]
    public void AForInitializersReceiverEndsBeforeTheFirstTest()
    {
        var loop = new ForStatement(Run(Ready(1)), HandBuiltModel.Literal(f.Boolean, false), null, Branch("body"));

        var emitted = Emit(loop);

        var made = emitted.IndexOf("MistOwnership.Taken(__e1 = new Token(1), ref __e2).Ready();", StringComparison.Ordinal);
        var ended = emitted.IndexOf("__e1.Drop();", StringComparison.Ordinal);
        var test = emitted.IndexOf("for (; false; )", StringComparison.Ordinal);
        Assert.True(made >= 0 && made < ended && ended < test, emitted);
        Assert.Equal(ended, emitted.LastIndexOf("__e1.Drop();", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AStackOnlyReceiverIsHeldByAnIfOnlyWhereNoBranchSuspends(bool suspends)
    {
        var make = new Method("MakeLease", f.Lease, [], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink };
        var ready = new Method("Ready", f.Boolean, [], default) { DeclaringType = f.Lease };
        var condition = new InvocationExpression(
            HandBuiltModel.Node(), new MemberAccessExpression(HandBuiltModel.Node(), f.Call(make), ready.Name, f.Boolean), [], f.Boolean, ready, []);
        var then = suspends ? HandBuiltModel.Block(Run(Drop(f.Local("pending", f.Task)))) : Branch("then");

        var emitted = Emit(new IfStatement(condition, then, null));

        Assert.Equal(suspends, emitted.Contains("await pending", StringComparison.Ordinal));
        Assert.Equal(!suspends, emitted.Contains("__e1.Drop();", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AStackOnlyReceiverEndsWithItsConditionWhereTheBodySuspends(bool branchAwaits)
    {
        var then = branchAwaits ? HandBuiltModel.Block(Run(Drop(f.Local("pending", f.Task)))) : Branch("then");

        var emitted = EmitSuspending(new IfStatement(LeaseReady(), then, null));

        AssertInOrder(emitted, "Sink.MakeLease()", ".Ready();", "finally", ".Drop();", "if (__e1)", branchAwaits ? "await pending" : "Sink.Take(then);");
        Assert.Equal(1, emitted.Split(".Drop();").Length - 1);
    }

    [Fact]
    public void AnElseIfsStackOnlyReceiverIsMadeAndEndedInsideTheElse()
    {
        var emitted = EmitSuspending(new IfStatement(LeaseReady(), Branch("then"), new IfStatement(LeaseReady(), Branch("next"), null)));

        AssertInOrder(emitted, "Sink.MakeLease()", ".Drop();", "Sink.Take(then);", "else\n{", "Sink.MakeLease()", ".Drop();", "Sink.Take(next);");
    }

    [Fact]
    public void ABindingOfASuspendingConditionOutlivesTheReceiverItWasReadFrom()
    {
        var count = new Method("Count", f.Int32, [], default) { DeclaringType = f.Lease };
        var binding = f.Local("n", f.Int32);
        var condition = new IsPatternExpression(HandBuiltModel.Node(), OnLease(count), new CatchAllPattern(HandBuiltModel.Node(), f.Int32, binding), f.Boolean);
        var then = HandBuiltModel.Block(Run(Drop(f.Local("pending", f.Task))), Run(f.Call(f.Take, Ref(binding))));

        var emitted = EmitSuspending(new IfStatement(condition, then, null, conditionBinds: true));

        AssertInOrder(emitted, "int n = default!;", "Sink.MakeLease()", "__e1 = true;", "n = __e", ".Drop();", "if (__e1)", "await pending", "Sink.Take(n);");
    }

    [Theory]
    [InlineData("var", false)]
    [InlineData("typed", false)]
    [InlineData("var", true)]
    [InlineData("typed", true)]
    public void ASuspendingIfThatNamesAStackOnlyReceiversOwnedResultEndsTheReceiverBeforeItsBody(string pattern, bool conditionAwaits)
    {
        var token = new Method("Token", f.Token, [], default) { DeclaringType = f.Lease };
        var binding = f.Local("t");
        Pattern named = pattern == "var"
            ? new CatchAllPattern(HandBuiltModel.Node(), f.Token, binding)
            : new TypeTestPattern(HandBuiltModel.Node(), f.Token, binding);
        var test = new IsPatternExpression(HandBuiltModel.Node(), OnLease(token), named, f.Boolean);
        Expression condition = conditionAwaits
            ? new BinaryExpression(HandBuiltModel.Node(), Drop(f.Local("ready", f.ValueTaskOf(f.Boolean))), BinaryOperatorKind.LogicalAnd, test, f.Boolean)
            : test;
        var then = HandBuiltModel.Block(Run(Drop(f.Local("pending", f.Task))), Run(f.Call(f.Peek, Ref(binding))));

        var emitted = EmitSuspending(new IfStatement(condition, then, null, conditionBinds: true));

        AssertInOrder(emitted, "Sink.MakeLease()", ".Token()", "finally", ".Drop();", "await pending", "Sink.Peek(t);", ".Drop();");
        Assert.Equal(1, emitted.Split("Sink.MakeLease()").Length - 1);
    }

    [Theory]
    [InlineData("not", false)]
    [InlineData("or", false)]
    [InlineData("or", true)]
    [InlineData("var or", true)]
    [InlineData("not (not or)", true)]
    [InlineData("var call", true)]
    [InlineData("call", true)]
    public void ASuspendingConditionCopiesOutOnlyTheBindingsItsBranchNamesAndItsMatchAssigns(string shape, bool named)
    {
        var count = new Method("Count", f.Int32, [], default) { DeclaringType = f.Lease };
        var binding = f.Local("n", f.Int32);
        Pattern pattern = shape is "var or" or "var call"
            ? new CatchAllPattern(HandBuiltModel.Node(), f.Int32, binding)
            : new TypeTestPattern(HandBuiltModel.Node(), f.Int32, binding);
        var test = new IsPatternExpression(HandBuiltModel.Node(), OnLease(count), pattern, f.Boolean);
        var other = Ref(f.Local("other", f.Boolean));
        Expression condition = shape switch
        {
            "not" => Not(test),
            "not (not or)" => Not(Or(Not(test), other)),
            "call" or "var call" => f.Call(new Method("Yes", f.Boolean, [new Parameter("b", f.Boolean)], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink }, test),
            _ => Or(test, other),
        };
        var pending = Run(Drop(f.Local("pending", f.Task)));
        var then = named ? HandBuiltModel.Block(pending, Run(f.Call(f.Take, Ref(binding)))) : HandBuiltModel.Block(pending);

        var emitted = EmitSuspending(new IfStatement(condition, then, null, conditionBinds: true));

        AssertInOrder(emitted, "Sink.MakeLease()", "__e1 = true;", ".Drop();", "if (__e1)", "await pending");
        Assert.Equal(1, emitted.Split(".Drop();").Length - 1);
        var assigned = named && shape is not ("or" or "call");
        Assert.Equal(named, emitted.Contains(assigned ? "int n = default!;" : "int n;", StringComparison.Ordinal));
        Assert.Equal(assigned, emitted.Contains("\nn = __e", StringComparison.Ordinal));
    }

    [Fact]
    public void ASuspendingLoopEndsTheStackOnlyReceiverOfEachTestBeforeItsBody()
    {
        var body = HandBuiltModel.Block(Run(Drop(f.Local("pending", f.Task))));

        var emitted = EmitSuspending(new WhileStatement(LeaseReady(), body));

        AssertInOrder(emitted, "while (true)", "Sink.MakeLease()", ".Drop();", "break;", "await pending");
        Assert.Equal(1, emitted.Split(".Drop();").Length - 1);
    }

    [Theory]
    [InlineData("with")]
    [InlineData("deconstruction")]
    [InlineData("deconstruction of a test")]
    [InlineData("typed deconstruction")]
    public void AValueReadFromAStackOnlyReceiverIsKeptWhenTheReceiverEndsBeforeASuspension(string statement)
    {
        var count = new Method("Count", f.Int32, [], default) { DeclaringType = f.Lease };
        Expression read = statement == "deconstruction of a test"
            ? new IsPatternExpression(HandBuiltModel.Node(), OnLease(count), new CatchAllPattern(HandBuiltModel.Node(), f.Int32, f.Local("n", f.Int32)), f.Boolean)
            : OnLease(count);
        Statement first = statement == "with"
            ? With(read, HandBuiltModel.Block(Run(Drop(f.Local("pending", f.Task)))))
            : new TupleDeconstructionStatement([f.Local("a", read.Type), f.Local("b", f.Int32)], Paired(read, statement == "typed deconstruction"));

        var emitted = EmitSuspending(first, Run(Drop(f.Local("later", f.Task))));

        AssertInOrder(emitted, "Sink.MakeLease()", ".Count()", "finally", ".Drop();", "= __e", "await later");
        Assert.DoesNotContain("__e1 = true;", emitted, StringComparison.Ordinal);
        Assert.Equal(1, emitted.Split(".Drop();").Length - 1);
    }

    [Theory]
    [InlineData(OwnershipKind.Frozen)]
    [InlineData(OwnershipKind.Borrowed)]
    public void AStackOnlyArgumentIsMadeAndEndedAfterTheAwaitOfItsDeclaration(OwnershipKind lent)
    {
        var peek = new Method("PeekLease", f.Int32, [new Parameter("t", f.Lease, new ParameterModifier(IsReadonly: false, IsRef: false, lent))],
            new MemberModifiers { IsStatic = true })
        { DeclaringType = f.Sink };
        var both = new Method("Both", f.Int32, [new Parameter("a", f.Int32), new Parameter("b", f.Int32)],
            new MemberModifiers { IsStatic = true })
        { DeclaringType = f.Sink };
        var kept = f.Local("kept", f.Int32);

        var emitted = EmitSuspending(
            Declare(kept, f.Call(both, Drop(f.Local("pending", f.Task)), f.Call(peek, MakeLease()))),
            Run(Drop(f.Local("later", f.Task))));

        AssertInOrder(emitted, "int kept;", "await pending", "= Sink.MakeLease();", "try", "kept = Sink.Both(", "finally", ".Drop();", "await later");
        Assert.Equal(1, emitted.Split(".Drop();").Length - 1);
    }

    [Theory]
    [InlineData("expression")]
    [InlineData("return")]
    [InlineData("lambda")]
    public void AStackOnlyReceiverMadeAfterTheAwaitOfItsStatementIsDeclaredAfterIt(string form)
    {
        var count = new Method("Count", f.Int32, [], default) { DeclaringType = f.Lease };
        var two = new Method("Two", f.Int32, [new Parameter("a", f.Int32), new Parameter("b", f.Int32)], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink };
        var call = f.Call(two, Drop(f.Local("pending", f.ValueTaskOf(f.Int32))), OnLease(count));
        var returns = f.Model.Interner.GetOrCreateFunctionType([], f.ValueTaskOf(f.Int32));
        Statement statement = form switch
        {
            "expression" => Run(call),
            "return" => Return(call),
            _ => Declare(f.Local("made", returns), new LambdaExpression(HandBuiltModel.Node(), [], call, null, false, returns) { IsAsync = true }),
        };

        var emitted = EmitSuspending(statement);

        Assert.Matches(@"(?s)await pending;.*Lease (__e\d+) = Sink\.MakeLease\(\);.*try.*Sink\.Two\(__e\d+, \1\.Count\(\)\);.*finally.*\1\.Drop\(\);", emitted);
        Assert.Equal(1, emitted.Split(".Drop();").Length - 1);
    }

    [Fact]
    public void ATaskLeftToItsScopeIsStartedInsideTheRegionOfItsStackOnlyReceiver()
    {
        var count = new Method("Count", f.Int32, [], default) { DeclaringType = f.Lease };
        var later = new Method("Later", f.Task, [new Parameter("n", f.Int32)], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink };

        var emitted = EmitSuspending(Run(f.Call(later, OnLease(count))), Run(f.Call(f.Take, Ref(f.Local("next")))));

        AssertInOrder(emitted, "Sink.MakeLease()", ".Drop();", "Sink.Take(next);", "await __e");
        Assert.Equal(1, emitted.Split(".Drop();").Length - 1);
    }

    [Theory]
    [InlineData("if", true)]
    [InlineData("while", true)]
    [InlineData("for", true)]
    [InlineData("if", false)]
    public void AStackOnlyArgumentLentToAConditionEndsBeforeABodyThatAwaits(string statement, bool awaits)
    {
        var frozen = new ParameterModifier(IsReadonly: false, IsRef: false, OwnershipKind.Frozen);
        var look = new Method("Look", f.Boolean, [new Parameter("l", f.Lease, frozen)], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink };
        var condition = f.Call(look, f.Call(new Method("MakeLease", f.Lease, [], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink }));
        var body = awaits ? HandBuiltModel.Block(Run(Drop(f.Local("pending", f.Task)))) : Branch("body");

        var emitted = EmitSuspending(statement switch
        {
            "if" => new IfStatement(condition, body, null),
            "while" => new WhileStatement(condition, body),
            _ => new ForStatement(null, condition, null, body),
        });

        string[] order = awaits ? ["Sink.MakeLease()", ".Drop();", "await pending"] : ["Sink.MakeLease()", "Sink.Take(body);", ".Drop();"];
        AssertInOrder(emitted, order);
        Assert.Equal(1, emitted.Split(".Drop();").Length - 1);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AStackOnlyReceiverOfAForStepEndsWithTheStepWhereTheBodyAwaits(bool awaits)
    {
        var body = awaits ? HandBuiltModel.Block(Run(Drop(f.Local("pending", f.Task)))) : Branch("body");

        var emitted = EmitSuspending(new ForStatement(null, HandBuiltModel.Literal(f.Boolean, true), LeaseReady(), body));

        string[] order = awaits
            ? ["while (true)", "await pending", "Sink.MakeLease()", ".Drop();"]
            : ["__e1 = default!;", "for (; true; ", "Sink.MakeLease()", ".Drop();", "Sink.Take(body);"];
        AssertInOrder(emitted, order);
        Assert.Equal(awaits, !emitted.Contains("__e1 = default!;\nvar __e2 = false;\ntry\n{\nfor", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("while")]
    [InlineData("for")]
    public void ABindingOfALoopConditionOutlivesTheStackOnlyReceiverItWasReadFrom(string loop)
    {
        var count = new Method("Count", f.Int32, [], default) { DeclaringType = f.Lease };
        var binding = f.Local("n", f.Int32);
        var condition = new IsPatternExpression(HandBuiltModel.Node(), OnLease(count), new TypeTestPattern(HandBuiltModel.Node(), f.Int32, binding), f.Boolean);
        var body = HandBuiltModel.Block(Run(Drop(f.Local("pending", f.Task))), Run(f.Call(f.Take, Ref(binding))));

        var emitted = EmitSuspending(loop == "while"
            ? new WhileStatement(condition, body, conditionBinds: true)
            : new ForStatement(null, condition, null, body));

        AssertInOrder(emitted, "while (true)", "int n = default!;", "Sink.MakeLease()", "n = __e", ".Drop();", "break;", "await pending", "Sink.Take(n);");
        Assert.Equal(1, emitted.Split(".Drop();").Length - 1);
    }

    [Theory]
    [InlineData("while", false)]
    [InlineData("for", false)]
    [InlineData("if", false)]
    [InlineData("while", true)]
    [InlineData("for", true)]
    [InlineData("if", true)]
    public void AConditionThatAwaitsBeforeItsStackOnlyReceiverIsEvaluatedOnceAndKeepsItsBinding(string statement, bool chained)
    {
        var count = new Method("Count", f.Int32, [], default) { DeclaringType = f.Lease };
        var binding = f.Local("n", f.Int32);
        var node = HandBuiltModel.Node();
        Expression condition = chained
            ? new BinaryExpression(node, Drop(f.Local("tested", f.ValueTaskOf(f.Boolean))), BinaryOperatorKind.LogicalAnd, f.Is(OnLease(count), binding), f.Boolean)
            : f.Is(new BinaryExpression(node, Drop(f.Local("tested", f.ValueTaskOf(f.Int32))), BinaryOperatorKind.Add, OnLease(count), f.Int32), binding);
        var body = HandBuiltModel.Block(Run(Drop(f.Local("pending", f.Task))), Run(f.Call(f.Take, Ref(binding))));

        var emitted = EmitSuspending(statement switch
        {
            "while" => new WhileStatement(condition, body, conditionBinds: true),
            "for" => new ForStatement(null, condition, null, body),
            _ => new IfStatement(condition, body, null, conditionBinds: true),
        });

        AssertInOrder(emitted, "int n = default!;", "await tested", "Sink.MakeLease()", "n = __e", ".Drop();", "await pending", "Sink.Take(n);");
        Assert.All(new[] { "await tested", "Sink.MakeLease()", ".Drop();" }, once => Assert.Equal(1, emitted.Split(once).Length - 1));
    }

    private TupleLiteralExpression Paired(Expression first, bool typed)
    {
        var pair = f.Tuple(first, HandBuiltModel.Literal(f.Int32, 2));
        return typed
            ? new TupleLiteralExpression(HandBuiltModel.Node(), pair.Elements, pair.ElementNames, pair.Type) { ContextualSlots = [first.Type, f.Int32] }
            : pair;
    }

    private UnaryExpression Not(Expression operand)
    {
        return new UnaryExpression(HandBuiltModel.Node(), UnaryOperatorKind.LogicalNot, operand, f.Boolean);
    }

    private BinaryExpression Or(Expression left, Expression right)
    {
        return new BinaryExpression(HandBuiltModel.Node(), left, BinaryOperatorKind.LogicalOr, right, f.Boolean);
    }

    private static void AssertInOrder(string emitted, params string[] parts)
    {
        var from = 0;
        foreach(var part in parts)
        {
            var at = emitted.IndexOf(part, from, StringComparison.Ordinal);
            Assert.True(at >= 0, $"'{part}' is missing or out of order in:\n{emitted}");
            from = at + part.Length;
        }
    }

    private static string EmitSuspending(params Statement[] statements)
    {
        var emitted = "";
        BodyEmitter.WithCleanupAwaits(asynchronous: true, body: null, () => emitted = Emit(statements));
        return emitted;
    }

    private static string Emit(params Statement[] statements)
    {
        var body = HandBuiltModel.Block(statements);
        using var active = LifetimeLowering.Enter(LocalLifetimes.Plan(new FlowGraphs(), body));
        return string.Join("\n", Emitted(body).Split('\n').Select(line => line.TrimStart()));
    }

    private InvocationExpression Ready(int id)
    {
        var ready = new Method("Ready", f.Boolean, [], default) { DeclaringType = f.Token };
        var callee = new MemberAccessExpression(HandBuiltModel.Node(), f.New(id), ready.Name, f.Boolean);
        return new InvocationExpression(HandBuiltModel.Node(), callee, [], f.Boolean, ready, []);
    }

    private InvocationExpression LeaseReady()
    {
        return OnLease(new Method("Ready", f.Boolean, [], default) { DeclaringType = f.Lease });
    }

    private InvocationExpression OnLease(Method method)
    {
        var callee = new MemberAccessExpression(HandBuiltModel.Node(), MakeLease(), method.Name, method.ReturnType);
        return new InvocationExpression(HandBuiltModel.Node(), callee, [], method.ReturnType, method, []);
    }

    private InvocationExpression MakeLease()
    {
        return f.Call(new Method("MakeLease", f.Lease, [], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink });
    }

    private Block Branch(string name)
    {
        return HandBuiltModel.Block(Run(f.Call(f.Take, Ref(f.Local(name)))));
    }
}