using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

public sealed class ContextCallsExchangeTests
{
    [Theory]
    [Trait("Tier", "2")]
    [InlineData("swap")]
    [InlineData("replace")]
    [InlineData("take")]
    public void OnlyExchangeSlotsRecordBothAccessorCalls(string kind)
    {
        var model = new HandBuiltModel();
        var type = model.Type("Int32");
        var property = new Property("Position", type, default) { Getter = new PropertyAccessor(), Setter = new PropertyAccessor() };
        var left = new PropertyReferenceExpression(HandBuiltModel.Node(), property);
        var right = new PropertyReferenceExpression(HandBuiltModel.Node(), property);
        Expression expression = kind switch
        {
            "swap" => new SwapExpression(HandBuiltModel.Node(), left, right, model.Type("Void")),
            "replace" => new ReplaceExpression(HandBuiltModel.Node(), left, right, type),
            _ => new ReplaceExpression(HandBuiltModel.Node(), left, new DefaultExpression(HandBuiltModel.Node(), type), type, isTake: true),
        };
        var body = HandBuiltModel.Block(new ExpressionStatement(expression));
        var program = new AnalysisScope([], [new SourceRoot(body, null, MistAssembly.Synthetic, null)], [], []);
        var calls = new ContextCalls(new FlowGraphs(), program, model.Interner, LocalTiers.Declared);

        Assert.Equal([property.Getter, property.Setter], calls.Sites.Where(site => ReferenceEquals(site.About, left)).Select(site => site.Callee));
        Assert.Equal(kind switch { "swap" => [property.Getter, property.Setter], "replace" => [property.Getter], _ => [] },
            calls.Sites.Where(site => ReferenceEquals(site.About, right)).Select(site => site.Callee));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void PropertyAnswersReturnsBothKindsOfAccessorBearingMembers()
    {
        var f = new NativeSlotFragments();
        var contract = new AbstractType("IShape", "Probe", new Scope(null), null, null);
        var concrete = f.Source("Shape", null);
        concrete.BaseAbstractTypes.Add(contract);
        var slot = f.MemberProperty(contract, "Name", f.Text, settable: true);
        var property = f.MemberProperty(concrete, "Name", f.Text, settable: true);
        var slotIndexer = new Indexer(f.Text, [new Parameter("i", f.Int)], DeclarationFragments.Public)
        {
            Getter = new PropertyAccessor(),
            DeclaringType = contract,
        };
        var indexer = new Indexer(f.Text, [new Parameter("i", f.Int)], DeclarationFragments.Public)
        {
            Getter = new PropertyAccessor(),
            DeclaringType = concrete,
        };
        contract.IndexersList.Add(slotIndexer);
        concrete.IndexersList.Add(indexer);
        _ = f.MemberProperty(contract, "Missing", f.Text, settable: false);

        Assert.Equal([(contract, new SlotMember(slot), new SlotMember(property)), (contract, new SlotMember(slotIndexer), new SlotMember(indexer))],
            ContextCalls.PropertyAnswers(CloneDerivation.Empty, concrete, f.Built.Interner));
    }
}