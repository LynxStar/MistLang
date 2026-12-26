using Mist.Generated;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Storm.Runtime;

namespace Mist.ProgramModel.Construction.Binding;

/// <summary>
/// The types one binding of a body gives its numbered reads past an open pack. Several closings answer together
/// only where they agree, which is what a tree that cannot branch needs.
/// </summary>
internal sealed class TupleReadBinding(IReadOnlyList<TypeSubstitution> closings, bool isOpaque = false)
{
    private readonly List<(TuplePositionType Position, IMistType Type)> reads = [];

    public int WrittenReads => reads.Count(read => !IsPacked(read.Position, read.Type));

    public bool IsPartial => reads.Exists(read => read.Type is TuplePositionType);

    public static bool Open(TypeParameter parameter)
    {
        return parameter.IsPack && parameter.PackLength is null;
    }

    public static bool NamesPosition(SyntaxNode node)
    {
        return (node is MemberAccessSuffixPostfixSuffixNode access && SpreadProjectionName.TryGetIndex("Item", access.Name.Lexeme, out _))
            || node.Children().Any(NamesPosition);
    }

    public static IMistType Written(TuplePositionType position)
    {
        return position.Shape.ElementTypes.ElementAtOrDefault(position.Index) is { } written and not SpreadType ? written : position;
    }

    public IMistType Read(TuplePositionType position)
    {
        var type = Answer(position);
        if(!reads.Exists(read => SamePosition(read.Position, position)))
        {
            reads.Add((position, type));
        }

        return type;
    }

    public bool Covers(TupleReadBinding other)
    {
        return reads.TrueForAll(read => TypeIdentity.Same(other.Answer(read.Position), read.Type)
            || (read.Type is TuplePositionType && other.Answer(read.Position) is TuplePositionType));
    }

    public Expression? Condition(SyntaxNode node, BuilderContext context)
    {
        var type = context.Resolver.LookupWellKnown(WellKnownTypes.Type);
        var boolean = context.Resolver.LookupWellKnown(WellKnownTypes.Boolean);
        return reads.Where(read => read.Type is not TuplePositionType)
            .Select(read => (Expression)new BinaryExpression(node,
                new TypeLiteralExpression(node, read.Position, type), BinaryOperatorKind.Equal,
                new TypeLiteralExpression(node, read.Type, type), boolean))
            .Aggregate((Expression?)null, (tested, test) => tested is null ? test : new BinaryExpression(node, tested, BinaryOperatorKind.LogicalAnd, test, boolean));
    }

    private IMistType Answer(TuplePositionType position)
    {
        if(isOpaque)
        {
            return position;
        }

        var answers = closings.Select(closing => Element(closing, position)).OfType<IMistType>().ToList();
        return answers.Count == 0 ? Written(position)
            : answers.TrueForAll(answer => TypeIdentity.Same(answer, answers[0])) ? answers[0]
            : position;
    }

    private static IMistType? Element(TypeSubstitution closing, TuplePositionType position)
    {
        var remaining = position.Index;
        foreach(var element in position.Shape.ElementTypes)
        {
            if(element is not SpreadType spread)
            {
                if(remaining-- == 0)
                {
                    return element;
                }

                continue;
            }

            if(spread.Operand is not TypeParameter pack || closing.Bindings.GetValueOrDefault(pack) is not LiftedType { Value: TypePackValue held })
            {
                return null;
            }

            if(remaining < held.Elements.Length)
            {
                return held.Elements[remaining];
            }

            remaining -= held.Elements.Length;
        }

        return null;
    }

    private static bool IsPacked(TuplePositionType position, IMistType type)
    {
        return !position.Shape.ElementTypes.Any(element => ReferenceEquals(element, type));
    }

    private static bool SamePosition(TuplePositionType left, TuplePositionType right)
    {
        return left.Index == right.Index && TypeIdentity.Same(left.Shape, right.Shape);
    }
}