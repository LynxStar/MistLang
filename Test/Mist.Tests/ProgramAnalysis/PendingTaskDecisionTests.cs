using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Content;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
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

        Assert.Equal(new TaskHome(TaskHomeKind.Now, awaited), TaskHomes.Of(call, Parents((call, awaited.Receiver), (awaited.Receiver, awaited))));
    }

    [Fact]
    public void ASyncContextSettlesATaskItDoesNotAwait()
    {
        var call = Invoke(f.Work, inAsync: false, Ref(e));

        Assert.Equal(new TaskHome(TaskHomeKind.Now, call), TaskHomes.Of(call, Parents((call, Declare(Local("t", f.Task), call)))));
    }

    [Fact]
    public void ASuppressionInASyncContextLeavesTheTaskToItsHolder()
    {
        var call = Invoke(f.Work, inAsync: false, Ref(e));
        var t = Local("t", f.Task);
        var wrapper = new AsyncExpression(HandBuiltModel.Node(), call, f.Task, isLift: false);
        var declaration = Declare(t, wrapper);

        Assert.Equal(new TaskHome(TaskHomeKind.Holder, declaration, t), TaskHomes.Of(call, Parents((call, wrapper), (wrapper, declaration))));
    }

    [Fact]
    public void ALocalHoldsTheTaskItIsAssigned()
    {
        var call = Invoke(f.Work, inAsync: true, Ref(e));
        var t = Local("t", f.Task);
        var assignment = Assign(Ref(t), call);

        Assert.Equal(new TaskHome(TaskHomeKind.Holder, assignment, t), TaskHomes.Of(call, Parents((call, assignment))));
    }

    [Fact]
    public void ASplitTargetHoldsItsElement()
    {
        var call = Invoke(f.Work, inAsync: true, Ref(e));
        var t = Local("t", f.Task);
        var split = new TupleDeconstructionStatement([Local("n", f.Owned.Int32), t], Literal(Tuple(f.Owned.Int32, f.Task), new LiteralExpression(HandBuiltModel.Node(), 1, f.Owned.Int32), call));

        Assert.Equal(new TaskHome(TaskHomeKind.Holder, new TaskSplit(split, 1), t), TaskHomes.Of(call, Parents((call, split.Initializer), (split.Initializer, split))));
    }

    [Fact]
    public void ADiscardedTaskIsAwaitedAtTheEndOfItsBlock()
    {
        var call = Invoke(f.Work, inAsync: true, Ref(e));
        var discard = Run(call);
        var block = HandBuiltModel.Block(discard);

        Assert.Equal(new TaskHome(TaskHomeKind.Block, block), TaskHomes.Of(call, Parents((call, discard), (discard, block))));
    }

    [Theory]
    [InlineData("WhenAll", true)]
    [InlineData("WhenAny", false)]
    [InlineData("unrelated WhenAll", false)]
    public void OnlyTheAllCombinerSettlesEveryElementAtItsAwait(string operation, bool settles)
    {
        var call = Invoke(f.Work, inAsync: true, Ref(e));
        var tasks = new ConstructedType(f.Owned.Model.Type("Array<,>"), [f.Task, new UnknownValueType(f.Owned.Int32)]);
        var array = new ArrayLiteralExpression(HandBuiltModel.Node(), f.Task, [call], tasks);
        var method = new Method(operation == "WhenAny" ? "WhenAny" : "WhenAll", f.Task,
            [Tiered("tasks", array.Type, OwnershipKind.Unrestricted)], new MemberModifiers { IsStatic = true })
        {
            DeclaringType = f.Definition,
            TaskCombiner = operation switch { "WhenAll" => TaskCombiner.All, "WhenAny" => TaskCombiner.Any, _ => TaskCombiner.None },
        };
        var combined = Invoke(method, inAsync: true, array);
        var awaited = f.Await(combined);
        var parents = Parents((call, array), (array, combined), (combined, awaited.Receiver), (awaited.Receiver, awaited));

        var home = TaskHomes.Of(call, parents);
        Assert.Equal(settles ? TaskHomeKind.Now : TaskHomeKind.Escapes, home.Kind);
        Assert.Same(settles ? awaited : array, home.At);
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
        var parents = Parents((result, arm), (guard, arm), (arm, choice), (choice, returned));
        var selected = TaskUse.Of(result, parents.GetValueOrDefault);
        var tested = TaskUse.Of(guard, parents.GetValueOrDefault);

        Assert.Equal(TaskRole.Selection, selected.FirstHolder.Role);
        Assert.Same(returned, selected.Escaping.Site);
        Assert.Same(returned, selected.Carried.Site);
        Assert.Same(arm, tested.Escaping.Site);
        Assert.Same(arm, tested.Carried.Site);
    }

    [Fact]
    public void OnlyTheConversionOperandSuppliesTheReturnedValue()
    {
        var operand = Invoke(f.Work, inAsync: true, Ref(e));
        var captured = Invoke(f.Work, inAsync: true, Ref(e));
        var cast = new CastExpression(HandBuiltModel.Node(), operand, f.Task, [], f.Task)
        {
            Captures = [new SlotCapture("t", f.Task, f.Task, captured, 0)],
        };
        var returned = new ReturnStatement(cast, f.Task);
        var parents = Parents((operand, cast), (captured, cast), (cast, returned));

        Assert.Same(returned, TaskUse.Of(operand, parents.GetValueOrDefault).Carried.Site);
        Assert.Same(cast, TaskUse.Of(captured, parents.GetValueOrDefault).Carried.Site);
    }

    [Fact]
    public void SuppressionIsPartOfTheProducerAndStopsParameterTransfer()
    {
        var call = Invoke(f.Work, inAsync: false, Ref(e));
        var wrapper = new AsyncExpression(HandBuiltModel.Node(), call, f.Task, isLift: false);
        var returned = new ReturnStatement(wrapper, f.Task);
        var parents = Parents((call, wrapper), (wrapper, returned));
        var use = TaskUse.Of(call, parents.GetValueOrDefault);

        Assert.Same(returned, use.FirstHolder.Site);
        Assert.Same(returned, use.Escaping.Site);
        Assert.Same(wrapper, use.Carried.Site);
    }

    [Theory]
    [InlineData("return")]
    [InlineData("argument")]
    [InlineData("local of a type that is no task")]
    public void ATaskAnywhereElseEscapes(string where)
    {
        var call = Invoke(f.Work, inAsync: true, Ref(e));
        var keep = Async("Keep", f.Task, Tiered("t", f.Task, OwnershipKind.Unrestricted));
        object parent = where switch
        {
            "return" => new ReturnStatement(call, f.Task),
            "argument" => Invoke(keep, inAsync: true, call),
            _ => Declare(Local("o", f.Owned.Int32), call),
        };

        Assert.Equal(TaskHomeKind.Escapes, TaskHomes.Of(call, Parents((call, parent))).Kind);
    }

    private static Dictionary<object, object> Parents(params (object Child, object Parent)[] pairs)
    {
        return pairs.ToDictionary(pair => pair.Child, pair => pair.Parent, ReferenceEqualityComparer.Instance);
    }
}