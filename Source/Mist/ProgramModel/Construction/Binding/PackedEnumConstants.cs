using System.Numerics;
using Mist.Generated;
using Mist.ProgramModel.Construction.Types;
using Storm.Runtime;

namespace Mist.ProgramModel.Construction.Binding;

internal static class PackedEnumConstants
{
    public static PackedFlagFormula? Read(SyntaxNode node, string owner, IReadOnlyDictionary<string, PackedFlagFormula> earlier, int limit)
    {
        if(node is IntegerLiteralExpressionPrimaryNode or HexLiteralExpressionPrimaryNode or BinaryLiteralExpressionPrimaryNode
            && PackedRegionBuilder.Count(node) is { } literal)
        {
            return PackedFlagFormula.Number(literal);
        }

        switch(node)
        {
            case IdentifierExpressionPrimaryNode name:
                return earlier.TryGetValue(name.Name.Lexeme, out var found) ? found.Referenced() : null;
            case PostfixNode { Target: IdentifierExpressionPrimaryNode name, Suffix: [MemberAccessSuffixPostfixSuffixNode member] }:
                return name.Name.Lexeme == owner && earlier.TryGetValue(member.Name.Lexeme, out var qualified) ? qualified.Referenced() : null;
            case PostfixNode { Suffix.IsDefaultOrEmpty: false }:
                return null;
            case ParenthesizedExpressionPrimaryNode grouped:
                return Read(grouped.Inner, owner, earlier, limit);
            case BitwiseNotUnaryNode complement:
                return Read(complement.Operand, owner, earlier, limit)?.Complemented();
            case BitwiseOrNode or:
                return fold(or.Left, or.BitwiseXors, (a, b) => a | b);
            case BitwiseXorNode xor:
                return fold(xor.Left, xor.BitwiseAnds, (a, b) => a ^ b);
            case BitwiseAndNode and:
                return fold(and.Left, and.Shifts, (a, b) => a & b);
            case ShiftNode shift:
                var left = Read(shift.Left, owner, earlier, limit);
                foreach(var group in shift.Group0)
                {
                    if(left is null || Read(group.Right, owner, earlier, limit) is not { } right)
                    {
                        return null;
                    }

                    left = left.Shifted(right, group.Operator is LeftShiftShiftOperatorNode, limit);
                }

                return left;
        }

        return node is AssignmentFormExpressionNode or AssignmentNode or VoidCoalescingNode or LogicalOrNode or LogicalAndNode
            or EqualityNode or RelationalComparisonRelationalNode or AdditiveNode or MultiplicativeNode or NonRangeRangeNode
            or PostfixExpressionUnaryNode or PostfixNode
            && node.Children().ToArray() is [var child] ? Read(child, owner, earlier, limit) : null;

        PackedFlagFormula? fold(SyntaxNode first, IEnumerable<SyntaxNode> rest, Func<BigInteger, BigInteger, BigInteger> combine)
        {
            var left = Read(first, owner, earlier, limit);
            foreach(var next in rest)
            {
                if(left is null || Read(next, owner, earlier, limit) is not { } right)
                {
                    return null;
                }

                left = left.With(right, combine);
            }

            return left;
        }
    }
}