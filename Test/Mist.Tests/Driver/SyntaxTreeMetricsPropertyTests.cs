using FsCheck;
using FsCheck.Fluent;
using FsCheck.Xunit;
using Mist.Driver;
using Mist.Generated;

namespace Mist.Tests.Driver;

[Trait("Tier", "1")]
public class SyntaxTreeMetricsPropertyTests
{
    private static Gen<BlockNode> GenTree(int maxDepth)
    {
        if(maxDepth <= 0)
        {
            return Gen.Constant(new BlockNode());
        }

        return Gen.Choose(0, 4).SelectMany(childCount =>
            Gen.ArrayOf(GenTree(maxDepth - 1), childCount)
                .Select(children => new BlockNode
                {
                    Statements = [.. children.Select(child => new BlockStatementStatementNode { BlockStatement = child })],
                }));
    }

    public static Arbitrary<BlockNode> ArbBlock()
    {
        return GenTree(5).ToArbitrary();
    }

    [Property(MaxTest = 100, Arbitrary = new[] { typeof(SyntaxTreeMetricsPropertyTests) })]
    public bool CountNodes_EqualsOnePlusSumOfChildCounts(BlockNode root)
    {
        var actual = SyntaxTreeMetrics.CountNodes(root);
        var expected = 1 + root.Children().Sum(SyntaxTreeMetrics.CountNodes);
        return actual == expected;
    }
}