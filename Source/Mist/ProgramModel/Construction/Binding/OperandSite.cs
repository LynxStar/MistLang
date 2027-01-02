using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;

namespace Mist.ProgramModel.Construction.Binding;

internal sealed class OperandSite(BindingContext ctx, Scope scope) : IOperandSite
{
    public object Start()
    {
        return scope;
    }

    public object? Parent(object current)
    {
        return ((Scope)current).Parent;
    }

    public bool Reference(IAliasName local)
    {
        return ((LocalVariable)local).IsRef;
    }

    public string Name(IAliasName local)
    {
        return ((LocalVariable)local).Name;
    }

    public IReadOnlySet<string> Assigned()
    {
        return ctx.AssignedLocals;
    }

    public bool DecimalLocal(IAliasName local)
    {
        return RealRequirement.KindOf(((LocalVariable)local).Type) == RealKind.Decimal;
    }

    public IAliasName? Local(IFailureValue operand)
    {
        return (operand as LocalReferenceExpression)?.Local;
    }

    public bool Binary(IFailureValue operand)
    {
        return operand is BinaryExpression;
    }

    public bool UserOperator(IFailureValue operand)
    {
        return ((BinaryExpression)operand).Operator is { Modifiers.IsIntrinsic: false };
    }

    public IFailureValue Left(IFailureValue operand)
    {
        return ((BinaryExpression)operand).Left;
    }

    public IFailureValue Right(IFailureValue operand)
    {
        return ((BinaryExpression)operand).Right;
    }

    public IFailureValue? IntrinsicSource(IFailureValue operand)
    {
        return operand is ImplicitConversionExpression { Operator.Modifiers.IsIntrinsic: true } conversion ? conversion.Operand : null;
    }

    public bool Integral(IFailureValue operand)
    {
        return Requirement.IsIntegral(((Expression)operand).Type);
    }

    public bool DecimalType(IFailureValue operand)
    {
        return RealRequirement.KindOf(((Expression)operand).Type) == RealKind.Decimal;
    }

    public Int128? Exact(IFailureValue operand)
    {
        return IntegerOperandValue.Exact(ctx, scope, (Expression)operand);
    }

    public long? Signed(Int128 value)
    {
        return value >= long.MinValue && value <= long.MaxValue ? (long)value : null;
    }

    public object AllIntegers()
    {
        return Admitted.Everything;
    }

    public bool Everything(object values)
    {
        return ((Admitted)values).IsEverything;
    }

    public object? IntegerTypeSet(IFailureValue operand)
    {
        return Requirement.ValuesOf(((Expression)operand).Type);
    }

    public object IntegerPoint(long value)
    {
        return Admitted.Exactly(value);
    }

    public object Interval(OperatorKind kind, long value)
    {
        return Requirement.Interval(Comparison(kind), value);
    }

    public object IntegerAnd(object left, object right)
    {
        return ((Admitted)left).And((Admitted)right);
    }

    public object IntegerNot(object values)
    {
        return ((Admitted)values).Not();
    }

    public object? IntegerAt(IAliasBody body, IAliasName local)
    {
        return ctx.ArithmeticFacts.TryGetValue((((BodyScope)body).Identity, (LocalVariable)local), out var held) ? held : null;
    }

    public void StoreInteger(IAliasName local, object values)
    {
        ctx.ArithmeticFacts.Set((((BodyScope)scope).Identity, (LocalVariable)local), (Admitted)values);
    }

    public void StoreConstant(IAliasName local, Int128 value)
    {
        ctx.IntegerConstants.Set((LocalVariable)local, value);
    }

    public object AllDecimals()
    {
        return RealSet.Everything(RealKind.Decimal);
    }

    public object? DecimalTypeSet(IFailureValue operand)
    {
        return RealRequirement.OfType(((Expression)operand).Type);
    }

    public object? DecimalLiteral(IFailureValue operand)
    {
        return RealRequirement.LiteralOf((Expression)operand) is { } literal ? RealSet.Exactly(RealKind.Decimal, literal) : null;
    }

    public decimal ToDecimal(Int128 value)
    {
        return (decimal)value;
    }

    public object DecimalPoint(decimal value)
    {
        return RealSet.Exactly(RealKind.Decimal, new LiteralValue(value, "Standard.Decimal"))!;
    }

    public decimal? Singleton(object values)
    {
        return DecimalArithmeticProof.Exact((RealSet)values);
    }

    public decimal? Calculate(IFailureValue operand, decimal left, decimal right)
    {
        return DecimalArithmeticProof.Calculate(((BinaryExpression)operand).OperatorKind, left, right);
    }

    public object? Compare(OperatorKind kind, decimal value)
    {
        return RealSet.Compare(RealKind.Decimal, Comparison(kind), new LiteralValue(value, "Standard.Decimal"));
    }

    public object DecimalAnd(object left, object right)
    {
        return ((RealSet)left).And((RealSet)right);
    }

    public object DecimalNot(object values)
    {
        return ((RealSet)values).Not();
    }

    public object? DecimalAt(IAliasBody body, IAliasName local)
    {
        return ctx.DecimalFacts.TryGetValue((((BodyScope)body).Identity, (LocalVariable)local), out var held) ? held : null;
    }

    public void StoreDecimal(IAliasName local, object values)
    {
        ctx.DecimalFacts.Set((((BodyScope)scope).Identity, (LocalVariable)local), (RealSet)values);
    }

    public OperatorKind? Kind(IFailureValue operand)
    {
        return ((BinaryExpression)operand).OperatorKind switch
        {
            BinaryOperatorKind.Equal => OperatorKind.EqualEqual,
            BinaryOperatorKind.LessThan => OperatorKind.LessThan,
            BinaryOperatorKind.GreaterThan => OperatorKind.GreaterThan,
            BinaryOperatorKind.LessThanOrEqual => OperatorKind.LessThanOrEqual,
            BinaryOperatorKind.GreaterThanOrEqual => OperatorKind.GreaterThanOrEqual,
            BinaryOperatorKind.NotEqual => OperatorKind.NotEqual,
            BinaryOperatorKind.LogicalAnd => OperatorKind.LogicalAnd,
            BinaryOperatorKind.LogicalOr => OperatorKind.LogicalOr,
            BinaryOperatorKind.Add => OperatorKind.Plus,
            BinaryOperatorKind.Subtract => OperatorKind.Minus,
            BinaryOperatorKind.Multiply => OperatorKind.Star,
            BinaryOperatorKind.Divide => OperatorKind.Slash,
            BinaryOperatorKind.Modulo => OperatorKind.Modulo,
            _ => null,
        };
    }

    internal static OperatorKind Relation(ComparisonKind kind)
    {
        return kind switch
        {
            ComparisonKind.Equal => OperatorKind.EqualEqual,
            ComparisonKind.LessThan => OperatorKind.LessThan,
            ComparisonKind.GreaterThan => OperatorKind.GreaterThan,
            ComparisonKind.LessThanOrEqual => OperatorKind.LessThanOrEqual,
            ComparisonKind.GreaterThanOrEqual => OperatorKind.GreaterThanOrEqual,
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };
    }

    private static ComparisonKind Comparison(OperatorKind kind)
    {
        return kind switch
        {
            OperatorKind.EqualEqual => ComparisonKind.Equal,
            OperatorKind.LessThan => ComparisonKind.LessThan,
            OperatorKind.GreaterThan => ComparisonKind.GreaterThan,
            OperatorKind.LessThanOrEqual => ComparisonKind.LessThanOrEqual,
            OperatorKind.GreaterThanOrEqual => ComparisonKind.GreaterThanOrEqual,
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };
    }
}