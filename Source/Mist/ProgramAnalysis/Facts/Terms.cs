using Mist.ProgramAnalysis.Content;
using System.Numerics;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Facts;

internal static class Terms
{
    public static Term? Read(Expression expression, Bindings bindings)
    {
        return Read(expression, read => Holder(read, bindings) is { } holder ? bindings.Get(holder) : null);
    }

    public static Term? Read(Expression expression, Func<Expression, Value?> readHolder)
    {
        return ReadNamed(expression, read => read is PropertyReferenceExpression or TypeReferenceExpression ? null
            : readHolder(read) is { } value ? new Term(value) : null);
    }

    public static Term? ReadNamed(Expression expression, Func<Expression, Term?> readName)
    {
        if(Requirement.Constant(expression) is { } constant)
        {
            return new Term(constant);
        }

        if(expression is LiteralExpression literal && IntegralConstant.Of(literal.Value) is { } large)
        {
            return new Term((BigInteger)large);
        }

        if(((expression is BinaryExpression { Operator: null or { Modifiers.IsIntrinsic: true } } bitwise && BitwiseOperators.IsBinary(bitwise.OperatorKind))
                || expression is UnaryExpression { OperatorKind: UnaryOperatorKind.BitwiseNot, Operator: null or { Modifiers.IsIntrinsic: true } })
            && IntegralConstant.Fold(expression) is { } folded)
        {
            return new Term((BigInteger)folded);
        }

        if(expression is LiteralExpression real && RealNumbers.Whole(real.Value) is { } whole)
        {
            return new Term(whole);
        }

        switch(expression)
        {
            case LocalReferenceExpression or FieldReferenceExpression or PropertyReferenceExpression or TypeReferenceExpression
                or MemberAccessExpression { IsConditional: false, IsFailed: false }:
                return readName(expression);

            case UnaryExpression { OperatorKind: UnaryOperatorKind.Negate, Operator: null or { Modifiers.IsIntrinsic: true } } unary:
                return ReadNamed(unary.Operand, readName)?.Scale(-1);

            case BinaryExpression { Operator: null or { Modifiers.IsIntrinsic: true } } binary:
                var left = ReadNamed(binary.Left, readName);
                var right = ReadNamed(binary.Right, readName);
                return left is null || right is null ? null : binary.OperatorKind switch
                {
                    BinaryOperatorKind.Add => left.Add(right),
                    BinaryOperatorKind.Subtract => left.Subtract(right),
                    BinaryOperatorKind.Multiply when left.Variables.Length == 0 => right.Scale(left.Constant),
                    BinaryOperatorKind.Multiply when right.Variables.Length == 0 => left.Scale(right.Constant),
                    _ => null,
                };

            default:
                return null;
        }
    }

    public static object? Holder(Expression expression, Bindings bindings)
    {
        var place = SourcePlace.Of(expression);
        if(place.Conditional || place.Failed)
        {
            return null;
        }

        if(place.Holder is { } direct)
        {
            return direct;
        }

        if(place is { Receiver: TypeReferenceExpression { ReferencedType: MemberType }, Field: { Modifiers.IsStatic: true } field,
            Site: MemberAccessExpression { Member: FieldResult { BaseConstructions.Count: 0 } } })
        {
            return field;
        }

        return place is { Site: MemberAccessExpression, Receiver: { } holder, Declaration: { } member }
            && Holder(holder, bindings) is { } receiver && bindings.Get(receiver) is { } value
                ? new MemberHolder(value, place.CanonicalField ?? member) : null;
    }
}