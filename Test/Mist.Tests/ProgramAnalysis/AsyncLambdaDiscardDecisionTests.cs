using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

/// <summary>
/// An async lambda's delegate returns a task whose payload is the body's result (first-class-functions
/// 9.2 and 9.6), so it returns nothing exactly when that payload is void. A synchronous lambda's
/// delegate returns its own return type, so one that returns a task returns that task.
/// </summary>
[Trait("Tier", "1")]
public sealed class AsyncLambdaDiscardDecisionTests
{
    private readonly LifetimeFragments f = new();

    [Theory]
    [InlineData(false, "void", true)]
    [InlineData(false, "task-of-void", false)]
    [InlineData(true, "task-of-void", true)]
    [InlineData(true, "task-of-token", false)]
    public void ALambdaReturnsNothingOnlyWhenWhatItsDelegateYieldsIsVoid(bool isAsync, string returned, bool nothing)
    {
        var lambda = new LambdaExpression(HandBuiltModel.Node(), [], f.Call(f.Make), null, false, f.Model.Interner.GetOrCreateFunctionType([], Returned(returned)))
        {
            IsAsync = isAsync,
        };

        Assert.Equal(nothing, EndedValues.ReturnsNothing(lambda));
    }

    [Theory]
    [InlineData(false, "void", true)]
    [InlineData(true, "task-of-void", true)]
    [InlineData(false, "task-of-void", false)]
    [InlineData(true, "task-of-token", false)]
    public void AnExpressionLambdaDiscardsItsResultExactlyWhenItReturnsNothing(bool isAsync, string returned, bool discards)
    {
        var result = f.Call(f.Make);
        var lambda = new LambdaExpression(HandBuiltModel.Node(), [], result, null, false, f.Model.Interner.GetOrCreateFunctionType([], Returned(returned)))
        {
            IsAsync = isAsync,
        };
        var plan = new LifetimePlan(new FlowGraphs(), new Dictionary<LocalVariable, LocalDeclarationStatement>());

        plan.DiscardAt(new FlowGraphs(), lambda);

        Assert.Same(discards ? result : null, EndedValues.DiscardedBy(lambda));
        Assert.Equal(discards, plan.EndsAtStatement(result));
    }

    [Theory]
    [InlineData(false, "void", "call", true)]
    [InlineData(true, "task-of-void", "call", false)]
    [InlineData(false, "void", "coalesce", true)]
    [InlineData(true, "task-of-void", "coalesce", false)]
    public void OnlyASynchronousLambdaEndsADiscardedTaskWhereItStands(bool isAsync, string returned, string shape, bool endsInPlace)
    {
        var later = new Method("Later", f.Task, [], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink };
        Expression pending = shape == "call" ? f.Call(later) : new CoalesceExpression(HandBuiltModel.Node(), f.Call(later), f.Call(later), f.Task);
        var lambda = new LambdaExpression(HandBuiltModel.Node(), [], pending, null, false, f.Model.Interner.GetOrCreateFunctionType([], Returned(returned)))
        {
            IsAsync = isAsync,
        };
        var plan = new LifetimePlan(new FlowGraphs(), new Dictionary<LocalVariable, LocalDeclarationStatement>());

        plan.DiscardAt(new FlowGraphs(), lambda);

        Assert.Same(pending, EndedValues.DiscardedBy(lambda));
        Assert.Same(endsInPlace ? null : pending, EndedValues.AwaitedBy(new FlowGraphs(), lambda));
        Assert.Equal(endsInPlace, plan.EndsAtStatement(pending));
    }

    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 0)]
    public void AnAsyncLambdaCompletesNoTaskInsideTheValueItDiscards(bool isAsync, int completed)
    {
        var later = new Method("Later", f.Task, [], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink };
        var chosen = new CoalesceExpression(HandBuiltModel.Node(), f.Call(later), LifetimeFragments.Ref(f.Local("kept", f.Task)), f.Task);
        var lambda = new LambdaExpression(HandBuiltModel.Node(), [], chosen, null, false,
            f.Model.Interner.GetOrCreateFunctionType([], Returned(isAsync ? "task-of-void" : "void")))
        {
            IsAsync = isAsync,
        };
        var plan = new LifetimePlan(new FlowGraphs(), new Dictionary<LocalVariable, LocalDeclarationStatement>());

        plan.DiscardAt(new FlowGraphs(), lambda);

        Assert.Null(EndedValues.AwaitedBy(new FlowGraphs(), lambda));
        Assert.Equal(completed, plan.Discarded.Count());
    }

    private IMistType Returned(string returned)
    {
        return returned switch
        {
            "void" => f.Void,
            "task-of-void" => TaskOf(f.Void),
            _ => TaskOf(f.Token),
        };
    }

    private IMistType TaskOf(IMistType result)
    {
        return f.Model.Interner.GetOrCreateConstructedType(f.Model.Type("Task<>"), [result]);
    }
}