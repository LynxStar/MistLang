using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Content;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.HandBuiltModel;

namespace Mist.Tests.ProgramAnalysis;

public sealed class IndexerArgumentTests
{
    private readonly HandBuiltRefinements h = new();

    [Theory]
    [Trait("Tier", "1")]
    [InlineData(false)]
    [InlineData(true)]
    public void TheSelectedFormDecidesWhetherAnArrayIsAnElement(bool whole)
    {
        var items = h.Sequence();
        var read = Access(h.Int, whole, Literal(items));

        var target = Assert.Single(ValueTargets.Of(read, h.Built.Interner));

        Assert.Same(whole ? items : h.Int, target.To);
    }

    [Fact]
    [Trait("Tier", "1")]
    public void TheArgumentClosingPreservesTheSelectedElementEvenForAnEnumerable()
    {
        var read = Access(h.Int, false, Literal(h.Sequence()));

        var closing = Assert.Single(ArgumentClosing.Of(h.Built.Interner, read));

        Assert.Same(h.Int, closing.Target);
        Assert.Same(read.Receiver, closing.Meeting.Receiver);
        Assert.Same(read.Index, closing.Value);
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(0L, 0)]
    [InlineData(1L, 1)]
    public void EveryExpandedArgumentOwesTheElementRefinement(long last, int failures)
    {
        var zero = h.Between(h.Int, 0L, 0L, "Zero");
        var read = Access(zero, false, h.Literal(0L), h.Literal(last, offset: 5));

        var diagnostics = h.Built.Analyze(new RefinementAnalyzer(), read);

        Assert.Equal(Enumerable.Repeat("MIST0271", failures), diagnostics.Select(diagnostic => diagnostic.Number.Value));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void ACompoundAccessUsesTheSamePackBeforeTheSetterValue(bool whole, bool array)
    {
        var read = array ? Access(h.Int, whole, Literal(h.Sequence())) : Access(h.Int, false, h.Literal(1L), h.Literal(2L));
        var update = new CompoundAssignmentExpression(Node(), read, BinaryOperatorKind.Add, h.Literal(4L), h.Int, null, IncrementForm.None);
        var content = new FlowContent(CloneDerivation.Empty, FlowGraphBuilder.Build(update));
        var write = content.Actions(update).First().Write;

        var use = content.Accessors(write.Destination, write);

        Assert.Equal(InputRole.SetterValue, use.Set!.Inputs[^1].Role);
        foreach(var run in new[] { use.Get!, use.Set })
        {
            var pack = Assert.IsType<InputPack>(content.Pack(run));
            Assert.Equal(whole, pack.Whole);
            Assert.Same(h.Sequence(), pack.Type);
            var inputs = run.For(pack.Formal).ToArray();
            Assert.Equal(read.Arguments, inputs.Select(input => input.Source));
            Assert.All(inputs, input => Assert.Same(whole ? pack.Type : h.Int, input.Target));
        }
    }

    private IndexExpression Access(IMistType element, bool whole, params Expression[] arguments)
    {
        var array = h.Built.Interner.GetOrCreateConstructedType(h.Built.Type("Array<,>"), [element, h.Built.Type("Unknown")]);
        var items = new Parameter("items", array) { IsFlattened = true };
        var owner = Class("Bag");
        var indexer = new Indexer(h.Int, [items], default) { DeclaringType = owner, Getter = new(), Setter = new() };
        var destination = whole ? array : element;
        var match = new ArgumentMatch(0, items, items, destination, whole ? element : array, destination);
        var form = new CallForm(!whole, arguments.Length, 0, array, [items], [.. Enumerable.Repeat(match, arguments.Length)]);
        return new IndexExpression(Node(), Literal(owner), arguments, h.Int, form) { Indexer = indexer, ParameterTypes = [array] };
    }
}