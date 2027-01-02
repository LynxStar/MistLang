using Mist.Generated;
using Mist.ProgramModel.Model.Expressions;
using Storm.Runtime;

namespace Mist.ProgramModel.Construction.Binding.Expressions;

internal readonly struct RecoveredInfix
{
    public UnaryNode Left { get; }
    public BinaryOperatorKind Kind { get; }
    public UnaryNode Right { get; }

    public RecoveredInfix(UnaryNode left, BinaryOperatorKind kind, UnaryNode right)
    {
        Left = left;
        Kind = kind;
        Right = right;
    }

    public RecoveredInfix WithLeft(UnaryNode left)
    {
        return new RecoveredInfix(left, Kind, Right);
    }
}

internal interface IValueLookup
{
    bool IsType(TypeReferenceNode target);
}

internal interface IValueParts
{
    bool Named(NamedSingleTypeRefSingleTypeRefNode named);
    bool Generic(NestedGenericSingleTypeRefSingleTypeRefNode generic);
}

internal interface IValueSyntax
{
    UnaryNode InvalidValue();
    UnaryNode Prefix(UnaryNode source, UnaryNode left);
    PrimaryNode Group(TypeReferenceNode target, UnaryNode first, IReadOnlyList<UnaryNode> rest);
    PrimaryNode Identifier(QualifiedIdentifierNode name);
    PrimaryNode Integer(SizedArrayRankArrayRankSuffixNode rank);
    ConstructedTypeQualifierNode Qualifier(QualifiedIdentifierNode name, TypeArgumentListNode? arguments);
    PrimaryNode Constructed(NestedGenericSingleTypeRefSingleTypeRefNode generic, IReadOnlyList<ConstructedTypeQualifierNode> qualifiers, QualifiedIdentifierNode leaf);
    UnaryNode Access(SyntaxNode source, PrimaryNode primary, QualifiedIdentifierNode? path, ArrayRankSuffixNode? rank, UnaryNode? index);
}

internal static class ValueRecovery
{
    public static RecoveredInfix? Split(UnaryNode node, IValueSyntax syntax, IValueLookup? lookup)
    {
        if(node is CastExpressionUnaryNode cast
            && (cast.Operand is NegateUnaryNode || cast.Operand is FromEndExpressionUnaryNode)
            && CanBeValue(cast.TargetType) && !(lookup is IValueLookup trial && trial.IsType(cast.TargetType)))
        {
            var target = cast.TargetType;
            var left = syntax.Access(target, Group(target, syntax), null, null, null);
            if(cast.Operand is NegateUnaryNode minus)
            {
                return new RecoveredInfix(left, BinaryOperatorKind.Subtract, minus.Operand);
            }

            if(cast.Operand is FromEndExpressionUnaryNode caret)
            {
                return new RecoveredInfix(left, BinaryOperatorKind.ExclusiveOr, caret.Operand);
            }
        }

        if(Operand(node) is UnaryNode child && Split(child, syntax, lookup) is RecoveredInfix split)
        {
            return split.WithLeft(syntax.Prefix(node, split.Left));
        }

        return null;
    }

    private static UnaryNode? Operand(UnaryNode node)
    {
        if(node is NegateUnaryNode minus)
        {
            return minus.Operand;
        }

        if(node is FromEndExpressionUnaryNode caret)
        {
            return caret.Operand;
        }

        if(node is BitwiseNotUnaryNode bits)
        {
            return bits.Operand;
        }

        if(node is LogicalNotUnaryNode logical)
        {
            return logical.Operand;
        }

        if(node is PrefixIncrementUnaryNode increment)
        {
            return increment.Operand;
        }

        if(node is AsyncExpressionUnaryNode asynchronous)
        {
            return asynchronous.Operand;
        }

        if(node is AwaitExpressionUnaryNode awaited)
        {
            return awaited.Operand;
        }

        if(node is CastExpressionUnaryNode cast)
        {
            return cast.Operand;
        }

        return null;
    }

    public static bool Resolves(TypeReferenceNode target, IValueParts parts)
    {
        if(!Resolved(target.First, parts))
        {
            return false;
        }

        for(var i = 0; i < target.SingleTypeRefs.Length; i = i + 1)
        {
            if(!Resolved(target.SingleTypeRefs[i], parts))
            {
                return false;
            }
        }

        return true;
    }

