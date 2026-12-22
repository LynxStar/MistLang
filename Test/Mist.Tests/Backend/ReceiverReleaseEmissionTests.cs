using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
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

    private static string Emit(params Statement[] statements)
    {
        var body = HandBuiltModel.Block(statements);
        using var active = LifetimeLowering.Enter(LocalLifetimes.Plan(body));
        return string.Join("\n", Emitted(body).Split('\n').Select(line => line.TrimStart()));
    }

    private InvocationExpression Ready(int id)
    {
        var ready = new Method("Ready", f.Boolean, [], default) { DeclaringType = f.Token };
        var callee = new MemberAccessExpression(HandBuiltModel.Node(), f.New(id), ready.Name, f.Boolean);
        return new InvocationExpression(HandBuiltModel.Node(), callee, [], f.Boolean, ready, []);
    }

    private Block Branch(string name)
    {
        return HandBuiltModel.Block(Run(f.Call(f.Take, Ref(f.Local(name)))));
    }
}