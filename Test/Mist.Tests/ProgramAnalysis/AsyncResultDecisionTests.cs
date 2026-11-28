using Mist.ProgramAnalysis;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.OwnedSlotFragments;

namespace Mist.Tests.ProgramAnalysis;

/// <summary>
/// Ownership-v3 Requirement 12.1: a <c>Task</c> may be awaited more than once, so an async member, local function, lambda or
/// block whose task answers an owned value is refused, and awaiting such a task is no second fault. A <c>ValueTask</c>,
/// whose result only consuming the task reaches, and a copyable result are admitted.
/// </summary>
[Trait("Tier", "1")]
public sealed class AsyncResultDecisionTests
{
    private readonly PendingTaskFragments f = new();

    [Theory]
    [InlineData(true, "Engine", true)]
    [InlineData(true, "Int32", false)]
    [InlineData(false, "Engine", false)]
    public void AnAsyncMethodIsRefusedExactlyWhenItsTaskAnswersAnOwnedValue(bool isAsync, string result, bool refused)
    {
        var method = new Method("Make", f.TaskOf(Result(result)), [], new MemberModifiers { IsAsync = isAsync });

        Assert.Equal(refused, AsyncResults.Refuses(method, f.Owned.Clones()));
    }

    [Theory]
    [InlineData("Return", true, true)]
    [InlineData("LocalFunctionResult", true, true)]
    [InlineData("LocalFunctionResult", false, false)]
    [InlineData("Property", true, false)]
    public void AnAsyncResultSiteOfAnOwnedValueIsRefused(string kind, bool isAsync, bool refused)
    {
        var site = new DeclarationSite(Enum.Parse<SiteKind>(kind), "Make", f.Owned.Engine, new WrittenTier(Tier.None, WritesKeyword: false), HandBuiltModel.Node(), IsAsync: isAsync);

        Assert.Equal(refused, AsyncResults.Refuses(site, f.Owned.Clones()));
    }

    [Theory]
    [InlineData(false, false, true)]
    [InlineData(true, false, false)]
    [InlineData(true, true, true)]
    public void AnAsyncLambdaIsJudgedWhereNoWrittenTypeGaveItsTask(bool targeted, bool inferred, bool refused)
    {
        var lambda = new LambdaExpression(HandBuiltModel.Node(), [], null, HandBuiltModel.Block(), isStatic: false, new FunctionType([], f.TaskOf(f.Owned.Engine)))
        {
            IsAsync = true,
            IsTargetTyped = targeted,
            ResultInferred = inferred,
        };

        Assert.Equal(refused, AsyncResults.Refuses(lambda, f.Owned.Clones()));
    }

    [Theory]
    [InlineData(false, false, true)]
    [InlineData(false, true, false)]
    [InlineData(true, false, false)]
    public void AnAsyncBlockIsRefusedOnlyForATaskNoWrittenTypeGave(bool valueTask, bool targeted, bool refused)
    {
        var task = valueTask ? ValueTaskOf(f.Owned.Engine) : f.TaskOf(f.Owned.Engine);
        var block = new AsyncBlockExpression(HandBuiltModel.Node(), HandBuiltModel.Block(), task, valueTask) { IsTargetTyped = targeted };

        Assert.Equal(refused, AsyncResults.Refuses(block, f.Owned.Clones()));
    }

    [Theory]
    [InlineData("Engine", true)]
    [InlineData("Int32", false)]
    public void AwaitingATaskOfAnOwnedValueIsRefusedAtTheTaskNotAtTheAwait(string result, bool refused)
    {
        var task = Local("t", f.TaskOf(Result(result)));

        Assert.Equal(refused, TaskSources.AwaitsRefused(f.Await(Ref(task))));
    }

    private IMistType Result(string name)
    {
        return name == "Engine" ? f.Owned.Engine : f.Owned.Int32;
    }

    private IMistType ValueTaskOf(IMistType result)
    {
        var definition = ((ConstructedType)f.ValueTask).Definition;
        return f.Owned.Model.Interner.GetOrCreateConstructedType(definition, [result]);
    }
}