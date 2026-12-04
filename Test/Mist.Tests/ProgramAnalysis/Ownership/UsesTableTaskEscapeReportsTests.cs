using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.HandBuiltModel;
using static Mist.Tests.Helpers.StatementUsesFragments;
using static Mist.Tests.Helpers.UsesFragments;

namespace Mist.Tests.ProgramAnalysis.Ownership;

[Trait("Tier", "2")]
public sealed class UsesTableTaskEscapeReportsTests
{
    private readonly NestedFragments n = new();

    [Theory]
    [InlineData("pending alias", "alias", "task 'pending'")]
    [InlineData("pending ref return", "return", "task 'pending'")]
    [InlineData("pending assignment", "assign", "task 'pending'")]
    [InlineData("pending swap", "exchange", "task 'pending'")]
    [InlineData("pending replace", "exchange", "task 'pending'")]
    [InlineData("pending ref argument", "pass", "task 'pending'")]
    [InlineData("pending lambda capture", "capture", "a task it captures")]
    [InlineData("pending local function capture", "capture", "a task it captures")]
    [InlineData("pending method capture", "capture", "task 'pending'")]
    [InlineData("new alias", "alias", "this task")]
    [InlineData("new return", "return", "this task")]
    [InlineData("new assignment target", "assign", "this task")]
    [InlineData("new compound target", "assign", "this task")]
    [InlineData("new swap", "exchange", "this task")]
    [InlineData("new replace slot", "exchange", "this task")]
    [InlineData("new method capture", "capture", "this task")]
    [InlineData("new argument", "pass", "this task")]
    [InlineData("new constructor argument", "pass", "this task")]
    [InlineData("new index argument", "pass", "this task")]
    [InlineData("new receiver", "use", "this task")]
    [InlineData("new assignment value", "store", "this task")]
    [InlineData("implicit return", "return", "this task")]
    [InlineData("chain argument", "pass", "this task")]
    [InlineData("switch return", "return", "this task")]
    [InlineData("lifted return", "return", "this task")]
    [InlineData("spawned return", "return", "this task")]
    public void TheEscapeRowCarriesTheActionAndTaskPhrase(string form, string action, string phrase)
    {
        var u = n.U;
        var lender = u.Local("engine", u.F.Engine);
        var poll = n.Static("Poll", u.Pending, MemberSignature.Nothing, Taking("frozen", lender.Type));
        var made = Call(poll, null, Ref(lender));
        var pending = u.Local("pending", u.Pending);
        var read = Ref(pending);
        var spare = Ref(u.Local("spare", u.Pending));

        var (row, at) = form.StartsWith("pending", StringComparison.Ordinal)
            ? Pending(form, made, pending, read, spare)
            : Creating(form, made, spare, lender);

        Assert.Equal(RowReason.PendingTaskEscapes, row.Reason);
        Assert.Same(at, row.At);
        Assert.Equal(new Lending(new Place(lender), null), Assert.IsType<Lending>(row.Subject));
        Assert.Equal(new TaskEscape(action, phrase), row.Escape);
    }

    private (RowRefusal, object) Pending(string form, Expression made, LocalVariable pending, Expression read, Expression spare)
    {
        var u = n.U;
        var alias = new LocalVariable("alias", u.Pending) { IsRef = true };
        var signature = NestedFragments.Needing(new Need(pending, Holder.ReadonlyRef, AsLeaseArgument: false));
        var inspect = n.Static("Inspect", u.F.Int32, MemberSignature.Nothing, Taking("ref", u.Pending));
        var function = n.Static("InspectLater", u.F.Int32, signature);
        var lambda = n.Lambda(signature);
        var local = new LocalFunctionStatement(function, []);
        var (step, statement, at) = form switch
        {
            "pending alias" => (new FlowStep(FlowStepKind.Declare, Declare(alias, read), alias), (Statement?)null, (object)read),
            "pending ref return" => (new FlowStep(FlowStepKind.Evaluate, new ReturnStatement(read, u.Pending, isRef: true)), null, read),
            "pending lambda capture" => (new FlowStep(FlowStepKind.Evaluate, lambda), Run(lambda), lambda),
            "pending local function capture" => (new FlowStep(FlowStepKind.Evaluate, local), local, local),
            _ => (new FlowStep(FlowStepKind.Evaluate, Consumer()), null, read),
        };
        var body = Block(Declare(pending, made), statement ?? (step.Node as Statement ?? Run((Expression)step.Node)));

        return (Escape(step, n.View(body)), at);

        Expression Consumer()
        {
            return form switch
            {
                "pending assignment" => StoreFragments.Assign(read, spare),
                "pending swap" => StoreFragments.Swap(read, spare),
                "pending replace" => StoreFragments.Replace(read, spare),
                "pending ref argument" => Call(inspect, null, read),
                _ => new FunctionReferenceExpression(Node(), read, u.Drop, u.Top),
            };
        }
    }

    private (RowRefusal, object) Creating(string form, InvocationExpression made, Expression spare, LocalVariable lender)
    {
        var u = n.U;
        var alias = new LocalVariable("alias", u.Pending) { IsRef = true };
        var inspect = n.Static("Inspect", u.F.Int32, MemberSignature.Nothing, new Parameter("task", u.Pending));
        var constructor = new Constructor(u.Gauge.Name, u.Gauge, [new Parameter("task", u.Pending)], default) { DeclaringType = u.Gauge };
        var peek = n.Method(u.F.Model.Type("Task<>"), "Peek", u.F.Int32, MemberSignature.Nothing);
        var arm = new SwitchArm(Node(), new CatchAllPattern(Node(), u.F.Int32, null), null, made);
        var lifted = new AsyncExpression(Node(), made, u.Pending, isLift: true);
        var spawned = n.Spawn(new Need(lender, Holder.Frozen, AsLeaseArgument: true));
        var root = form switch
        {
            "new alias" => (object)Declare(alias, new ImplicitConversionExpression(Node(), made, made.Type, [])),
            "new return" => new ReturnStatement(made, u.Pending),
            "new assignment target" => StoreFragments.Assign(made, spare),
            "new compound target" => StoreFragments.Compound(made, spare),
            "new swap" => StoreFragments.Swap(made, spare),
            "new replace slot" => StoreFragments.Replace(made, spare),
            "new method capture" => new FunctionReferenceExpression(Node(), made, u.Drop, u.Top),
            "new argument" => Call(inspect, null, made),
            "new constructor argument" => New(u.Gauge, constructor, [made]),
            "new index argument" => new IndexExpression(Node(), spare, made, u.F.Int32),
            "new receiver" => Call(peek, made),
            "new assignment value" => StoreFragments.Assign(spare, made),
            "switch return" => new ReturnStatement(new SwitchExpression(Node(), Literal(u.F.Int32, 1L), [arm], u.Pending), u.Pending),
            "lifted return" => new ReturnStatement(lifted, u.Pending),
            "spawned return" => new ReturnStatement(spawned, u.Pending),
            _ => made,
        };
        var view = n.View(root);
        view = form switch
        {
            "chain argument" => view with { Body = Block() },
            "implicit return" => view with { Body = made, Returns = new BodyResult(u.Pending, false) },
            _ => view,
        };

        var at = form switch
        {
            "lifted return" => (Expression)lifted,
            "spawned return" => spawned,
            _ => made,
        };

        return (Escape(new FlowStep(FlowStepKind.Evaluate, at), view), at);
    }

    private static RowRefusal Escape(FlowStep step, BodyView view)
    {
        return Assert.Single(UsesTable.Of(step, view).SelectMany(call => call.Refused));
    }
}