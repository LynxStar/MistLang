using Mist.Generated;

namespace Mist.Tests.Helpers;

internal static class BitwiseSyntax
{
    public static BitwiseOrNode Wrap(AdditiveNode node)
    {
        return new BitwiseOrNode { Left = new BitwiseXorNode { Left = new BitwiseAndNode { Left = new ShiftNode { Left = node } } } };
    }

    public static BitwiseXorNode Bound(VoidCoalescingNode node)
    {
        return ((RelationalComparisonRelationalNode)node.Left.Left.Left.Left).Left.Left;
    }
}