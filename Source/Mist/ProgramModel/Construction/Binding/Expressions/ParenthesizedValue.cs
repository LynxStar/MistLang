using System.Collections.Immutable;
using Mist.Generated;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;
using Storm.Runtime;

namespace Mist.ProgramModel.Construction.Binding.Expressions;

internal static class ParenthesizedValue
{
    internal readonly record struct Infix(UnaryNode Left, BinaryOperatorKind Kind, UnaryNode Right);

    internal static Infix? Split(UnaryNode node, (BindingContext Binding, BuilderContext Builder)? types)
    {
        if(node is CastExpressionUnaryNode cast && cast.Operand is NegateUnaryNode or FromEndExpressionUnaryNode
            && CanBeValue(cast.TargetType) && !(types is { } named && IsType(cast.TargetType, named.Binding, named.Builder)))
        {
            var left = Parenthesized(cast.TargetType);
            return cast.Operand is NegateUnaryNode minus
                ? new(left, BinaryOperatorKind.Subtract, minus.Operand)
                : new(left, BinaryOperatorKind.ExclusiveOr, ((FromEndExpressionUnaryNode)cast.Operand).Operand);
        }

        var operand = node switch
        {
            NegateUnaryNode n => n.Operand,
            FromEndExpressionUnaryNode n => n.Operand,
            BitwiseNotUnaryNode n => n.Operand,
            LogicalNotUnaryNode n => n.Operand,
            PrefixIncrementUnaryNode n => n.Operand,
            AsyncExpressionUnaryNode n => n.Operand,
            AwaitExpressionUnaryNode n => n.Operand,
            CastExpressionUnaryNode n => n.Operand,
            _ => null,
        };
        if(operand is null || Split(operand, types) is not { } split)
        {
            return null;
        }

        UnaryNode prefix = node switch
        {
            NegateUnaryNode => new NegateUnaryNode { Operand = split.Left },
            FromEndExpressionUnaryNode => new FromEndExpressionUnaryNode { Operand = split.Left },
            BitwiseNotUnaryNode => new BitwiseNotUnaryNode { Operand = split.Left },
            LogicalNotUnaryNode => new LogicalNotUnaryNode { Operand = split.Left },
            PrefixIncrementUnaryNode n => new PrefixIncrementUnaryNode { Operator = n.Operator, Operand = split.Left },
            AsyncExpressionUnaryNode => new AsyncExpressionUnaryNode { Operand = split.Left },
            AwaitExpressionUnaryNode => new AwaitExpressionUnaryNode { Operand = split.Left },
            CastExpressionUnaryNode n => new CastExpressionUnaryNode { TargetType = n.TargetType, Operand = split.Left },
            _ => throw new InvalidOperationException(),
        };
        prefix.Origin = node.Origin;
        prefix.Span = new SourceSpan(node.Span.Start, split.Left.Span.End - node.Span.Start);
        return split with { Left = prefix };
    }

    private static bool IsType(TypeReferenceNode type, BindingContext ctx, BuilderContext context)
    {
        var resolved = false;
        context.Diagnostics.Withhold(() => resolved = context.ProgramModel.Discarding(
            () => resolves(type.First) && type.SingleTypeRefs.All(resolves))).Discard();
        return resolved;

        bool resolves(SingleTypeRefNode part)
        {
            return part switch
            {
                ParenthesizedTypeRefSingleTypeRefNode nested => resolves(nested.Inner.First) && nested.Inner.SingleTypeRefs.All(resolves),
                NamedSingleTypeRefSingleTypeRefNode named => context.Resolver.ResolveNamed(named.Name, null, ctx.Scope, part) is not ErrorType,
                NestedGenericSingleTypeRefSingleTypeRefNode generic => context.Resolver.ResolveNestedGeneric(
                    generic.Outer, generic.OuterArgs, generic.Nested, generic.TypeArgs, ctx.Scope, part, generic.Continuation) is not ErrorType,
                _ => throw new InvalidOperationException(),
            };
        }
    }

    internal static bool CanBeValue(TypeReferenceNode type)
    {
        return candidate(type.First) && type.SingleTypeRefs.All(candidate);

        static bool candidate(SingleTypeRefNode part)
        {
            return part switch
            {
                NamedSingleTypeRefSingleTypeRefNode { Pure: null, Optional: null, TypeArgs: null, ArrayRank: not UnsizedArrayRankArrayRankSuffixNode } => true,
                NestedGenericSingleTypeRefSingleTypeRefNode { Optional: null, ArrayRank: not UnsizedArrayRankArrayRankSuffixNode } generic => HasBareLeaf(generic),
                ParenthesizedTypeRefSingleTypeRefNode { Optional: null, ArrayRank: not UnsizedArrayRankArrayRankSuffixNode } nested => CanBeValue(nested.Inner),
                _ => false,
            };
        }
    }

    private static bool HasBareLeaf(NestedGenericSingleTypeRefSingleTypeRefNode generic)
    {
        var arguments = generic.TypeArgs;
        for(var part = generic.Continuation; part is not null; part = part.Continuation)
        {
            arguments = part.TypeArgs;
        }

        return arguments is null;
    }

