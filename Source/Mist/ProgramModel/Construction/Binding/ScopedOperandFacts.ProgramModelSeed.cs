using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Scopes;

namespace Mist.ProgramModel.Construction.Binding;

internal interface IOperandSite
{
    OperatorKind? Kind(IFailureValue operand);
    object Start();
    object? Parent(object current);
    bool Reference(IAliasName variable);
    string Name(IAliasName variable);
    IReadOnlySet<string> Assigned();
    bool DecimalLocal(IAliasName variable);
    IAliasName? Local(IFailureValue operand);
    bool Binary(IFailureValue operand);
    bool UserOperator(IFailureValue operand);
    IFailureValue Left(IFailureValue operand);
    IFailureValue Right(IFailureValue operand);
    IFailureValue? IntrinsicSource(IFailureValue operand);
    bool Integral(IFailureValue operand);
    bool DecimalType(IFailureValue operand);
    Int128? Exact(IFailureValue operand);
    long? Signed(Int128 value);
    object AllIntegers();
    bool Everything(object values);
    object? IntegerTypeSet(IFailureValue operand);
    object IntegerPoint(long value);
    object Interval(OperatorKind kind, long value);
    object IntegerAnd(object left, object right);
    object IntegerNot(object values);
    object? IntegerAt(IAliasBody body, IAliasName variable);
    void StoreInteger(IAliasName variable, object values);
    void StoreConstant(IAliasName variable, Int128 value);
    object AllDecimals();
    object? DecimalTypeSet(IFailureValue operand);
    object? DecimalLiteral(IFailureValue operand);
    decimal ToDecimal(Int128 value);
    object DecimalPoint(decimal value);
    decimal? Singleton(object values);
    decimal? Calculate(IFailureValue operand, decimal left, decimal right);
    object? Compare(OperatorKind kind, decimal value);
    object DecimalAnd(object left, object right);
    object DecimalNot(object values);
    object? DecimalAt(IAliasBody body, IAliasName variable);
    void StoreDecimal(IAliasName variable, object values);
}

internal static class ScopedOperandFacts
{
    public static bool Mutable(bool reference, IReadOnlySet<string> assigned, string name)
    {
        return reference || assigned.Contains(name);
    }

    private static bool Unstable(IOperandSite site, IAliasName variable)
    {
        return Mutable(site.Reference(variable), site.Assigned(), site.Name(variable));
    }

    public static IAliasBody? FirstBody(IOperandSite site)
    {
        var cursor = site.Start();
        while(cursor is not null)
        {
            if(cursor is IAliasBody body)
            {
                return body;
            }

            cursor = site.Parent(cursor);
        }

        return null;
    }

    public static object FactFor(IOperandSite site, IAliasName variable)
    {
        var result = site.AllIntegers();
        if(Unstable(site, variable))
        {
            return result;
        }

        var cursor = FirstBody(site);
        while(cursor is IAliasBody body)
        {
            var held = site.IntegerAt(body, variable);
            if(held is not null)
            {
                if(site.Everything(held))
                {
                    return result;
                }

                result = site.IntegerAnd(result, held);
            }

            cursor = body.Enclosing;
        }

        return result;
    }

    private static long? Bound(IOperandSite site, IFailureValue operand)
    {
        if(site.Exact(operand) is Int128 value)
        {
            return site.Signed(value);
        }

        return null;
    }

    public static object Integer(IOperandSite site, IFailureValue operand)
    {
        var values = site.AllIntegers();
        if(Bound(site, operand) is long constant)
        {
            values = site.IntegerAnd(values, site.IntegerPoint(constant));
        }

        var declared = site.IntegerTypeSet(operand);
        if(declared is not null)
        {
            values = site.IntegerAnd(values, declared);
        }

        if(site.Local(operand) is IAliasName variable)
        {
            values = site.IntegerAnd(values, FactFor(site, variable));
        }

        return values;
    }

    public static object DecimalValues(IOperandSite site, IFailureValue operand)
    {
        if(site.IntrinsicSource(operand) is IFailureValue source && site.DecimalType(operand)
            && (site.Integral(source) || site.DecimalType(source)))
        {
            return DecimalValues(site, source);
        }

        if(site.Integral(operand))
        {
            if(site.Exact(operand) is Int128 number)
            {
                return site.DecimalPoint(site.ToDecimal(number));
            }

            return site.AllDecimals();
        }

        var values = site.DecimalTypeSet(operand) ?? site.AllDecimals();
        var literal = site.DecimalLiteral(operand);
        if(literal is not null)
        {
            values = site.DecimalAnd(values, literal);
        }

        if(site.Local(operand) is IAliasName variable && !Unstable(site, variable))
        {
            var cursor = FirstBody(site);
            while(cursor is IAliasBody body)
            {
                var held = site.DecimalAt(body, variable);
                if(held is not null)
                {
                    values = site.DecimalAnd(values, held);
                }

                cursor = body.Enclosing;
            }
        }

