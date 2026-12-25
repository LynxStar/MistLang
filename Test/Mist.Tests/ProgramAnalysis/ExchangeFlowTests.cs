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
    public void AReplaceEvaluatesTheValueThenTheSlotsPartsThenItself()
    {
        var items = HandBuiltRefinements.Local(h.Sequence(), "items");
        var position = Call("Next");
        var slot = h.At(items, position);
        var value = h.Literal(9L);
        var replace = new ReplaceExpression(HandBuiltModel.Node(), slot, value, h.Int);

        object[] expected = [value, items, position, replace];

        Assert.Equal(expected, Evaluated(replace, value, items, position, slot, replace));
    }

    [Fact]
    public void ASwapEvaluatesThePartsOfEachOperandOnceAndThenItself()
    {
        var left = HandBuiltRefinements.Local(h.Int, "a");
        var items = HandBuiltRefinements.Local(h.Sequence(), "items");
        var position = Call("Next");
        var right = h.At(items, position);
        var swap = new SwapExpression(HandBuiltModel.Node(), left, right, h.Built.Type("Void"));

        object[] expected = [items, position, swap];

        Assert.Equal(expected, Evaluated(swap, left, items, position, right, swap));
    }

    [Fact]
    public void ATakeRefillsItsSourceInOneStepBeforeItStoresTheReceiver()
    {
        var receiver = HandBuiltRefinements.Local(h.Int, "a");
        var source = HandBuiltRefinements.Local(h.Int, "b");
        var fill = new DefaultExpression(HandBuiltModel.Node(), h.Int);
        var taken = new ReplaceExpression(HandBuiltModel.Node(), source, fill, h.Int, isTake: true);
        var take = HandBuiltRefinements.Assign(receiver, taken);

        object[] expected = [fill, taken, take];

        Assert.Equal(expected, Evaluated(take, receiver, source, fill, taken, take));
    }

    private static List<object> Evaluated(Expression exchange, params object[] watched)
    {
        return FlowGraphBuilder.Build(HandBuiltModel.Block(HandBuiltRefinements.Evaluate(exchange))).Blocks
            .SelectMany(block => block.Steps).Where(step => step.Kind == FlowStepKind.Evaluate).Select(step => step.Node)
            .Where(node => watched.Any(each => ReferenceEquals(each, node))).ToList();
    }

    private InvocationExpression Call(string name)
    {
        var type = h.Int;
        var method = new Method(name, type, [], new MemberModifiers { IsStatic = true });
        return new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), method), [], type, method, []);
    }
}