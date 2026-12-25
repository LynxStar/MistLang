using Mist.Generated;

namespace Mist.Parsing;

public sealed partial class MistPrettyPrinter
{
    private string EmitBitwiseOr(BitwiseOrNode node)
    {
        return string.Join(" | ", node.BitwiseXors.Prepend(node.Left).Select(EmitBitwiseXor));
    }

    private string EmitBitwiseXor(BitwiseXorNode node)
    {
        return string.Join(" ^ ", node.BitwiseAnds.Prepend(node.Left).Select(EmitBitwiseAnd));
    }

    private string EmitBitwiseAnd(BitwiseAndNode node)
    {
        return string.Join(" & ", node.Shifts.Prepend(node.Left).Select(EmitShift));
    }

    private string EmitShift(ShiftNode node)
    {
        var result = EmitAdditive(node.Left);
        foreach(var group in node.Group0)
        {
            result += $" {(group.Operator is LeftShiftShiftOperatorNode ? "<<" : ">>")} {EmitAdditive(group.Right)}";
        }

        return result;
    }
}