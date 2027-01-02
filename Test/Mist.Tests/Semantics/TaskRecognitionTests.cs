using System.Reflection;
using Mist.Generated;
using Mist.ProgramModel;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "1")]
public sealed class TaskRecognitionTests
{
    private static readonly ClassType Text = HandBuiltModel.Class("Text");

    [Theory]
    [InlineData("Standard", "Task<>", 1, true, false)]
    [InlineData("Standard", "ValueTask<>", 1, true, true)]
    [InlineData("Standard", "Task<>", 0, false, false)]
    [InlineData("Standard", "ValueTask<>", 0, false, false)]
    [InlineData("Standard", "Task<>", 2, false, false)]
    [InlineData("Standard", "ValueTask<>", 2, false, false)]
    [InlineData("Standard", "task<>", 1, false, false)]
    [InlineData("Standard", "valueTask<>", 1, false, false)]
    [InlineData("Standard", "Task", 1, false, false)]
    [InlineData("Standard", "ValueTask", 1, false, false)]
    [InlineData("Probe", "Task<>", 1, false, false)]
    [InlineData("Probe", "ValueTask<>", 1, false, false)]
    public void ATaskIsAConstructionOfStandardsOwnOverOneArgument(string owner, string name, int arity, bool isTask, bool isValueTask)
    {
        var type = new ConstructedType(Declared(name, owner), [.. Enumerable.Repeat(Text, arity)]);

        Assert.Same(isTask ? Text : null, TaskResult.Of(type));
        Assert.Equal((isTask, isValueTask), (TaskResult.IsTask(type), TaskResult.IsValueTask(type)));
        Assert.Equal(isTask, TaskResult.Awaits(type));
        Assert.Same(isTask ? Text : type, TaskResult.Yielded(type, isAsync: true));
        Assert.Same(type, TaskResult.Yielded(type, isAsync: false));
    }

    [Theory]
    [InlineData("Task<>")]
    [InlineData("ValueTask<>")]
    public void TheOpenDeclarationIsNoTaskAndOnlyOneLayerIsYielded(string name)
    {
        var declaration = Declared(name);
        var inner = Task(name);
        var nested = new ConstructedType(declaration, [inner]);

        Assert.False(TaskResult.IsTask(declaration));
        Assert.Same(declaration, TaskResult.Yielded(declaration, isAsync: true));
        Assert.Same(inner, TaskResult.Yielded(nested, isAsync: true));
    }

    [Theory]
    [InlineData("Standard", "Task", true)]
    [InlineData("Standard", "ValueTask", true)]
    [InlineData("Standard", "task", false)]
    [InlineData("Standard", "Later", false)]
    [InlineData("Probe", "Task", false)]
    [InlineData("Probe", "ValueTask", false)]
    public void OnlyStandardsOwnAliasesAreSeenThrough(string owner, string name, bool seenThrough)
    {
        var target = Task("Task<>");
        var alias = Alias(name, target, owner);

        Assert.Same(seenThrough ? target : alias, TaskResult.Unaliased(alias));
        Assert.Null(TaskResult.Of(alias));
        Assert.False(TaskResult.Awaits(alias));
    }

    [Fact]
    public void AnAliasIsSeenThroughOnceAndOnlyToAConstruction()
    {
        var unresolved = Alias("Task", aliased: null);
        var plain = Alias("Task", Text);
        var outer = Alias("Task", Alias("ValueTask", Task("ValueTask<>")));

        Assert.All([unresolved, plain, outer], alias => Assert.Same(alias, TaskResult.Unaliased(alias)));
        Assert.Same(Text, TaskResult.Unaliased(Text));
        Assert.All([unresolved, plain, outer], alias => Assert.False(TaskResult.Awaits(alias)));
    }

