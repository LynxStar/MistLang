using Mist.Generated;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Construction.Types;
using Mist.ProgramModel.Model.Expressions;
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
                var left = Read(or.Left, owner, earlier, limit);
                foreach(var next in or.BitwiseXors)
                {
                    if(left is null || Read(next, owner, earlier, limit) is not { } right)
                    {
                        return null;
                    }

                    left = left.With(right, (a, b) => a | b);
                }

                return left;
            case BitwiseXorNode xor:
                return Chain(xor, owner, earlier, limit);
        }

        return node is AssignmentFormExpressionNode or AssignmentNode or VoidCoalescingNode or LogicalOrNode or LogicalAndNode
            or EqualityNode or RelationalComparisonRelationalNode or PostfixExpressionUnaryNode or PostfixNode
            && node.Children().ToArray() is [var child] ? Read(child, owner, earlier, limit) : null;
    }

    private static PackedFlagFormula? Chain(BitwiseXorNode xor, string owner, IReadOnlyDictionary<string, PackedFlagFormula> earlier, int limit)
    {
        if(Terms(xor) is not { } terms)
        {
            return null;
        }

        var values = new Stack<PackedFlagFormula>();
        var kinds = new Stack<BinaryOperatorKind>();
        foreach(var (kind, operand) in terms)
        {
            if(Read(operand, owner, earlier, limit) is not { } value)
            {
                return null;
            }

            if(values.Count > 0)
            {
                reduce(OperatorBinder.Precedence(kind));
                kinds.Push(kind);
            }

            values.Push(value);
        }

        reduce(0);
        return values.Pop();

        void reduce(int minimum)
        {
            while(kinds.TryPeek(out var kind) && OperatorBinder.Precedence(kind) >= minimum)
            {
                _ = kinds.Pop();
                var right = values.Pop();
                var left = values.Pop();
                values.Push(kind switch
                {
                    BinaryOperatorKind.ExclusiveOr => left.With(right, (a, b) => a ^ b),
                    BinaryOperatorKind.BitwiseAnd => left.With(right, (a, b) => a & b),
                    _ => left.Shifted(right, kind == BinaryOperatorKind.LeftShift, limit),
                });
            }
        }
    }

    // The parser reads '(A | B) ^ C' as a cast of '^C', which can hide an '^' below any tighter operator.
    // Nothing in a member's value is a cast, so each one is split and the whole chain is grouped again.
    private static List<(BinaryOperatorKind Kind, UnaryNode Operand)>? Terms(BitwiseXorNode xor)
    {
        var terms = new List<(BinaryOperatorKind, UnaryNode)>();
        foreach(var and in xor.BitwiseAnds.Prepend(xor.Left))
        {
            var kind = BinaryOperatorKind.ExclusiveOr;
            foreach(var shift in and.Shifts.Prepend(and.Left))
            {
                if(!add(kind, shift.Left))
                {
                    return null;
                }

                foreach(var group in shift.Group0)
                {
                    if(!add(group.Operator is LeftShiftShiftOperatorNode ? BinaryOperatorKind.LeftShift : BinaryOperatorKind.RightShift, group.Right))
                    {
                        return null;
                    }
                }

                kind = BinaryOperatorKind.BitwiseAnd;
            }
        }

        return terms;

        bool add(BinaryOperatorKind kind, AdditiveNode node)
        {
            if(node is not { Group0.IsDefaultOrEmpty: true, Left: { Group0.IsDefaultOrEmpty: true, Left: NonRangeRangeNode { Operand: var operand } } })
            {
                return false;
            }

            while(ParenthesizedValue.Split(operand, null) is { } split)
            {
                if(split.Kind != BinaryOperatorKind.ExclusiveOr)
                {
                    return false;
                }

                terms.Add((kind, split.Left));
                (kind, operand) = (split.Kind, split.Right);
            }

            terms.Add((kind, operand));
            return true;
        }
    }
}