    private static PostfixExpressionUnaryNode Parenthesized(TypeReferenceNode type)
    {
        var inner = Wrap(type, Value(type.First), [.. type.SingleTypeRefs.Select(part => Xor(Value(part)))]);
        return Postfix(type, new ParenthesizedExpressionPrimaryNode { Inner = inner, Origin = type.Origin, Span = type.Span }, []);
    }

    private static PostfixExpressionUnaryNode Value(SingleTypeRefNode part)
    {
        return part switch
        {
            NamedSingleTypeRefSingleTypeRefNode named => Name(named.Name, named.ArrayRank),
            ParenthesizedTypeRefSingleTypeRefNode nested => Access(part, Parenthesized(nested.Inner).Primary.Target, [], nested.ArrayRank),
            NestedGenericSingleTypeRefSingleTypeRefNode generic => ConstructedAccess(generic),
            _ => throw new InvalidOperationException(),
        };
    }

    private static PostfixExpressionUnaryNode ConstructedAccess(NestedGenericSingleTypeRefSingleTypeRefNode generic)
    {
        var qualifiers = ImmutableArray.CreateBuilder<ConstructedTypeQualifierNode>();
        var name = generic.Nested;
        var arguments = generic.TypeArgs;
        for(var part = generic.Continuation; part is not null; part = part.Continuation)
        {
            qualifiers.Add(new ConstructedTypeQualifierNode
            {
                Name = name,
                TypeArgs = arguments!,
                Origin = name.Origin,
                Span = new SourceSpan(name.Span.Start, arguments!.Span.End - name.Span.Start),
            });
            (name, arguments) = (part.Name, part.TypeArgs);
        }

        return Access(generic, new GenericTypeMemberAccessExpressionPrimaryNode
        {
            Type = generic.Outer,
            TypeArgs = generic.OuterArgs,
            Nested = qualifiers.ToImmutable(),
            Member = name.IDENTIFIER,
            Origin = generic.Origin,
            Span = generic.Span,
        }, name.IDENTIFIERs, generic.ArrayRank);
    }

    private static PostfixExpressionUnaryNode Name(QualifiedIdentifierNode name, ArrayRankSuffixNode? rank = null)
    {
        var first = name.IDENTIFIER;
        var primary = new IdentifierExpressionPrimaryNode { Name = first, Origin = name.Origin, Span = first.Span };
        return Access(name, primary, name.IDENTIFIERs, rank);
    }

    private static PostfixExpressionUnaryNode Access(SyntaxNode node, PrimaryNode primary, ImmutableArray<Token> members, ArrayRankSuffixNode? rank)
    {
        var suffixes = ImmutableArray.CreateBuilder<PostfixSuffixNode>();
        foreach(var member in members)
        {
            suffixes.Add(new MemberAccessSuffixPostfixSuffixNode { Name = member, Origin = node.Origin, Span = member.Span });
        }

        if(rank is not null)
        {
            var index = rank switch
            {
                NamedSizedArrayRankArrayRankSuffixNode sized => Name(sized.Length),
                SizedArrayRankArrayRankSuffixNode sized => Postfix(rank, new IntegerLiteralExpressionPrimaryNode
                {
                    IntegerLiteral = sized.Size,
                    Span = sized.Size.Span,
                    Origin = rank.Origin,
                }, []),
                _ => throw new InvalidOperationException(),
            };
            suffixes.Add(new IndexSuffixPostfixSuffixNode { Index = Wrap(index, index, []), Span = rank.Span, Origin = rank.Origin });
        }

        return Postfix(node, primary, suffixes.ToImmutable());
    }

    private static PostfixExpressionUnaryNode Postfix(SyntaxNode node, PrimaryNode primary, ImmutableArray<PostfixSuffixNode> suffixes)
    {
        var postfix = new PostfixNode { Target = primary, Suffix = suffixes, Span = node.Span, Origin = node.Origin };
        return new PostfixExpressionUnaryNode { Primary = postfix, Span = node.Span, Origin = node.Origin };
    }

    private static BitwiseXorNode Xor(UnaryNode unary)
    {
        var product = new MultiplicativeNode { Left = new NonRangeRangeNode { Operand = unary } };
        var shift = new ShiftNode { Left = new AdditiveNode { Left = product } };
        return new BitwiseXorNode { Left = new BitwiseAndNode { Left = shift } };
    }

    private static ExpressionNode Wrap(SyntaxNode node, UnaryNode first, ImmutableArray<BitwiseXorNode> rest)
    {
        var bits = new BitwiseOrNode { Left = Xor(first), BitwiseXors = rest, Span = node.Span, Origin = node.Origin };
        var comparison = new RelationalComparisonRelationalNode { Left = bits };
        var and = new LogicalAndNode { Left = new EqualityNode { Left = comparison } };
        var target = new VoidCoalescingNode { Left = new LogicalOrNode { Left = and } };
        return new AssignmentFormExpressionNode { Assignment = new AssignmentNode { Target = target }, Span = node.Span, Origin = node.Origin };
    }
}