    [Fact]
    public void AUnionWaitsWhenAnyMemberDoesHoweverItIsNamedOrNarrowed()
    {
        var task = Task("ValueTask<>");
        var union = new UnionType([Text, task]);
        var nested = new UnionType([Text, new UnionType([Text, HandBuiltModel.Refined(Alias("Later", union, "Probe"))])]);

        Assert.All<IMistType>([union, nested, HandBuiltModel.Refined(task)], type => Assert.False(TaskResult.IsTask(type)));
        Assert.All([union, nested, new UnionType([task, Text])], type => Assert.True(TaskResult.Awaits(type)));
        Assert.False(TaskResult.Awaits(new UnionType([Text, HandBuiltModel.Class("Other")])));
        Assert.False(TaskResult.Awaits(new ConstructedType(HandBuiltModel.Class("List<>"), [task])));
    }

    [Theory]
    [InlineData("Task<>", true)]
    [InlineData("ValueTask<>", true)]
    [InlineData("Task<>", false, "Probe")]
    [InlineData("Task<>", false, "Standard", "drop")]
    [InlineData("Task<>", false, "Standard", "Drop", 1)]
    [InlineData("Task<>", false, "Standard", "Drop", 0, false)]
    [InlineData("Task", false)]
    [InlineData("List<>", false)]
    [InlineData(null, false)]
    public void OnlyTheParameterlessIntrinsicDropOfATaskIsOne(
        string? declaring, bool expected, string owner = "Standard", string name = "Drop", int parameters = 0, bool isIntrinsic = true)
    {
        var method = Method(name, declaring is null ? null : Declared(declaring, owner), parameters, isIntrinsic);
        var task = new LiteralExpression(HandBuiltModel.Node(), null, Text);

        Assert.Equal(expected, TaskResult.IsDrop(method));
        Assert.Same(expected ? task : null, TaskResult.Dropped(Call(Access(task), method)));
    }

    [Fact]
    public void OnlyAMemberCallOfTheSelectedDropDropsItsReceiver()
    {
        var drop = Method("Drop", Declared("Task<>"));
        var task = new LiteralExpression(HandBuiltModel.Node(), null, Text);
        var access = Access(task);

        Assert.Same(task, TaskResult.Dropped(Call(access, drop)));
        Assert.Null(TaskResult.Dropped(access));
        Assert.Null(TaskResult.Dropped(Call(access, method: null)));
        Assert.Null(TaskResult.Dropped(Call(task, drop)));
        Assert.Null(TaskResult.Dropped(Call(Call(access, drop), drop)));
    }

    [Fact]
    public void AnAbsentInputIsNoTask()
    {
        Assert.Null(TaskResult.Of(null!));
        Assert.Null(TaskResult.Unaliased(null!));
        Assert.Null(TaskResult.Yielded(null!, isAsync: true));
        Assert.Null(TaskResult.Dropped(null!));
        Assert.Equal([false, false, false, false],
            [TaskResult.IsTask(null!), TaskResult.IsValueTask(null!), TaskResult.Awaits(null!), TaskResult.IsDrop(null!)]);
    }

    [Fact]
    public void TheSelectedTargetHoldsTheRules()
    {
        var target = GetType().Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "ProgramModelTarget").Value;

        Assert.All([typeof(TaskRecognition), typeof(TaskCallLog)], type => Assert.Equal(target, type.Assembly.GetName().Name));
    }

    private static ClassType Declared(string name, string owner = "Standard")
    {
        return new ClassType(name, owner, new Scope(null), null, null);
    }

    private static ConstructedType Task(string name)
    {
        return new ConstructedType(Declared(name), [Text]);
    }

    private static TypeAlias Alias(string name, IMistType? aliased, string owner = "Standard")
    {
        return new TypeAlias(name, owner, null, null, new TypeAliasDeclarationNode()) { AliasedType = aliased };
    }

    private static Method Method(string name, ClassType? declaring, int parameters = 0, bool isIntrinsic = true)
    {
        return new Method(name, Text, [.. Enumerable.Range(0, parameters).Select(_ => new Parameter("value", Text))], new MemberModifiers { IsIntrinsic = isIntrinsic })
        {
            DeclaringType = declaring,
        };
    }

    private static MemberAccessExpression Access(Expression receiver)
    {
        return new MemberAccessExpression(HandBuiltModel.Node(), receiver, "Drop", Text);
    }

    private static InvocationExpression Call(Expression callee, Method? method)
    {
        return new InvocationExpression(HandBuiltModel.Node(), callee, [], Text, method, parameterTypes: null);
    }
}