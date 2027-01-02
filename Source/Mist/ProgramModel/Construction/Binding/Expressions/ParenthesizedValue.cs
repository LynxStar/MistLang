using System.Collections.Immutable;
using Mist.Generated;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;
using Storm.Runtime;

namespace Mist.ProgramModel.Construction.Binding.Expressions;

internal static class ParenthesizedValue
{
    internal readonly record struct Infix(UnaryNode Left, BinaryOperatorKind Kind, UnaryNode Right);

    internal static IValueSyntax Syntax { get; } = new ValueSyntax();

    internal static Infix? Split(UnaryNode node, (BindingContext Binding, BuilderContext Builder)? types)
    {
        var lookup = types is { } named ? new ValueLookup(named.Binding, named.Builder) : null;
        return ValueRecovery.Split(node, Syntax, lookup) is { } split ? new(split.Left, split.Kind, split.Right) : null;
    }

    internal static bool CanBeValue(TypeReferenceNode type)
    {
        return ValueRecovery.CanBeValue(type);
    }

    internal static bool IsType(TypeReferenceNode type, BindingContext ctx, BuilderContext context)
    {
        return ctx.Attempt(context, (child, builder) => ValueRecovery.Resolves(type, new ValueParts(child, builder))).Bound;
    }

    private sealed class ValueLookup(BindingContext ctx, BuilderContext context) : IValueLookup
    {
        public bool IsType(TypeReferenceNode type)
        {
            return ParenthesizedValue.IsType(type, ctx, context);
        }
    }

    private sealed class ValueParts(BindingContext child, BuilderContext builder) : IValueParts
    {
        public bool Named(NamedSingleTypeRefSingleTypeRefNode named)
        {
            return builder.Resolver.ResolveNamed(named.Name, null, child.Scope, named) is not ErrorType;
        }

        public bool Generic(NestedGenericSingleTypeRefSingleTypeRefNode generic)
        {
            return builder.Resolver.ResolveNestedGeneric(generic.Outer, generic.OuterArgs, generic.Nested,
                generic.TypeArgs, child.Scope, generic, generic.Continuation) is not ErrorType;
        }
    }

    private sealed class ValueSyntax : IValueSyntax
    {
        public UnaryNode InvalidValue()
        {
            throw new InvalidOperationException();
        }

        public UnaryNode Prefix(UnaryNode node, UnaryNode left)
        {
            UnaryNode prefix = node switch
            {
                NegateUnaryNode => new NegateUnaryNode { Operand = left },
                FromEndExpressionUnaryNode => new FromEndExpressionUnaryNode { Operand = left },
                BitwiseNotUnaryNode => new BitwiseNotUnaryNode { Operand = left },
                LogicalNotUnaryNode => new LogicalNotUnaryNode { Operand = left },
                PrefixIncrementUnaryNode n => new PrefixIncrementUnaryNode { Operator = n.Operator, Operand = left },
                AsyncExpressionUnaryNode => new AsyncExpressionUnaryNode { Operand = left },
                AwaitExpressionUnaryNode => new AwaitExpressionUnaryNode { Operand = left },
                CastExpressionUnaryNode n => new CastExpressionUnaryNode { TargetType = n.TargetType, Operand = left },
                _ => throw new InvalidOperationException(),
            };
            prefix.Origin = node.Origin;
            prefix.Span = new SourceSpan(node.Span.Start, left.Span.End - node.Span.Start);
            return prefix;
        }

        public PrimaryNode Group(TypeReferenceNode type, UnaryNode first, IReadOnlyList<UnaryNode> rest)
        {
            var inner = Wrap(type, first, rest.Count == 0 ? [] : [.. rest.Select(Xor)]);
            return new ParenthesizedExpressionPrimaryNode { Inner = inner, Origin = type.Origin, Span = type.Span };
        }

        public PrimaryNode Identifier(QualifiedIdentifierNode name)
        {
            return new IdentifierExpressionPrimaryNode { Name = name.IDENTIFIER, Origin = name.Origin, Span = name.IDENTIFIER.Span };
        }

        public PrimaryNode Integer(SizedArrayRankArrayRankSuffixNode rank)
        {
            return new IntegerLiteralExpressionPrimaryNode { IntegerLiteral = rank.Size, Span = rank.Size.Span, Origin = rank.Origin };
        }

        public ConstructedTypeQualifierNode Qualifier(QualifiedIdentifierNode name, TypeArgumentListNode? arguments)
        {
            return new ConstructedTypeQualifierNode
            {
                Name = name,
                TypeArgs = arguments!,
                Origin = name.Origin,
                Span = new SourceSpan(name.Span.Start, arguments!.Span.End - name.Span.Start),
            };
        }

        public PrimaryNode Constructed(NestedGenericSingleTypeRefSingleTypeRefNode generic,
            IReadOnlyList<ConstructedTypeQualifierNode> qualifiers, QualifiedIdentifierNode leaf)
        {
            return new GenericTypeMemberAccessExpressionPrimaryNode
            {
                Type = generic.Outer,
                TypeArgs = generic.OuterArgs,
                Nested = [.. qualifiers],
                Member = leaf.IDENTIFIER,
                Origin = generic.Origin,
                Span = generic.Span,
            };
        }

        public UnaryNode Access(SyntaxNode source, PrimaryNode primary, QualifiedIdentifierNode? path, ArrayRankSuffixNode? rank, UnaryNode? index)
        {
            var members = path?.IDENTIFIERs ?? [];
            if(members.IsEmpty && index is null)
            {
                return Postfix(source, primary, []);
            }

            var suffixes = ImmutableArray.CreateBuilder<PostfixSuffixNode>(members.Length + (index is null ? 0 : 1));
            foreach(var member in members)
            {
                suffixes.Add(new MemberAccessSuffixPostfixSuffixNode { Name = member, Origin = source.Origin, Span = member.Span });
            }

            if(rank is not null && index is not null)
            {
                suffixes.Add(new IndexSuffixPostfixSuffixNode { Index = Wrap(index, index, []), Span = rank.Span, Origin = rank.Origin });
            }

            return Postfix(source, primary, suffixes.MoveToImmutable());
        }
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