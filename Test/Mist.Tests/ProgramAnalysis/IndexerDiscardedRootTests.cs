using Mist.Generated;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class IndexerDiscardedRootTests
{
    private readonly Indexer indexer;
    private readonly NewExpression setterRoot;
    private readonly NewExpression getterRoot;

    public IndexerDiscardedRootTests()
    {
        var entry = new ClassType("Entry", "Probe", null, null, null);
        var integer = new ClassType("Int32", "Standard", null, null, null);
        var constructor = new Constructor("Entry", entry, [], default) { DeclaringType = entry };
        getterRoot = new NewExpression(new ObjectCreationExpressionPrimaryNode(), entry, [], constructor, [], []);
        setterRoot = new NewExpression(new ObjectCreationExpressionPrimaryNode(), entry, [], constructor, [], []);
        indexer = new Indexer(entry, [new Parameter("key", integer)], default)
        {
            Getter = new PropertyAccessor { ExpressionBody = getterRoot },
            Setter = new PropertyAccessor { ExpressionBody = setterRoot },
        };
    }

    [Fact]
    public void IndexerSetterDiscardsItsExpressionResult()
    {
        Assert.Same(setterRoot, EndedValues.DiscardedRoot(indexer, setterRoot));
    }

    [Fact]
    public void IndexerGetterDoesNotDiscardItsExpressionResult()
    {
        Assert.Null(EndedValues.DiscardedRoot(indexer, getterRoot));
    }

    [Fact]
    public void IndexerSetterDoesNotDiscardADifferentRootWithTheSameSyntax()
    {
        var other = new NewExpression(setterRoot.Node, setterRoot.Type, [], setterRoot.Constructor, [], []);

        Assert.Null(EndedValues.DiscardedRoot(indexer, other));
    }
}