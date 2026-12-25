using System.Numerics;
using Mist.Generated;
using Mist.ProgramModel.Construction.Types;
using Storm.Runtime;

namespace Mist.ProgramModel.Construction.Binding;

internal sealed record PackedFlagFormula(Func<BigInteger, BigInteger> At, BigInteger Used);

internal static class PackedEnumConstants
{
    public static PackedFlagFormula? Read(SyntaxNode node, string owner, IReadOnlyDictionary<string, PackedFlagFormula> earlier)
    {
        if(node is IntegerLiteralExpressionPrimaryNode or HexLiteralExpressionPrimaryNode or BinaryLiteralExpressionPrimaryNode
            && PackedRegionBuilder.Count(node) is { } literal)
        {
            return new PackedFlagFormula(_ => literal, literal);
        }

        switch(node)
        {
            case IdentifierExpressionPrimaryNode name:
                return earlier.TryGetValue(name.Name.Lexeme, out var found) ? found with { Used = 0 } : null;
            case PostfixNode { Target: IdentifierExpressionPrimaryNode name, Suffix: [MemberAccessSuffixPostfixSuffixNode member] }:
                return name.Name.Lexeme == owner && earlier.TryGetValue(member.Name.Lexeme, out var qualified) ? qualified with { Used = 0 } : null;
            case PostfixNode { Suffix.IsDefaultOrEmpty: false }:
                return null;
            case ParenthesizedExpressionPrimaryNode grouped:
                return Read(grouped.Inner, owner, earlier);
            case BitwiseNotUnaryNode complement:
                return Read(complement.Operand, owner, earlier) is { } inner ? new PackedFlagFormula(mask => mask & ~inner.At(mask), 0) : null;
            case BitwiseOrNode or:
                return fold(or.Left, or.BitwiseXors, (a, b) => a | b);
            case BitwiseXorNode xor:
                return fold(xor.Left, xor.BitwiseAnds, (a, b) => a ^ b);
            case BitwiseAndNode and:
                return fold(and.Left, and.Shifts, (a, b) => a & b);
            case ShiftNode shift:
                var left = Read(shift.Left, owner, earlier);
                foreach(var group in shift.Group0)
                {
                    if(left is null || Read(group.Right, owner, earlier) is not { } right
                        || right.At(0) < 0 || right.At(0) > int.MaxValue)
                    {
                        return null;
                    }

                    var previous = left;
                    var count = (int)right.At(0);
                    var forward = group.Operator is LeftShiftShiftOperatorNode;
                    left = new PackedFlagFormula(mask => shifted(previous.At(mask), count, forward), shifted(previous.Used, count, forward));
                }

                return left;
        }

        return node is AssignmentFormExpressionNode or AssignmentNode or VoidCoalescingNode or LogicalOrNode or LogicalAndNode
            or EqualityNode or RelationalComparisonRelationalNode or AdditiveNode or MultiplicativeNode or NonRangeRangeNode
            or PostfixExpressionUnaryNode or PostfixNode
            && node.Children().ToArray() is [var child] ? Read(child, owner, earlier) : null;

        static BigInteger shifted(BigInteger value, int count, bool forward)
        {
            if(forward && !value.IsZero && count + value.GetBitLength() > PackedEnumCapacity.Bits)
            {
                throw new NotSupportedException(PackedEnumCapacity.Reason);
            }

            return forward ? value << count : value >> count;
        }

        PackedFlagFormula? fold(SyntaxNode first, IEnumerable<SyntaxNode> rest, Func<BigInteger, BigInteger, BigInteger> combine)
        {
            var left = Read(first, owner, earlier);
            foreach(var next in rest)
            {
                if(left is null || Read(next, owner, earlier) is not { } right)
                {
                    return null;
                }

                var previous = left;
                left = new PackedFlagFormula(mask => combine(previous.At(mask), right.At(mask)), combine(previous.Used, right.Used));
            }

            return left;
        }
    }
}