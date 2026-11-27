using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class ExchangeFlowTests
{
    private readonly HandBuiltRefinements h = new();

    [Fact]
    public void AReplaceEvaluatesTheSlotsPartsThenTheValueThenReadsTheSlotThenStores()
    {
        var items = HandBuiltRefinements.Local(h.Sequence(), "items");
        var position = Call("Next");
        var slot = h.At(items, position);
        var value = h.Literal(9L);
        var replace = new ReplaceExpression(HandBuiltModel.Node(), slot, value, h.Int);

        var evaluated = Evaluated(replace);

        Assert.Equal(Order(evaluated, items, position, value, slot, replace).Order(), Order(evaluated, items, position, value, slot, replace));
        _ = Assert.Single(evaluated, node => ReferenceEquals(node, slot));
        _ = Assert.Single(evaluated, node => ReferenceEquals(node, position));
    }

    [Fact]
    public void ASwapEvaluatesEachOperandOnceBeforeTheExchange()
    {
        var left = HandBuiltRefinements.Local(h.Int, "a");
        var right = h.At(HandBuiltRefinements.Local(h.Sequence(), "items"), Call("Next"));
        var swap = new SwapExpression(HandBuiltModel.Node(), left, right, h.Built.Type("Void"));

        var evaluated = Evaluated(swap);

        Assert.Equal(Order(evaluated, left, right, swap).Order(), Order(evaluated, left, right, swap));
        _ = Assert.Single(evaluated, node => ReferenceEquals(node, right.Index));
    }

    [Fact]
    public void ATakeReadsAndRefillsItsSourceBeforeItStoresTheReceiver()
    {
        var receiver = HandBuiltRefinements.Local(h.Int, "a");
        var source = HandBuiltRefinements.Local(h.Int, "b");
        var taken = new ReplaceExpression(HandBuiltModel.Node(), source, new DefaultExpression(HandBuiltModel.Node(), h.Int), h.Int, isTake: true);
        var take = HandBuiltRefinements.Assign(receiver, taken);

        var evaluated = Evaluated(take);

        Assert.Equal(Order(evaluated, source, taken, take).Order(), Order(evaluated, source, taken, take));
        Assert.DoesNotContain(evaluated, node => ReferenceEquals(node, receiver));
    }

    private static List<object> Evaluated(Expression exchange)
    {
        return FlowGraphBuilder.Build(HandBuiltModel.Block(HandBuiltRefinements.Evaluate(exchange))).Blocks
            .SelectMany(block => block.Steps).Where(step => step.Kind == FlowStepKind.Evaluate).Select(step => step.Node).ToList();
    }

    private static List<int> Order(List<object> evaluated, params object[] nodes)
    {
        var order = nodes.Select(node => evaluated.FindIndex(step => ReferenceEquals(step, node))).ToList();
        Assert.DoesNotContain(-1, order);
        return order;
    }

    private InvocationExpression Call(string name)
    {
        var type = h.Int;
        var method = new Method(name, type, [], new MemberModifiers { IsStatic = true });
        return new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), method), [], type, method, []);
    }
}