        if(site.Binary(operand) && !site.UserOperator(operand)
            && site.Singleton(DecimalValues(site, site.Left(operand))) is decimal left
            && site.Singleton(DecimalValues(site, site.Right(operand))) is decimal right
            && site.Calculate(operand, left, right) is decimal result)
        {
            values = site.DecimalAnd(values, site.DecimalPoint(result));
        }

        return values;
    }

    public static void DeclareDecimal(IOperandSite site, IAliasName variable, IFailureValue? initializer)
    {
        if(initializer is IFailureValue value && site.DecimalLocal(variable) && !Unstable(site, variable))
        {
            site.StoreDecimal(variable, DecimalValues(site, value));
        }
    }

    public static void Declared(IOperandSite site, IAliasName variable, IFailureValue? initializer)
    {
        DeclareDecimal(site, variable, initializer);
        if(!Unstable(site, variable) && initializer is IFailureValue value)
        {
            site.StoreInteger(variable, Integer(site, value));
            if(site.Exact(value) is Int128 constant)
            {
                site.StoreConstant(variable, constant);
            }
        }
    }

    public static OperatorKind Mirror(OperatorKind kind)
    {
        if(kind == OperatorKind.LessThan)
        {
            return OperatorKind.GreaterThan;
        }

        if(kind == OperatorKind.GreaterThan)
        {
            return OperatorKind.LessThan;
        }

        if(kind == OperatorKind.LessThanOrEqual)
        {
            return OperatorKind.GreaterThanOrEqual;
        }

        if(kind == OperatorKind.GreaterThanOrEqual)
        {
            return OperatorKind.LessThanOrEqual;
        }

        return kind;
    }

    public static bool Comparison(OperatorKind kind)
    {
        return kind is OperatorKind.EqualEqual or OperatorKind.NotEqual
            or OperatorKind.LessThan or OperatorKind.GreaterThan
            or OperatorKind.LessThanOrEqual or OperatorKind.GreaterThanOrEqual;
    }

    public static void Learn(IOperandSite site, IFailureValue condition, bool holds)
    {
        if(site.Binary(condition) && site.Kind(condition) is OperatorKind op)
        {
            if(op == OperatorKind.LogicalAnd && holds)
            {
                Learn(site, site.Left(condition), true);
                Learn(site, site.Right(condition), true);
                return;
            }

            if(site.UserOperator(condition) || !Comparison(op))
            {
                return;
            }

            var kind = op;
            var effective = holds;
            if(op == OperatorKind.NotEqual)
            {
                kind = OperatorKind.EqualEqual;
                effective = !holds;
            }

            var left = site.Left(condition);
            var right = site.Right(condition);
            if(site.Local(left) is IAliasName subject && Bound(site, right) is long bound)
            {
                NarrowInteger(site, subject, kind, bound, effective);
            }
            else if(site.Local(right) is IAliasName mirrored && Bound(site, left) is long limit)
            {
                NarrowInteger(site, mirrored, Mirror(kind), limit, effective);
            }

            if(site.Local(left) is IAliasName real)
            {
                NarrowDecimal(site, real, kind, right, effective);
            }
            else if(site.Local(right) is IAliasName reverse)
            {
                NarrowDecimal(site, reverse, Mirror(kind), left, effective);
            }
        }
    }

    private static void NarrowInteger(IOperandSite site, IAliasName variable, OperatorKind kind, long bound, bool holds)
    {
        if(Unstable(site, variable))
        {
            return;
        }

        var interval = site.Interval(kind, bound);
        var values = interval;
        if(!holds)
        {
            values = site.IntegerNot(interval);
        }

        if(site.Start() is IAliasBody body)
        {
            var existing = site.IntegerAt(body, variable);
            if(existing is not null && !site.Everything(existing))
            {
                values = site.IntegerAnd(existing, values);
            }
        }

        site.StoreInteger(variable, values);
    }

    public static void NarrowDecimal(IOperandSite site, IAliasName variable, OperatorKind kind, IFailureValue bound, bool holds)
    {
        if(!Unstable(site, variable) && site.DecimalLocal(variable)
            && site.Singleton(DecimalValues(site, bound)) is decimal constant)
        {
            var narrowed = site.Compare(kind, constant);
            if(narrowed is null)
            {
                return;
            }

            var values = narrowed;
            if(!holds)
            {
                values = site.DecimalNot(narrowed);
            }

            if(site.Start() is IAliasBody body)
            {
                var existing = site.DecimalAt(body, variable);
                if(existing is not null)
                {
                    values = site.DecimalAnd(existing, values);
                }
            }

            site.StoreDecimal(variable, values);
        }
    }
}