using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class OptionalNarrowingTests
{
    [Theory]
    [InlineData("for", false)]
    [InlineData("while", false)]
    [InlineData("foreach", false)]
    [InlineData("nested", false)]
    [InlineData("for", true)]
    [InlineData("while", true)]
    [InlineData("foreach", true)]
    [InlineData("nested", true)]
    public void ALoopReadNeedsTheValueOnEveryIteration(string form, bool reset)
    {
        var f = new Fixture();
        var inner = reset
            ? HandBuiltModel.Block(f.Fill, f.Read, f.Clear)
            : HandBuiltModel.Block(f.Read, f.Clear);
        var condition = HandBuiltRefinements.Local(f.Types.Bool, "again");
        var loop = form switch
        {
            "for" => (Statement)new ForStatement(null, condition, null, inner),
            "while" => new WhileStatement(condition, inner),
            "foreach" => new ForEachStatement(new LocalVariable("item", f.Types.Int), f.Types.Array(2), inner),
            "nested" => new WhileStatement(condition, HandBuiltModel.Block(new ForStatement(null, condition, null, inner))),
            _ => throw new ArgumentOutOfRangeException(nameof(form)),
        };

        f.Check(!reset, f.Declare, f.Fill, loop);
    }

    [Fact]
    public void AWriteAfterTheLoopCannotReachTheReadInIt()
    {
        var f = new Fixture();
        var condition = HandBuiltRefinements.Local(f.Types.Bool, "again");
        var loop = new WhileStatement(condition, HandBuiltModel.Block(f.Read));

        f.Check(false, f.Declare, f.Fill, loop, f.Clear);
    }

    [Theory]
    [InlineData("+=", false)]
    [InlineData("++", false)]
    [InlineData("--", false)]
    [InlineData("??=", true)]
    public void ACompoundUpdateCannotMaskAClearingWriteOnTheBackEdge(string update, bool refills)
    {
        var f = new Fixture();
        var condition = HandBuiltRefinements.Local(f.Types.Bool, "again");
        var body = HandBuiltModel.Block(refills ? f.Fill : f.Update(update), f.Read, f.Clear);

        f.CheckReads(refills ? [] : [22, 32], f.Declare, f.Fill, new WhileStatement(condition, body));
    }

    [Fact]
    public void ANarrowedCompoundOperandCanBeTheOnlyReadToJudge()
    {
        var f = new Fixture();
        var condition = HandBuiltRefinements.Local(f.Types.Bool, "again");
        var body = HandBuiltModel.Block(f.Update("++"), f.Clear);

        f.CheckReads([22], f.Declare, f.Fill, new WhileStatement(condition, body));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ALiftedUpdateUsesThePresenceBeforeItsRightOperandRuns(bool filled)
    {
        var f = new Fixture();
        var method = new Method("Pick", f.Payload, [new Parameter("ignored", f.Optional)], default);
        var change = f.Store(filled ? f.Absence : f.Types.Literal(7L));
        var value = new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), method),
            [change], f.Payload, method, [f.Optional]);

        f.CheckReads(filled ? [] : [22, 32], f.Declare, filled ? f.Fill : f.Clear, f.Update("+=", value), f.Read);
    }

    [Fact]
    public void ACapturedLiftedUpdateThatPreservesPresenceKeepsTheProof()
    {
        var f = new Fixture();
        var lambda = new LambdaExpression(HandBuiltModel.Node(), [], null, HandBuiltModel.Block(f.Update("++")), false,
            new FunctionType([], f.Types.Built.Type("Void")));

        f.Check(false, f.Declare, f.Fill, HandBuiltRefinements.Evaluate(lambda), f.Read);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ADeadBranchDoesNotContributeItsClearingWrite(bool constant)
    {
        var f = new Fixture();
        var code = HandBuiltRefinements.Local(f.Types.Int, "code");
        var condition = f.Types.Binary(code, BinaryOperatorKind.Equal, f.Types.Literal(1L));
        var branch = HandBuiltRefinements.If(condition, f.Clear);
        var body = new List<Statement> { f.Declare, f.Fill };
        if(constant)
        {
            body.Add(HandBuiltRefinements.Give(code, f.Types.Literal(2L)));
        }

        body.Add(branch);
        body.Add(f.Read);
        f.Check(!constant, [.. body]);
    }

    [Fact]
    public void ASecondTestOfTheSameValueCanExcludeTheClearingPath()
    {
        var f = new Fixture();
        var code = HandBuiltRefinements.Local(f.Types.Int, "code");
        var one = f.Types.Literal(1L);
        var clears = HandBuiltRefinements.If(f.Types.Binary(code, BinaryOperatorKind.Equal, one), f.Clear);
        var reads = HandBuiltRefinements.If(f.Types.Binary(code, BinaryOperatorKind.NotEqual, one), f.Read);

        f.Check(false, f.Declare, f.Fill, clears, reads);
    }

    [Theory]
    [InlineData("lambda", true)]
    [InlineData("local function", true)]
    [InlineData("async block", true)]
    [InlineData("lambda", false)]
    [InlineData("local function", false)]
    [InlineData("async block", false)]
    public void OnlyACaptureThatCanClearTheLocalDefeatsItsNarrowing(string form, bool clears)
    {
        var f = new Fixture();
        var body = HandBuiltModel.Block(clears ? f.Clear : f.Write(f.Types.Literal(7L)));
        var closure = form switch
        {
            "lambda" => HandBuiltRefinements.Evaluate(new LambdaExpression(HandBuiltModel.Node(), [], null, body, false,
                new FunctionType([], f.Types.Built.Type("Void")))),
            "local function" => (Statement)new LocalFunctionStatement(
                new Method("Change", f.Types.Built.Type("Void"), [], new MemberModifiers()) { Body = body }, []),
            "async block" => HandBuiltRefinements.Evaluate(new AsyncBlockExpression(HandBuiltModel.Node(), body, f.Types.Built.Type("Task"), false)),
            _ => throw new ArgumentOutOfRangeException(nameof(form)),
        };

        f.Check(clears, f.Declare, f.Fill, f.Read, closure);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AReadInsideALambdaNeedsTheCapturedValueWhenTheLambdaRuns(bool clearsLater)
    {
        var f = new Fixture();
        var lambda = new LambdaExpression(HandBuiltModel.Node(), [], null, HandBuiltModel.Block(f.Read), false,
            new FunctionType([], f.Types.Built.Type("Void")));

        f.Check(clearsLater, f.Declare, f.Fill, HandBuiltRefinements.Evaluate(lambda),
            clearsLater ? f.Clear : f.Write(f.Types.Literal(7L)));
    }

    [Fact]
    public void ABranchInACaptureCanBeProvenDeadByTheSameFacts()
    {
        var f = new Fixture();
        var code = HandBuiltRefinements.Local(f.Types.Int, "code");
        var condition = f.Types.Binary(code, BinaryOperatorKind.Equal, f.Types.Literal(1L));
        var body = HandBuiltModel.Block(HandBuiltRefinements.Give(code, f.Types.Literal(2L)), HandBuiltRefinements.If(condition, f.Clear));
        var lambda = new LambdaExpression(HandBuiltModel.Node(), [], null, body, false, new FunctionType([], f.Types.Built.Type("Void")));

        f.Check(false, f.Declare, f.Fill, HandBuiltRefinements.Evaluate(lambda), f.Read);
    }

    [Fact]
    public void AWriteInALaterLoopCanReachAnEarlierLambdasRead()
    {
        var f = new Fixture();
        var lambda = new LambdaExpression(HandBuiltModel.Node(), [], null, HandBuiltModel.Block(f.Read), false,
            new FunctionType([], f.Types.Built.Type("Void")));
        var loop = new WhileStatement(HandBuiltRefinements.Local(f.Types.Bool, "again"), HandBuiltModel.Block(f.Clear));

        f.Check(true, f.Declare, f.Fill, HandBuiltRefinements.Evaluate(lambda), loop);
    }

    [Fact]
    public void AWriteBeforeALambdaExistsCannotClearItsLaterCapture()
    {
        var f = new Fixture();
        var lambda = new LambdaExpression(HandBuiltModel.Node(), [], null, HandBuiltModel.Block(f.Read), false,
            new FunctionType([], f.Types.Built.Type("Void")));

        f.Check(false, f.Declare, f.Fill, f.Clear, f.Fill, HandBuiltRefinements.Evaluate(lambda));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AnEnclosingWriteCanClearACaptureAfterTheClosureRefillsIt(bool clears)
    {
        var f = new Fixture();
        var closure = new AsyncBlockExpression(HandBuiltModel.Node(), HandBuiltModel.Block(f.Fill, f.Read), f.Types.Built.Type("Task"), false);

        f.Check(clears, f.Declare, HandBuiltRefinements.Evaluate(closure), clears ? f.Clear : f.Write(f.Types.Literal(7L)));
    }

    [Fact]
    public void ALocalFunctionCanBeCalledBeforeItsDeclaration()
    {
        var f = new Fixture();
        var function = new Method("Read", f.Types.Built.Type("Void"), [], new MemberModifiers()) { Body = HandBuiltModel.Block(f.Read) };
        var receiver = new MethodReferenceExpression(HandBuiltModel.Node(), function);
        var call = new InvocationExpression(HandBuiltModel.Node(), receiver, [], function.ReturnType, function, []);

        f.Check(true, f.Declare, HandBuiltRefinements.Evaluate(call), f.Fill, new LocalFunctionStatement(function, []));
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void AConditionalCallRefillsTheLocalOnlyWhenItsReceiverIsPresent(bool? present, bool refused)
    {
        var f = new Fixture();
        var receiver = HandBuiltRefinements.Local(f.Optional, "sink");
        var loop = f.ConditionalRefill(receiver);
        if(present is { } hasValue)
        {
            Expression initial = hasValue ? f.Types.Literal(1L) : f.Absence;
            f.Check(refused, HandBuiltRefinements.Give(receiver, initial), f.Declare, f.Fill, loop);
        }
        else
        {
            f.Check(refused, f.Declare, f.Fill, loop);
        }
    }

    [Theory]
    [InlineData("lambda", true)]
    [InlineData("local function", true)]
    [InlineData("async block", true)]
    [InlineData("direct write", true)]
    [InlineData("absent", false)]
    [InlineData("unreachable lambda", false)]
    public void AReceiverThatCanBeFilledMayRunTheConditionalClearingWrite(string form, bool refused)
    {
        var f = new Fixture();
        var sink = HandBuiltModel.Class("Sink");
        var unit = f.Types.Built.Type("Void");
        var optionalSink = f.Types.Built.Interner.GetOrCreateUnionType([sink, unit]);
        var receiver = HandBuiltRefinements.Local(optionalSink, "sink");
        var initialize = HandBuiltRefinements.Give(receiver, new VoidLiteralExpression(HandBuiltModel.Node(), VoidReading.Absence, optionalSink));
        var make = new NewExpression(HandBuiltModel.Node(), sink, [], null, [], []);
        var open = HandBuiltRefinements.Evaluate(HandBuiltRefinements.Assign(receiver, make));
        var body = HandBuiltModel.Block(open);
        var lambda = new LambdaExpression(HandBuiltModel.Node(), [], null, body, false, new FunctionType([], unit));
        var function = new Method("Open", unit, [], new MemberModifiers()) { Body = body };
        var functionReference = new MethodReferenceExpression(HandBuiltModel.Node(), function);
        var change = form switch
        {
            "lambda" => HandBuiltModel.Block(HandBuiltRefinements.Evaluate(new InvocationExpression(HandBuiltModel.Node(), lambda, [], unit, null, []))),
            "local function" => HandBuiltModel.Block(new LocalFunctionStatement(function, []),
                HandBuiltRefinements.Evaluate(new InvocationExpression(HandBuiltModel.Node(), functionReference, [], unit, function, []))),
            "async block" => HandBuiltModel.Block(HandBuiltRefinements.Evaluate(new AsyncBlockExpression(HandBuiltModel.Node(), body, f.Types.Built.Type("Task"), false))),
            "direct write" => HandBuiltModel.Block(open),
            "absent" => HandBuiltModel.Block(),
            "unreachable lambda" => HandBuiltModel.Block(HandBuiltRefinements.If(f.Types.Literal(false), HandBuiltRefinements.Evaluate(lambda))),
            _ => throw new ArgumentOutOfRangeException(nameof(form)),
        };

        var member = new MemberAccessExpression(HandBuiltModel.Node(), receiver, "Take", f.Optional, isConditional: true) { BoundReceiverType = sink };
        var call = new InvocationExpression(HandBuiltModel.Node(), member, [f.Store(f.Absence)], f.Optional, null, [f.Optional]);
        var condition = HandBuiltRefinements.Local(f.Types.Bool, "again");
        var loop = new WhileStatement(condition, HandBuiltModel.Block(f.Read, HandBuiltRefinements.Evaluate(call)));

        f.Check(refused, initialize, change, f.Declare, f.Fill, loop);
    }

    [Fact]
    public void AConditionalCallOnAnAmbientReceiverMaySkipTheRefill()
    {
        var f = new Fixture();
        var ambient = HandBuiltModel.Class("Sink");
        ambient.Assembly = MistAssembly.Ambient;
        var receiver = HandBuiltRefinements.Local(ambient, "sink");

        f.Check(true, f.Declare, f.Fill, f.ConditionalRefill(receiver));
    }

    [Theory]
    [InlineData(false, false, true)]
    [InlineData(null, false, true)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    [InlineData(true, true, true)]
    public void AConditionalAssignmentEvaluatesItsValueOnlyWhenItsReceiverIsPresent(bool? present, bool clears, bool refused)
    {
        var f = new Fixture();
        var sink = HandBuiltModel.Class("Sink");
        var optionalSink = f.Types.Built.Interner.GetOrCreateUnionType([sink, f.Types.Built.Type("Void")]);
        var receiver = HandBuiltRefinements.Local(optionalSink, "sink");
        var field = new Field("Value", f.Optional, OwnershipKind.Unrestricted, new MemberModifiers()) { DeclaringType = sink };
        var target = new MemberAccessExpression(HandBuiltModel.Node(), receiver, field.Name, field.Type,
            isConditional: true, member: new FieldResult(field, sink, []))
        { BoundReceiverType = sink };
        var value = f.Store(clears ? f.Absence : f.Types.Literal(7L));
        var store = HandBuiltRefinements.Evaluate(HandBuiltRefinements.Assign(target, value));
        var body = clears ? HandBuiltModel.Block(f.Read, store) : HandBuiltModel.Block(f.Read, f.Clear, store);
        var loop = new WhileStatement(HandBuiltRefinements.Local(f.Types.Bool, "again"), body);
        var statements = new List<Statement>();
        if(present is { } hasValue)
        {
            Expression initial = hasValue
                ? new NewExpression(HandBuiltModel.Node(), sink, [], null, [], [])
                : new VoidLiteralExpression(HandBuiltModel.Node(), VoidReading.Absence, optionalSink);
            statements.Add(HandBuiltRefinements.Give(receiver, initial));
        }

        statements.AddRange([f.Declare, f.Fill, loop]);
        f.Check(refused, [.. statements]);
    }

    [Theory]
    [InlineData("coalescing store", false, false)]
    [InlineData("coalescing store", true, true)]
    [InlineData("coalescing store", null, true)]
    [InlineData("chained store", false, false)]
    [InlineData("chained store", true, true)]
    [InlineData("chained call", false, false)]
    [InlineData("chained call", true, true)]
    public void ASkippedMemberContinuationCannotClearTheNarrowedLocal(string operation, bool? present, bool refused)
    {
        var f = new Fixture();
        var sink = HandBuiltModel.Class("Sink");
        var optionalSink = f.Types.Built.Interner.GetOrCreateUnionType([sink, f.Types.Built.Type("Void")]);
        var receiver = HandBuiltRefinements.Local(optionalSink, "sink");
        var next = new MemberAccessExpression(HandBuiltModel.Node(), receiver, "Next", optionalSink, isConditional: true);
        var chained = operation != "coalescing store";
        var member = new MemberAccessExpression(HandBuiltModel.Node(), chained ? next : receiver,
            operation == "chained call" ? "Take" : "Value", f.Optional, isConditional: true);
        var clearing = f.Store(f.Absence);
        Expression continuation = operation switch
        {
            "chained call" => new InvocationExpression(HandBuiltModel.Node(), member, [clearing], f.Optional, null, [f.Optional]),
            "chained store" => HandBuiltRefinements.Assign(member, clearing),
            _ => new AssignmentExpression(HandBuiltModel.Node(), member,
                new CoalesceExpression(HandBuiltModel.Node(), clearing, f.Types.Literal(7L), f.Types.Int),
                f.Types.Int, isCoalescing: true),
        };
        var loop = new WhileStatement(HandBuiltRefinements.Local(f.Types.Bool, "again"),
            HandBuiltModel.Block(f.Read, HandBuiltRefinements.Evaluate(continuation)));
        var statements = new List<Statement>();
        if(present is { } hasValue)
        {
            Expression initial = hasValue
                ? new NewExpression(HandBuiltModel.Node(), sink, [], null, [], [])
                : new VoidLiteralExpression(HandBuiltModel.Node(), VoidReading.Absence, optionalSink);
            statements.Add(HandBuiltRefinements.Give(receiver, initial));
        }

        statements.AddRange([f.Declare, f.Fill, loop]);
        f.Check(refused, [.. statements]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ALocalFunctionAfterReturnIsCheckedEvenIfItsOnlyCallCannotRun(bool deadCall)
    {
        var f = new Fixture();
        var condition = HandBuiltRefinements.Local(f.Types.Bool, "again");
        var loop = new WhileStatement(condition, HandBuiltModel.Block(f.Read, f.Clear));
        var voidType = f.Types.Built.Type("Void");
        var function = new Method("Show", voidType, [], new MemberModifiers()) { Body = HandBuiltModel.Block(f.Declare, f.Fill, loop) };
        var receiver = new MethodReferenceExpression(HandBuiltModel.Node(), function);
        var call = HandBuiltRefinements.Evaluate(new InvocationExpression(HandBuiltModel.Node(), receiver, [], voidType, function, []));
        var code = HandBuiltRefinements.Local(f.Types.Int, "code");
        var lambda = new LambdaExpression(HandBuiltModel.Node(), [], null, HandBuiltModel.Block(
            HandBuiltRefinements.Give(code, f.Types.Literal(deadCall ? 2L : 1L)),
            HandBuiltRefinements.If(f.Types.Binary(code, BinaryOperatorKind.Equal, f.Types.Literal(1L)), call)), false, new FunctionType([], voidType));

        f.Check(true, HandBuiltRefinements.Evaluate(lambda), new ReturnStatement(null, voidType), new LocalFunctionStatement(function, []));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ACapturedStoreCanCopyAnOptionalValueProvenPresent(bool clears)
    {
        var f = new Fixture();
        var replacement = HandBuiltRefinements.Local(f.Optional, "replacement");
        Expression initial = clears ? f.Absence : f.Types.Literal(7L);
        var body = HandBuiltModel.Block(HandBuiltRefinements.Give(replacement, initial), f.Write(replacement));
        var lambda = new LambdaExpression(HandBuiltModel.Node(), [], null, body, false, new FunctionType([], f.Types.Built.Type("Void")));

        f.Check(clears, f.Declare, f.Fill, HandBuiltRefinements.Evaluate(lambda), f.Read);
    }

    [Fact]
    public void AnUnreachableWriteCannotClearAReachableCapture()
    {
        var f = new Fixture();
        var lambda = new LambdaExpression(HandBuiltModel.Node(), [], null, HandBuiltModel.Block(f.Read), false,
            new FunctionType([], f.Types.Built.Type("Void")));

        f.Check(false, f.Declare, f.Fill, HandBuiltRefinements.Evaluate(lambda), HandBuiltRefinements.If(f.Types.Literal(false), f.Clear));
    }

    [Fact]
    public void ADeadCallCannotWeakenALiveFunctionsEntry()
    {
        var f = new Fixture();
        var unit = f.Types.Built.Type("Void");
        var function = new Method("Read", unit, [], new MemberModifiers()) { Body = HandBuiltModel.Block(f.Read) };
        var declaration = new LocalFunctionStatement(function, []);
        f.Check(false, f.Declare, f.Fill, declaration, call(), HandBuiltRefinements.If(f.Types.Literal(false), f.Clear, call()));

        ExpressionStatement call()
        {
            var receiver = new MethodReferenceExpression(HandBuiltModel.Node(), function);
            return HandBuiltRefinements.Evaluate(new InvocationExpression(HandBuiltModel.Node(), receiver, [], unit, function, []));
        }
    }

    private sealed class Fixture
    {
        private readonly LocalReferenceExpression slot;

        public Fixture()
        {
            Optional = Types.Built.Interner.GetOrCreateUnionType([Payload, Types.Built.Type("Void")]);
            slot = HandBuiltRefinements.Local(Optional, "n");
            Absence = new VoidLiteralExpression(HandBuiltModel.Node(), VoidReading.Absence, Optional);
        }

        public HandBuiltRefinements Types { get; } = new();

        public IMistType Payload { get; } = new StructType("Int32", "Standard", null, null, null);

        public IMistType Optional { get; }

        public VoidLiteralExpression Absence { get; }

        public Statement Declare => HandBuiltRefinements.Give(slot, Absence);

        public Statement Fill => HandBuiltRefinements.Evaluate(new AssignmentExpression(HandBuiltModel.Node(), slot, Types.Literal(4L, Payload), Payload, isCoalescing: true));

        public Statement Read => HandBuiltRefinements.Evaluate(new LocalReferenceExpression(HandBuiltModel.Node(31), slot.Local, Payload));

        public Statement Clear => Write(Absence);

        public Statement Write(Expression value)
        {
            return HandBuiltRefinements.Evaluate(Store(value));
        }

        public Statement ConditionalRefill(Expression receiver)
        {
            var member = new MemberAccessExpression(HandBuiltModel.Node(), receiver, "Take", Optional, isConditional: true);
            var call = new InvocationExpression(HandBuiltModel.Node(), member, [Store(Types.Literal(7L))], Optional, null, [Optional]);
            var condition = HandBuiltRefinements.Local(Types.Bool, "again");
            return new WhileStatement(condition, HandBuiltModel.Block(Read, Clear, HandBuiltRefinements.Evaluate(call)));
        }

        public void Check(bool refused, params Statement[] statements)
        {
            CheckReads(refused ? [32] : [], statements);
        }

        public void CheckReads(int[] columns, params Statement[] statements)
        {
            var findings = Types.Built.Analyze(new OptionalNarrowingAnalyzer(), HandBuiltModel.Block(statements));
            Assert.Equal(columns, findings.Select(finding => finding.Position().Start.Column).Order());
            foreach(var finding in findings)
            {
                Assert.Equal("MIST0639", finding.Number.Value);
                Assert.Equal("optional-narrowing", finding.AnalyzerName);
                Assert.Equal("A write can make 'n' void before this read.", finding.Message);
            }
        }

        public Statement Update(string update, Expression? rhs = null)
        {
            var form = update switch
            {
                "++" => IncrementForm.Postfix,
                "--" => IncrementForm.Prefix,
                _ => IncrementForm.None,
            };
            var read = new LocalReferenceExpression(HandBuiltModel.Node(21), slot.Local, Payload);
            var op = update == "--" ? BinaryOperatorKind.Subtract : BinaryOperatorKind.Add;
            return HandBuiltRefinements.Evaluate(new CompoundAssignmentExpression(read.Node, slot, op, rhs ?? Types.Literal(1L, Payload), Optional, null, form)
            {
                TargetRead = read,
                ResultType = Payload,
            });
        }

        public AssignmentExpression Store(Expression value)
        {
            return HandBuiltRefinements.Assign(slot, value);
        }
    }
}