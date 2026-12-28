using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Content;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.OwnedSlotFragments;
using static Mist.Tests.Helpers.PendingTaskFragments;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class PendingTaskDecisionTests
{
    private readonly PendingTaskFragments f = new();
    private readonly LocalVariable e;

    public PendingTaskDecisionTests()
    {
        e = Local("e", f.Owned.Engine, infers: true);
    }

    [Fact]
    public void AnAwaitedTaskCompletesAtItsAwait()
    {
        var call = Invoke(f.Work, inAsync: true, Ref(e));
        var awaited = f.Await(call);

        Assert.Equal(new TaskHome(TaskHomeKind.Now, awaited), Home(call, Run(awaited)));
    }

    [Fact]
    public void ASyncContextSettlesATaskItDoesNotAwait()
    {
        var call = Invoke(f.Work, inAsync: false, Ref(e));

        Assert.Equal(new TaskHome(TaskHomeKind.Now, call), Home(call, Declare(Local("t", f.Task), call)));
    }

    [Fact]
    public void ASuppressionInASyncContextLeavesTheTaskToItsHolder()
    {
        var call = Invoke(f.Work, inAsync: false, Ref(e));
        var t = Local("t", f.Task);
        var declaration = Declare(t, new AsyncExpression(HandBuiltModel.Node(), call, f.Task, isLift: false));

        Assert.Equal(new TaskHome(TaskHomeKind.Holder, declaration, t), Home(call, declaration));
    }

    [Fact]
    public void ALocalHoldsTheTaskItIsAssigned()
    {
        var call = Invoke(f.Work, inAsync: true, Ref(e));
        var t = Local("t", f.Task);
        var assignment = Assign(Ref(t), call);

        Assert.Equal(new TaskHome(TaskHomeKind.Holder, assignment, t), Home(call, Run(assignment)));
    }

    [Fact]
    public void ASplitTargetHoldsItsElement()
    {
        var call = Invoke(f.Work, inAsync: true, Ref(e));
        var t = Local("t", f.Task);
        var split = new TupleDeconstructionStatement([Local("n", f.Owned.Int32), t], Literal(Tuple(f.Owned.Int32, f.Task), new LiteralExpression(HandBuiltModel.Node(), 1, f.Owned.Int32), call));

        Assert.Equal(new TaskHome(TaskHomeKind.Holder, new TaskSplit(split, 1), t), Home(call, split));
    }

    [Fact]
    public void ADiscardedTaskIsAwaitedAtTheEndOfItsBlock()
    {
        var call = Invoke(f.Work, inAsync: true, Ref(e));
        var block = HandBuiltModel.Block(Run(call));

        Assert.Equal(new TaskHome(TaskHomeKind.Block, block), TaskHomes.Of(call, Parents(block)));
    }

    [Fact]
    public void AnElementOfAnAwaitedWhenAllCompletesAtThatAwait()
    {
        var call = Invoke(f.Work, inAsync: true, Ref(e));
        var whenAll = Invoke(new Method("WhenAll", f.Task, [Tiered("tasks", f.Owned.Int32, OwnershipKind.Unrestricted)], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Definition },
            inAsync: true, new ArrayLiteralExpression(HandBuiltModel.Node(), f.Task, [call], f.Owned.Int32));
        var awaited = f.Await(whenAll);

        Assert.Equal(new TaskHome(TaskHomeKind.Now, awaited), Home(call, Run(awaited)));
    }

    [Fact]
    public void OnlyTheResultOfAnArmCarriesTheTaskToTheReturn()
    {
        var result = Invoke(f.Work, inAsync: true, Ref(e));
        var guard = Invoke(f.Work, inAsync: true, Ref(e));
        var match = new CatchAllPattern(HandBuiltModel.Node(), e.Type, null);
        var arm = new SwitchArm(HandBuiltModel.Node(), match, guard, result);
        var choice = new SwitchExpression(HandBuiltModel.Node(), Ref(e), [arm], f.Task);
        var returned = new ReturnStatement(choice, f.Task);
        var parents = Parents(returned);
        var selected = TaskUse.Of(result, parents.GetValueOrDefault);
        var tested = TaskUse.Of(guard, parents.GetValueOrDefault);

        Assert.Equal(TaskRole.Selection, selected.FirstHolder.Role);
        Assert.Same(returned, selected.Escaping.Site);
        Assert.Same(returned, selected.Carried.Site);
        Assert.Same(arm, tested.Escaping.Site);
        Assert.Same(arm, tested.Carried.Site);
    }

    [Fact]
    public void SuppressionIsPartOfTheProducerAndStopsParameterTransfer()
    {
        var call = Invoke(f.Work, inAsync: false, Ref(e));
        var wrapper = new AsyncExpression(HandBuiltModel.Node(), call, f.Task, isLift: false);
        var returned = new ReturnStatement(wrapper, f.Task);
        var parents = Parents(returned);
        var use = TaskUse.Of(call, parents.GetValueOrDefault);

        Assert.Same(returned, use.FirstHolder.Site);
        Assert.Same(returned, use.Escaping.Site);
        Assert.Same(wrapper, use.Carried.Site);
    }

    [Theory]
    [InlineData("return")]
    [InlineData("argument")]
    [InlineData("WhenAny element")]
    [InlineData("local of a type that is no task")]
    public void ATaskAnywhereElseEscapes(string where)
    {
        var call = Invoke(f.Work, inAsync: true, Ref(e));
        var keep = Async("Keep", f.Task, Tiered("t", f.Task, OwnershipKind.Unrestricted));
        var whenAny = new Method("WhenAny", f.Task, [Tiered("tasks", f.Owned.Int32, OwnershipKind.Unrestricted)], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Definition };
        Statement statement = where switch
        {
            "return" => new ReturnStatement(call, f.Task),
            "argument" => Run(Invoke(keep, inAsync: true, call)),
            "WhenAny element" => Run(f.Await(Invoke(whenAny, inAsync: true, new ArrayLiteralExpression(HandBuiltModel.Node(), f.Task, [call], f.Owned.Int32)))),
            _ => Declare(Local("o", f.Owned.Int32), call),
        };

        Assert.Equal(TaskHomeKind.Escapes, Home(call, statement).Kind);
    }

    private static TaskHome Home(Expression task, Statement statement)
    {
        return TaskHomes.Of(task, Parents(HandBuiltModel.Block(statement)));
    }

    private static Dictionary<object, object> Parents(object root)
    {
        var parents = new Dictionary<object, object>(ReferenceEqualityComparer.Instance);

        foreach(var node in BodyWalker.DescendantsAndSelf(root))
        {
            foreach(var child in BodyWalker.ChildrenOf(node))
            {
                parents[child] = node;
            }
        }

        return parents;
    }
}