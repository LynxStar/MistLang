using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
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
    [InlineData("unresolved method group", "capture", "this task")]
    [InlineData("new argument", "pass", "this task")]
    [InlineData("new constructor argument", "pass", "this task")]
    [InlineData("new initializer argument", "pass", "this task")]
    [InlineData("new index argument", "pass", "this task")]
    [InlineData("new binary argument", "pass", "this task")]
    [InlineData("new conversion argument", "pass", "this task")]
    [InlineData("new cast argument", "pass", "this task")]
    [InlineData("new receiver", "use", "this task")]
    [InlineData("new extension property receiver", "use", "this task")]
    [InlineData("new assignment value", "store", "this task")]
    [InlineData("implicit return", "return", "this task")]
    [InlineData("chain argument", "pass", "this task")]
    [InlineData("switch local", "store", "this task")]
    [InlineData("WhenAll array", "store", "this task")]
    [InlineData("switch return", "return", "this task")]
    [InlineData("switch scrutinee", "store", "this task")]
    [InlineData("switch guard", "store", "this task")]
    [InlineData("coalesced return", "return", "this task")]
    [InlineData("cast return", "return", "this task")]
    [InlineData("as return", "return", "this task")]
    [InlineData("suppressed return", "return", "this task")]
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
            _ => (new FlowStep(FlowStepKind.Evaluate, consumer()), null, read),
        };
        var body = Block(Declare(pending, made), statement ?? step.Node as Statement ?? Run((Expression)step.Node));

        return (Escape(step, n.View(body)), at);

        Expression consumer()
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
        var taskDefinition = u.F.Model.Type("Task<>");
        var peek = n.Method(taskDefinition, "Peek", u.F.Int32, MemberSignature.Nothing);
        var status = u.Property(taskDefinition, "Status", u.F.Int32, ThisTier.ReadonlyRef);
        var collection = Ref(u.Local("collection", u.Gauge));
        var taskParameter = new Parameter("task", u.Pending);
        var optional = u.F.Model.Interner.GetOrCreateUnionType([u.Pending, u.F.Model.Type("Void")]);
        var scrutinee = Literal(u.F.Int32, 1L);
        var match = new CatchAllPattern(Node(), scrutinee.Type, null);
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
            "unresolved method group" => new ErrorExpression(Node(), [new MethodGroupExpression(Node(), made, peek.Name, [peek], null)]),
            "new argument" => Call(inspect, null, made),
            "new constructor argument" => New(u.Gauge, constructor, [made]),
            "new initializer argument" => New(u.Gauge, null, [], new ObjectInitializerAssignment(Node(), null, made, null,
                n.Method(u.Gauge, "Add", u.F.Model.Type("Void"), NestedFragments.Level(ThisTier.Borrowed), taskParameter))),
            "new index argument" => new IndexExpression(Node(), collection, made, u.F.Int32)
            {
                Indexer = u.Indexer(u.Gauge, ThisTier.ReadonlyRef, taskParameter),
                ParameterType = taskParameter.Type,
            },
            "new binary argument" => new BinaryExpression(Node(), collection, BinaryOperatorKind.Add, made, u.Gauge)
            {
                Operator = new Operator(OperatorKind.Plus, u.Gauge, [new Parameter("left", u.Gauge), taskParameter], new MemberModifiers { IsStatic = true })
                {
                    DeclaringType = u.Gauge,
                },
                ParameterTypes = [u.Gauge, u.Pending],
            },
            "new conversion argument" => new ImplicitConversionExpression(Node(), made, u.Gauge, conversion(isImplicit: true)),
            "new cast argument" => new CastExpression(Node(), made, u.Gauge, conversion(isImplicit: false), u.Gauge),
            "new receiver" => Call(peek, made),
            "new extension property receiver" => new ExtensionPropertyAccessExpression(Node(), made, status, "TaskExtensions", status.Type),
            "new assignment value" => StoreFragments.Assign(spare, made),
            "switch local" => Declare(u.Local("task", u.Pending), new SwitchExpression(Node(), scrutinee, [new SwitchArm(Node(), match, null, made)], u.Pending)),
            "WhenAll array" => u.Await(Call(new Method("WhenAll", u.Pending, [taskParameter], new MemberModifiers { IsStatic = true })
            { DeclaringType = taskDefinition, TaskCombiner = TaskCombiner.All }, null,
                new ArrayLiteralExpression(Node(), u.Pending, [made], u.Top))),
            "switch return" => new ReturnStatement(new SwitchExpression(Node(), scrutinee, [new SwitchArm(Node(), match, null, made)], u.Pending), u.Pending),
            "switch scrutinee" => new ReturnStatement(
                new SwitchExpression(Node(), made, [new SwitchArm(Node(), new CatchAllPattern(Node(), u.Pending, null), null, spare)], u.Pending), u.Pending),
            "switch guard" => new ReturnStatement(new SwitchExpression(Node(), scrutinee, [new SwitchArm(Node(), match, made, spare)], u.Pending), u.Pending),
            "coalesced return" => new ReturnStatement(new CoalesceExpression(Node(), Ref(u.Local("maybe", optional)), made, u.Pending), u.Pending),
            "cast return" => new ReturnStatement(new CastExpression(Node(), made, u.Top, [], u.Top), u.Top),
            "as return" => new ReturnStatement(new AsExpression(Node(), made, u.Top, AsConversionKind.Widening, null, u.Top), u.Top),
            "suppressed return" => new ReturnStatement(new AsyncExpression(Node(), made, u.Pending, isLift: false), u.Pending),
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

        ConversionFunction[] conversion(bool isImplicit)
        {
            var called = new CastOperator(u.Gauge, taskParameter, isImplicit, new MemberModifiers { IsStatic = true }) { DeclaringType = u.Gauge };

            return [new ConversionFunction(called, u.Pending, u.Gauge)];
        }
    }

    private static RowRefusal Escape(FlowStep step, BodyView view)
    {
        return Assert.Single(UsesTable.Of(step, view).SelectMany(call => call.Refused));
    }
}