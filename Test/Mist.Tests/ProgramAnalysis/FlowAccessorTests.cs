using Mist.ProgramAnalysis.Content;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.HandBuiltModel;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class FlowAccessorTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WriteThroughAReferenceGetsTheAddressInsteadOfCallingASetter(bool returnsReference)
    {
        var f = new LifetimeFragments();
        var property = new Property("Value", f.Int32, new MemberModifiers { IsRef = returnsReference })
        {
            DeclaringType = f.Box,
            Getter = new() { Body = Block() },
            Setter = returnsReference ? null : new() { Body = Block() },
        };
        var target = new PropertyReferenceExpression(Node(), property);
        var assignment = new AssignmentExpression(Node(), target, Literal(f.Int32, 3), f.Int32);
        var content = new FlowContent(CloneDerivation.Empty, FlowGraphBuilder.Build(assignment));
        var write = Assert.Single(content.Of(assignment).Writes);

        var use = content.Accessors(write.Destination, write);

        Assert.Equal(returnsReference, use.Get?.Member == property);
        Assert.Equal(!returnsReference, use.Set?.Member == property);
    }

    [Fact]
    public void IndexerOnAStructKeepsTheReceiverAddressAndTheIndexOccurrence()
    {
        var f = new LifetimeFragments();
        var type = Struct("Cell");
        var receiver = LifetimeFragments.Ref(new Parameter("cell", type));
        var index = new Indexer(f.Int32, [new Parameter("key", f.Int32)], default)
        {
            DeclaringType = type,
            Getter = new() { Body = Block() },
            Setter = new() { Body = Block() },
        };
        var key = f.Call(f.Risky);
        var target = new IndexExpression(Node(), receiver, key, f.Int32) { Indexer = index };
        var update = new CompoundAssignmentExpression(Node(), target, BinaryOperatorKind.Add, Literal(f.Int32, 2), f.Int32, null, IncrementForm.None);
        var content = new FlowContent(CloneDerivation.Empty, FlowGraphBuilder.Build(update));
        var write = content.Actions(update).First().Write;

        var use = content.Accessors(write.Destination, write);

        Assert.True(write.Destination.ReceiverStorage);
        Assert.Same(receiver, write.Destination.Receiver);
        Assert.Same(key, use.Get!.Inputs[0].Source);
        Assert.Same(key, use.Set!.Inputs[0].Source);
        Assert.Equal(InputRole.SetterValue, use.Set.Inputs[1].Role);
    }
}