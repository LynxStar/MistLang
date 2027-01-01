using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class ReplaceOriginTests
{
    private readonly HandBuiltModel model = new();

    private readonly ClassType counter = HandBuiltModel.Class("Counter");

    [Fact]
    public void AReplaceOfAnOrdinaryValueYieldsWhatItsSlotHeld()
    {
        var parameter = Parameter("c");
        var replace = new ReplaceExpression(HandBuiltModel.Node(), Read(parameter), New(), counter);
        var origins = new Origins(new FlowGraphs(), HandBuiltModel.Block(new ExpressionStatement(replace)), null, ScopeKind.Readonly);

        Assert.Equal(origins.Of(replace.Slot), origins.Of(replace));
        Assert.NotEqual(Origin.Own, origins.Of(replace));
    }

    [Theory]
    [InlineData("swapped")]
    [InlineData("replaced")]
    public void AnExchangeHandsALocalTheValueItStoresThere(string form)
    {
        var parameter = Parameter("c");
        var local = new LocalVariable("made", counter);
        Expression exchange = form == "swapped"
            ? new SwapExpression(HandBuiltModel.Node(), Read(local), Read(parameter), model.Type("Void"))
            : new ReplaceExpression(HandBuiltModel.Node(), Read(local), Read(parameter), counter);
        var fresh = new Origins(new FlowGraphs(), HandBuiltModel.Block(new LocalDeclarationStatement(local, New())), null, ScopeKind.Readonly, keepsReceiver: member => ReferenceEquals(member, counter));
        var exchanged = new Origins(new FlowGraphs(),
            HandBuiltModel.Block(new LocalDeclarationStatement(local, New()), new ExpressionStatement(exchange)), null, ScopeKind.Readonly, keepsReceiver: member => ReferenceEquals(member, counter));

        Assert.Equal(Origin.Own, fresh.Of(Read(local)));
        Assert.NotEqual(Origin.Own, exchanged.Of(Read(local)));
    }

    private LocalVariable Parameter(string name)
    {
        var parameter = new Parameter(name, counter, new ParameterModifier(IsReadonly: false, IsRef: false, OwnershipKind.Unrestricted));
        return new LocalVariable(name, counter) { Parameter = parameter };
    }

    private NewExpression New()
    {
        return new NewExpression(HandBuiltModel.Node(), counter, [], null, [], []);
    }

    private static LocalReferenceExpression Read(LocalVariable local)
    {
        return new LocalReferenceExpression(HandBuiltModel.Node(), local);
    }
}