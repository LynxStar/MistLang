using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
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

    private sealed class Fixture
    {
        private readonly LocalReferenceExpression slot;
        private readonly VoidLiteralExpression absence;

        public Fixture()
        {
            slot = HandBuiltRefinements.Local(Types.Built.Interner.GetOrCreateUnionType([Types.Int, Types.Built.Type("Void")]), "n");
            absence = new VoidLiteralExpression(HandBuiltModel.Node(), VoidReading.Absence, slot.Type);
        }

        public HandBuiltRefinements Types { get; } = new();

        public Statement Declare => HandBuiltRefinements.Give(slot, absence);

        public Statement Fill => HandBuiltRefinements.Evaluate(new AssignmentExpression(HandBuiltModel.Node(), slot, Types.Literal(4L), Types.Int, isCoalescing: true));

        public Statement Read => HandBuiltRefinements.Evaluate(new LocalReferenceExpression(HandBuiltModel.Node(31), slot.Local, Types.Int));

        public Statement Clear => Write(absence);

        public Statement Write(Expression value)
        {
            return HandBuiltRefinements.Evaluate(HandBuiltRefinements.Assign(slot, value));
        }

        public void Check(bool refused, params Statement[] statements)
        {
            var findings = Types.Built.Analyze(new OptionalNarrowingAnalyzer(), HandBuiltModel.Block(statements));
            if(refused)
            {
                var finding = Assert.Single(findings);
                Assert.Equal("MIST0639", finding.Number.Value);
                Assert.Equal("optional-narrowing", finding.AnalyzerName);
                Assert.Equal("A write can make 'n' void before this read.", finding.Message);
                Assert.Equal(32, finding.Position().Start.Column);
            }
            else
            {
                Assert.Empty(findings);
            }
        }
    }
}