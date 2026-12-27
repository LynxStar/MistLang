using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class DiscardedLifetimePlanTests
{
    private readonly LifetimeFragments f = new();

    [Theory]
    [InlineData("class", SubstructuralDiscipline.Linear, true)]
    [InlineData("struct", SubstructuralDiscipline.Linear, true)]
    [InlineData("class", SubstructuralDiscipline.Relevant, true)]
    [InlineData("class", SubstructuralDiscipline.Affine, false)]
    [InlineData("class", SubstructuralDiscipline.None, false)]
    public void ADiscardedReplaceEndsOnlyValuesThatOweRelease(string shape, SubstructuralDiscipline discipline, bool releases)
    {
        var type = f.DisciplinedValue(shape, discipline);
        var replace = new ReplaceExpression(HandBuiltModel.Node(), Ref(f.Local("slot", type)), Fresh(type), type);
        var plan = new LifetimePlan(new FlowGraphs(), new Dictionary<LocalVariable, LocalDeclarationStatement>());

        plan.DiscardAt(new FlowGraphs(), Run(replace));

        Assert.Equal(releases, plan.EndsAtStatement(replace));
    }

    [Fact]
    public void ADiscardedFreshCallUsesTheSameStatementRelease()
    {
        var make = new Method("Make", f.Token, [], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink };
        var call = f.Call(make);
        var plan = new LifetimePlan(new FlowGraphs(), new Dictionary<LocalVariable, LocalDeclarationStatement>());

        plan.DiscardAt(new FlowGraphs(), Run(call));

        Assert.True(plan.EndsAtStatement(call));
    }

    [Theory]
    [InlineData("ref-call", false)]
    [InlineData("linear-parameter", true)]
    [InlineData("relevant-parameter", true)]
    [InlineData("affine-parameter", true)]
    [InlineData("relevant-or-void", true)]
    [InlineData("loop-step", true)]
    [InlineData("converted", true)]
    [InlineData("new", true)]
    [InlineData("clone", true)]
    [InlineData("void-lambda", true)]
    [InlineData("valued-lambda", false)]
    public void EachShapeOfADiscardedTemporaryEndsWhereItsDisciplineSays(string shape, bool releases)
    {
        var plan = new LifetimePlan(new FlowGraphs(), new Dictionary<LocalVariable, LocalDeclarationStatement>());
        var (site, ended) = Discarded(shape);

        plan.DiscardAt(new FlowGraphs(), site);

        Assert.Equal(releases, plan.EndsAtStatement(ended));
    }

    [Fact]
    public void EachArmOfADiscardedSwitchEndsItsOwnResult()
    {
        var first = new ReplaceExpression(HandBuiltModel.Node(), Ref(f.Local("slot")), f.New(1), f.Token);
        var second = new ReplaceExpression(HandBuiltModel.Node(), Ref(f.Local("slot")), f.New(2), f.Token);
        var choice = f.Selected("switch", first, second);
        var plan = new LifetimePlan(new FlowGraphs(), new Dictionary<LocalVariable, LocalDeclarationStatement>());

        plan.DiscardAt(new FlowGraphs(), Run(choice));

        Assert.True(plan.EndsAtStatement(first));
        Assert.True(plan.EndsAtStatement(second));
        Assert.False(plan.EndsAtStatement(choice));
    }

    [Fact]
    public void ADiscardedCoalesceOfFreshValuesEndsWhole()
    {
        var left = f.Call(new Method("Maybe", f.Optional(f.Token), [], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink });
        var coalesce = new CoalesceExpression(HandBuiltModel.Node(), left, f.New(2), f.Token);
        var plan = new LifetimePlan(new FlowGraphs(), new Dictionary<LocalVariable, LocalDeclarationStatement>());

        plan.DiscardAt(new FlowGraphs(), Run(coalesce));

        Assert.True(plan.EndsAtStatement(coalesce));
        Assert.False(plan.EndsAtStatement(left));
    }

    [Fact]
    public void ADiscardedCoalesceWithANamedLeftEndsOnlyItsRightOperand()
    {
        var named = Ref(f.Local("maybe", f.Optional(f.Token), OwnershipKind.Owned));
        var right = f.New(2);
        var coalesce = new CoalesceExpression(HandBuiltModel.Node(), named, right, f.Token);
        var plan = new LifetimePlan(new FlowGraphs(), new Dictionary<LocalVariable, LocalDeclarationStatement>());

        plan.DiscardAt(new FlowGraphs(), Run(coalesce));

        Assert.True(plan.EndsAtStatement(right));
        Assert.False(plan.EndsAtStatement(named));
        Assert.False(plan.EndsAtStatement(coalesce));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ADiscardedCoalesceEndsTheFreshLeftOnlyOnSelection(bool chained)
    {
        var optional = f.Optional(f.Token);
        var fresh = f.Call(new Method("Maybe", optional, [], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink });
        var named = Ref(f.Local("maybe", optional, OwnershipKind.Owned));
        var left = chained ? new CoalesceExpression(HandBuiltModel.Node(), named, fresh, optional) : (Expression)fresh;
        var right = chained ? f.New(2) : (Expression)Ref(f.Local("fallback", f.Token, OwnershipKind.Owned));
        var coalesce = new CoalesceExpression(HandBuiltModel.Node(), left, right, f.Token);
        var plan = new LifetimePlan(new FlowGraphs(), new Dictionary<LocalVariable, LocalDeclarationStatement>());

        plan.DiscardAt(new FlowGraphs(), Run(coalesce));

        Assert.Equal(chained ? SelectedRelease.Conditional : SelectedRelease.Always, plan.ReleaseOfSelection(left));
        Assert.Equal(SelectedRelease.Always, plan.ReleaseOfSelection(fresh));
        Assert.Equal(SelectedRelease.None, plan.ReleaseOfSelection(named));
        Assert.Equal(chained, plan.EndsAtStatement(right));
        Assert.False(plan.EndsAtStatement(fresh));
        Assert.False(plan.EndsAtStatement(coalesce));
        Assert.Contains(fresh, plan.Discarded);
    }

    [Fact]
    public void ADiscardedSwitchOfTasksIsBoundAndAwaitedWhole()
    {
        var slow = new Method("Slow", f.Task, [], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink };
        var first = f.Call(slow);
        var choice = f.Selected("switch", first, f.Call(slow));
        var plan = new LifetimePlan(new FlowGraphs(), new Dictionary<LocalVariable, LocalDeclarationStatement>());

        plan.DiscardAt(new FlowGraphs(), Run(choice));

        Assert.Equal(DiscardedLifetime.Scope, EndedValues.Discard(new FlowGraphs(), choice));
        Assert.False(plan.EndsAtStatement(first));
        Assert.Same(choice, Assert.Single(EndedValues.Ending(new FlowGraphs(), choice, scopeless: true)).Value);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ADiscardedCoalesceOfTasksIsAwaitedWholeWhereTheContextIsAsync(bool inAsyncContext)
    {
        var coalesce = Coalesce(Started(f.Optional(f.Task), inAsyncContext), Started(f.Task, inAsyncContext));
        var plan = new LifetimePlan(new FlowGraphs(), new Dictionary<LocalVariable, LocalDeclarationStatement>());

        plan.DiscardAt(new FlowGraphs(), Run(coalesce));

        Assert.Equal(inAsyncContext ? DiscardedLifetime.Scope : DiscardedLifetime.Statement, EndedValues.Discard(new FlowGraphs(), coalesce));
        Assert.Equal(!inAsyncContext, plan.EndsAtStatement(coalesce));
        Assert.Equal(inAsyncContext ? [coalesce] : [], EndedValues.AwaitedAtExit(new FlowGraphs(), coalesce));
        Assert.Same(coalesce, Assert.Single(EndedValues.Ending(new FlowGraphs(), coalesce, scopeless: true)).Value);
    }

    [Fact]
    public void ADiscardedCoalesceWithAHeldTaskAwaitsOnlyTheTasksItStarted()
    {
        var kept = Ref(f.Local("kept", f.Task));
        var maybe = Ref(f.Local("maybe", f.Optional(f.Task)));
        var picked = Started(f.Optional(f.Task), inAsyncContext: true);
        var waited = Started(f.Task, inAsyncContext: true);

        Assert.Equal([picked], EndedValues.AwaitedAtExit(new FlowGraphs(), Coalesce(picked, kept)));
        Assert.Equal([waited], EndedValues.AwaitedAtExit(new FlowGraphs(), Coalesce(maybe, waited)));
        Assert.Empty(EndedValues.AwaitedAtExit(new FlowGraphs(), Coalesce(maybe, kept)));
        Assert.Empty(EndedValues.AwaitedAtExit(new FlowGraphs(), Coalesce(maybe, Started(f.Task, inAsyncContext: false))));
    }

    [Fact]
    public void ADiscardedSwitchWithAHeldTaskAwaitsOnlyTheTasksItStarted()
    {
        var kept = Ref(f.Local("kept", f.Task));
        var maybe = Ref(f.Local("maybe", f.Optional(f.Task)));
        var started = Started(f.Task, inAsyncContext: true);

        Assert.Equal([started], EndedValues.AwaitedAtExit(new FlowGraphs(), f.Selected("switch", kept, started)));
        Assert.Equal([started], EndedValues.AwaitedAtExit(new FlowGraphs(), f.Selected("switch", started, kept)));
        Assert.Equal([started], EndedValues.AwaitedAtExit(new FlowGraphs(), f.Selected("switch", kept, Coalesce(maybe, started))));
        Assert.Empty(EndedValues.AwaitedAtExit(new FlowGraphs(), f.Selected("switch", kept, kept)));
    }

    [Theory]
    [InlineData("call", true)]
    [InlineData("replace", false)]
    [InlineData("combinator", false)]
    public void ADiscardedTaskOwesItsResultUnlessAnotherHolderMayHaveTakenIt(string shape, bool owes)
    {
        var task = f.TaskOf(f.Shared);
        var combined = new Method("WhenAny", task, [], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Model.Type("Task<>") };
        Expression discarded = shape switch
        {
            "call" => Started(task, inAsyncContext: true),
            "replace" => Replace(task),
            _ => f.Call(combined),
        };

        Assert.Equal(owes, EndedValues.OwesResult(new FlowGraphs(), discarded));
    }

    [Theory]
    [InlineData(false, true, true)]
    [InlineData(true, true, false)]
    [InlineData(false, false, false)]
    public void ANamedTaskIsDiscardedOnlyWhenACallMadeItAndNothingReadsIt(bool read, bool called, bool unread)
    {
        var task = f.TaskOf(f.Shared);
        var held = f.Local("held", task);
        var declaration = Declare(held, called ? Started(task, inAsyncContext: true) : Ref(f.Local("other", task)));
        var rest = f.Lambda(HandBuiltModel.Block(Run(read ? Ref(held) : f.Call(f.Risky))));

        Assert.Equal(unread, EndedValues.IsUnread(new FlowGraphs(), declaration, [rest]));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ADiscardedTasksResultDropIsAnExitEffect(bool named)
    {
        var task = f.TaskOf(f.Shared);
        var started = Started(task, inAsyncContext: true);
        var body = HandBuiltModel.Block(named ? Declare(f.Local("held", task), started) : Run(started));

        Assert.Same(f.Shared.MethodsList[0], Assert.Single(PurityJudge.ExitDropEffects(new FlowGraphs(), body, null)).Drop);
    }

    [Fact]
    public void AVoidLambdasDiscardedTaskReplaceEndsWhereItStands()
    {
        var replace = Replace(f.Task);
        var lambda = new LambdaExpression(HandBuiltModel.Node(), [], replace, null, false, f.Model.Interner.GetOrCreateFunctionType([], f.Void));
        var plan = new LifetimePlan(new FlowGraphs(), new Dictionary<LocalVariable, LocalDeclarationStatement>());

        plan.DiscardAt(new FlowGraphs(), lambda);

        Assert.True(plan.EndsAtStatement(replace));
    }

    [Fact]
    public void OnlyASettersExpressionBodyIsADiscardedRoot()
    {
        var body = f.Call(f.Make);
        var setter = new Property("Slot", f.Int32, default) { Setter = new PropertyAccessor { ExpressionBody = body } };
        var getter = new Property("Slot", f.Int32, default) { Getter = new PropertyAccessor { ExpressionBody = body } };

        Assert.Same(body, EndedValues.DiscardedRoot(setter, body));
        Assert.Null(EndedValues.DiscardedRoot(getter, body));
        Assert.Null(EndedValues.DiscardedRoot(null, body));
    }

    [Fact]
    public void ADiscardedReplaceOfATaskIsBoundAndAwaitedLikeADiscardedTaskCall()
    {
        var replace = new ReplaceExpression(HandBuiltModel.Node(), Ref(f.Local("pending", f.Task)), Fresh(f.Task), f.Task);
        var plan = new LifetimePlan(new FlowGraphs(), new Dictionary<LocalVariable, LocalDeclarationStatement>());

        plan.DiscardAt(new FlowGraphs(), Run(replace));

        Assert.Equal(DiscardedLifetime.Scope, EndedValues.Discard(new FlowGraphs(), replace));
        Assert.False(plan.EndsAtStatement(replace));
    }

    [Theory]
    [InlineData("return")]
    [InlineData("initializer")]
    [InlineData("argument")]
    public void AUsedReplaceDoesNotEndItsResult(string use)
    {
        var local = f.Local("slot", f.Token);
        var replace = new ReplaceExpression(HandBuiltModel.Node(), Ref(local), f.New(1), f.Token);
        var take = f.Function("Take", HandBuiltModel.Block(), Owned("value", f.Token));
        var statement = use switch
        {
            "return" => (Statement)Return(replace),
            "initializer" => Declare(f.Local("kept", f.Token), replace),
            _ => Run(f.Call(take, replace)),
        };
        var plan = new LifetimePlan(new FlowGraphs(), new Dictionary<LocalVariable, LocalDeclarationStatement>());

        plan.DiscardAt(new FlowGraphs(), statement);

        Assert.False(plan.EndsAtStatement(replace));
    }

    private (object Site, Expression Ended) Discarded(string shape)
    {
        switch(shape)
        {
            case "ref-call":
                var call = f.Call(new Method("Slot", f.Token, [], new MemberModifiers { IsStatic = true, IsRef = true }) { DeclaringType = f.Sink });
                return (Run(call), call);
            case "linear-parameter" or "relevant-parameter" or "affine-parameter":
                var parameter = new TypeParameter("T", 0, f.Sink.Scope, f.Sink);
                parameter.ConstraintsList.Add(new KeywordConstraint(shape switch
                {
                    "linear-parameter" => TypeParameterConstraintKind.Linear,
                    "relevant-parameter" => TypeParameterConstraintKind.Relevant,
                    _ => TypeParameterConstraintKind.Affine,
                }));
                return Replaced(parameter);
            case "relevant-or-void":
                return Replaced(f.Optional(f.Shared));
            case "loop-step":
                var step = Replace(f.Token);
                return (new ForStatement(null, f.Condition(), step, HandBuiltModel.Block()), step);
            case "converted":
                var converted = Converted(Replace(f.Token), "implicit");
                return (Run(converted), converted);
            case "new":
                var made = f.New(3);
                return (Run(made), made);
            case "clone":
                var clone = new CloneExpression(HandBuiltModel.Node(), Ref(f.Local("page")));
                return (Run(clone), clone);
            default:
                var result = Replace(f.Token);
                var type = f.Model.Interner.GetOrCreateFunctionType([], shape == "void-lambda" ? f.Void : f.Token);
                return (new LambdaExpression(HandBuiltModel.Node(), [], result, null, false, type), result);
        }
    }

    private static CoalesceExpression Coalesce(Expression left, Expression right)
    {
        return new CoalesceExpression(HandBuiltModel.Node(), left, right, right.Type);
    }

    private InvocationExpression Started(IMistType type, bool inAsyncContext)
    {
        var method = new Method("Start", type, [], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink };
        return new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), method), [], type, method, [])
        {
            InAsyncContext = inAsyncContext,
        };
    }

    private static (object Site, Expression Ended) Replaced(IMistType type)
    {
        var replace = Replace(type);
        return (Run(replace), replace);
    }

    private static ReplaceExpression Replace(IMistType type)
    {
        return new ReplaceExpression(HandBuiltModel.Node(), Ref(new LocalVariable("slot", type)), Fresh(type), type);
    }
}