    private static bool Resolved(SingleTypeRefNode part, IValueParts parts)
    {
        if(part is ParenthesizedTypeRefSingleTypeRefNode nested)
        {
            return Resolves(nested.Inner, parts);
        }

        if(part is NamedSingleTypeRefSingleTypeRefNode named)
        {
            return parts.Named(named);
        }

        return part is NestedGenericSingleTypeRefSingleTypeRefNode generic && parts.Generic(generic);
    }

    public static bool CanBeValue(TypeReferenceNode target)
    {
        if(!Candidate(target.First))
        {
            return false;
        }

        for(var i = 0; i < target.SingleTypeRefs.Length; i = i + 1)
        {
            if(!Candidate(target.SingleTypeRefs[i]))
            {
                return false;
            }
        }

        return true;
    }

    private static bool Candidate(SingleTypeRefNode part)
    {
        if(part is NamedSingleTypeRefSingleTypeRefNode named)
        {
            return named.Pure is null && named.Optional is null && named.TypeArgs is null
                && !(named.ArrayRank is UnsizedArrayRankArrayRankSuffixNode);
        }

        if(part is ParenthesizedTypeRefSingleTypeRefNode nested)
        {
            return nested.Optional is null && !(nested.ArrayRank is UnsizedArrayRankArrayRankSuffixNode)
                && CanBeValue(nested.Inner);
        }

        if(part is NestedGenericSingleTypeRefSingleTypeRefNode generic && generic.Optional is null
            && !(generic.ArrayRank is UnsizedArrayRankArrayRankSuffixNode))
        {
            var arguments = generic.TypeArgs;
            var next = generic.Continuation;
            while(next is ObjectCreationNestedNode segment)
            {
                arguments = segment.TypeArgs;
                next = segment.Continuation;
            }

            return arguments is null;
        }

        return false;
    }

    private static PrimaryNode Group(TypeReferenceNode target, IValueSyntax syntax)
    {
        var first = Value(target.First, syntax);
        var rest = new List<UnaryNode>(target.SingleTypeRefs.Length);
        for(var i = 0; i < target.SingleTypeRefs.Length; i = i + 1)
        {
            rest.Add(Value(target.SingleTypeRefs[i], syntax));
        }

        return syntax.Group(target, first, rest);
    }

    private static UnaryNode Value(SingleTypeRefNode part, IValueSyntax syntax)
    {
        if(part is NamedSingleTypeRefSingleTypeRefNode named)
        {
            return syntax.Access(named.Name, syntax.Identifier(named.Name), named.Name, named.ArrayRank, Index(named.ArrayRank, syntax));
        }

        if(part is ParenthesizedTypeRefSingleTypeRefNode nested)
        {
            return syntax.Access(part, Group(nested.Inner, syntax), null, nested.ArrayRank, Index(nested.ArrayRank, syntax));
        }

        if(part is NestedGenericSingleTypeRefSingleTypeRefNode generic)
        {
            return Constructed(generic, syntax);
        }

        return syntax.InvalidValue();
    }

    private static UnaryNode Constructed(NestedGenericSingleTypeRefSingleTypeRefNode generic, IValueSyntax syntax)
    {
        var qualifiers = new List<ConstructedTypeQualifierNode>();
        var name = generic.Nested;
        var arguments = generic.TypeArgs;
        var next = generic.Continuation;
        while(next is ObjectCreationNestedNode segment)
        {
            qualifiers.Add(syntax.Qualifier(name, arguments));
            name = segment.Name;
            arguments = segment.TypeArgs;
            next = segment.Continuation;
        }

        var primary = syntax.Constructed(generic, qualifiers, name);
        return syntax.Access(generic, primary, name, generic.ArrayRank, Index(generic.ArrayRank, syntax));
    }

    private static UnaryNode? Index(ArrayRankSuffixNode? rank, IValueSyntax syntax)
    {
        if(rank is NamedSizedArrayRankArrayRankSuffixNode named)
        {
            return syntax.Access(named.Length, syntax.Identifier(named.Length), named.Length, null, null);
        }

        if(rank is SizedArrayRankArrayRankSuffixNode sized)
        {
            return syntax.Access(sized, syntax.Integer(sized), null, null, null);
        }

        return null;
    }
}