using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel;

/// <summary>
/// The value a compile-time constant default computes, as the emitted C# computes it, or null where that
/// is not known here. Integral values are carried as Int128 and wrap to their type, as Mist's arithmetic
/// does; floating-point and decimal values compute in their own CLR type.
/// </summary>
internal static class DefaultConstant
{
    public static bool IsZero(object constant)
    {
        return constant switch
        {
            Int128 number => number == 0,
            bool flag => !flag,
            char character => character == '\0',
            double real => BitConverter.DoubleToInt64Bits(real) == 0,
            float real => BitConverter.SingleToInt32Bits(real) == 0,
            decimal number => decimal.GetBits(number).All(part => part == 0),
            _ => false,
        };
    }

    public static object? Evaluate(Expression expression)
    {
        return Evaluate(expression, null);
    }

    public static object? Evaluate(Expression expression, Dictionary<EnumMember, object?>? members, bool operatorOperand = false)
    {
        return expression switch
        {
            MemberAccessExpression { Member: EnumMemberResult { Member: var member, DeclaringType: var owner } } when members is not null => Read(owner, member, members),
            LiteralExpression literal => Normalize(literal.Value),
            DefaultExpression { Type: var type } when EnumClosings.Declared(OperatorAdmissibility.Underlying(type)) is { Assembly.HasMistSource: true } declared
                => members is not null && declared.MembersList.Find(member => member.IsDefault) is { } chosen ? Read(declared, chosen, members) : null,
            DefaultExpression { Type: var type } => Zero(type),
            UnaryExpression unary when IsBuiltIn(unary.Operator) => Unary(unary, members, operatorOperand),
            BinaryExpression binary when IsBuiltIn(binary.Operator) => Binary(binary, members, operatorOperand),
            CastExpression { IsConditional: false } cast when IsBuiltIn(cast.Operator) && OperatorAdmissibility.Underlying(cast.Type) is StructType { IsSupplied: true }
                => Evaluate(cast.Operand, members, operatorOperand) is { } operand ? Convert(operand, cast.Type) : null,
            ImplicitConversionExpression conversion when IsBuiltIn(conversion.Operator)
                => Evaluate(conversion.Operand, members, operatorOperand) is { } operand ? Convert(operand, conversion.Type) : null,
            AsExpression { Kind: AsConversionKind.Identity } same when operatorOperand => Evaluate(same.Operand, members, operatorOperand),
            CloneExpression clone => Evaluate(clone.Source, members, operatorOperand),
            ResultIdentityExpression identity => Evaluate(identity.Operand, members, operatorOperand),
            _ => ClrConstant.Of(expression) is { } stored ? Normalize(stored.Value) : null,
        };
    }

    public static object? Read(IMistType owner, EnumMember member, Dictionary<EnumMember, object?> members)
    {
        if(members.TryGetValue(member, out var known))
        {
            return known;
        }

        members[member] = null;
        return members[member] = member.Value is { } value && EnumClosings.Declared(owner)?.UnderlyingType is { } backing
            && Evaluate(value, members) is { } held ? Convert(held, backing) : null;
    }

    private static object? Normalize(object? value)
    {
        return IntegralConstant.Of(value) is { } integral ? integral : value is bool or char or double or float or decimal ? value : null;
    }

    private static object? Zero(IMistType type)
    {
        return OperatorAdmissibility.Underlying(type) is StructType { IsSupplied: true } ? Convert(Int128.Zero, type) ?? Convert(false, type) ?? Convert('\0', type) : null;
    }

    private static Int128? Number(object? value)
    {
        return value switch
        {
            Int128 number => number,
            char character => character,
            _ => null,
        };
    }

    private static object? Unary(UnaryExpression unary, Dictionary<EnumMember, object?>? members, bool operatorOperand)
    {
        var operand = Evaluate(unary.Operand, members, operatorOperand);
        return (unary.OperatorKind, Number(operand) ?? operand) switch
        {
            (UnaryOperatorKind.BitwiseNot, Int128 number) when members is not null => Complement(unary.Type, number, operatorOperand),
            (UnaryOperatorKind.Negate, Int128 number) => Wrap(-number, unary.Type),
            (UnaryOperatorKind.Negate, double real) => -real,
            (UnaryOperatorKind.Negate, float real) => -real,
            (UnaryOperatorKind.Negate, decimal number) => -number,
            (UnaryOperatorKind.LogicalNot, bool flag) => !flag,
            _ => null,
        };
    }

    private static IMistType BitwiseType(IMistType type, bool operatorOperand)
    {
        return operatorOperand ? EnumClosings.Underlying(OperatorAdmissibility.Underlying(type)) ?? type : type;
    }

    private static Int128? Complement(IMistType type, Int128 number, bool operatorOperand)
    {
        var backing = BitwiseType(type, operatorOperand);
        var bits = ~number;
        if(operatorOperand && EnumClosings.Declared(OperatorAdmissibility.Underlying(type)) is { Packing: not null, FlagWidth: var width } flags && width <= 64)
        {
            bits &= (Int128)(flags.OwnedFlags & ulong.MaxValue);
        }

        return BitwiseOperators.Width(backing) > 0 ? BitwiseOperators.Truncate(backing, bits) : null;
    }

    private static object? Binary(BinaryExpression binary, Dictionary<EnumMember, object?>? members, bool operatorOperand)
    {
        if(binary.OperatorKind is BinaryOperatorKind.LogicalAnd or BinaryOperatorKind.LogicalOr)
        {
            var decides = binary.OperatorKind == BinaryOperatorKind.LogicalOr;
            return Evaluate(binary.Left, members, operatorOperand) is bool left
                ? left == decides ? decides : Evaluate(binary.Right, members, operatorOperand) as bool?
                : null;
        }

        var operands = (Evaluate(binary.Left, members, operatorOperand), Evaluate(binary.Right, members, operatorOperand));
        if(Number(operands.Item1) is { } first && Number(operands.Item2) is { } second)
        {
            return members is not null && BitwiseOperators.IsBinary(binary.OperatorKind)
                ? BitwiseOperators.Fold(BitwiseType(binary.Type, operatorOperand), binary.OperatorKind, first, second)
                : Compare(binary.OperatorKind, first.CompareTo(second)) ?? Integral(binary, first, second);
        }

        return operands switch
        {
            (double left, double right) => Ordered(binary.OperatorKind, left, right) ?? Real(binary.OperatorKind, left, right),
            (float left, float right) => Ordered(binary.OperatorKind, left, right) ?? Real(binary.OperatorKind, left, right),
            (decimal left, decimal right) => Compare(binary.OperatorKind, left.CompareTo(right)) ?? Decimal(binary.OperatorKind, left, right),
            (bool left, bool right) => binary.OperatorKind switch
            {
                BinaryOperatorKind.Equal => left == right,
                BinaryOperatorKind.NotEqual => left != right,
                _ => null,
            },
            _ => null,
        };
    }

    private static object? Integral(BinaryExpression binary, Int128 left, Int128 right)
    {
        return binary.OperatorKind switch
        {
            BinaryOperatorKind.Add => Wrap(left + right, binary.Type),
            BinaryOperatorKind.Subtract => Wrap(left - right, binary.Type),
            BinaryOperatorKind.Multiply => Wrap(unchecked(left * right), binary.Type),
            BinaryOperatorKind.Divide when right != 0 && IntegralConstant.Fits(left / right, binary.Type) => left / right,
            BinaryOperatorKind.Modulo when right != 0 && IntegralConstant.Fits(left / right, binary.Type) => left % right,
            _ => null,
        };
    }

    private static object? Real<T>(BinaryOperatorKind kind, T left, T right)
        where T : System.Numerics.IFloatingPointIeee754<T>
    {
        return kind switch
        {
            BinaryOperatorKind.Add => left + right,
            BinaryOperatorKind.Subtract => left - right,
            BinaryOperatorKind.Multiply => left * right,
            BinaryOperatorKind.Divide => left / right,
            BinaryOperatorKind.Modulo => left % right,
            _ => null,
        };
    }

    private static object? Decimal(BinaryOperatorKind kind, decimal left, decimal right)
    {
        try
        {
            return kind switch
            {
                BinaryOperatorKind.Add => left + right,
                BinaryOperatorKind.Subtract => left - right,
                BinaryOperatorKind.Multiply => left * right,
                BinaryOperatorKind.Divide when right != 0 => left / right,
                BinaryOperatorKind.Modulo when right != 0 => left % right,
                _ => null,
            };
        }
        catch(OverflowException)
        {
            return null;
        }
    }

    private static object? Ordered<T>(BinaryOperatorKind kind, T left, T right)
        where T : System.Numerics.IFloatingPointIeee754<T>
    {
        return kind switch
        {
            BinaryOperatorKind.Equal => left == right,
            BinaryOperatorKind.NotEqual => left != right,
            BinaryOperatorKind.LessThan => left < right,
            BinaryOperatorKind.GreaterThan => left > right,
            BinaryOperatorKind.LessThanOrEqual => left <= right,
            BinaryOperatorKind.GreaterThanOrEqual => left >= right,
            _ => null,
        };
    }

    private static object? Compare(BinaryOperatorKind kind, int order)
    {
        return kind switch
        {
            BinaryOperatorKind.Equal => order == 0,
            BinaryOperatorKind.NotEqual => order != 0,
            BinaryOperatorKind.LessThan => order < 0,
            BinaryOperatorKind.GreaterThan => order > 0,
            BinaryOperatorKind.LessThanOrEqual => order <= 0,
            BinaryOperatorKind.GreaterThanOrEqual => order >= 0,
            _ => null,
        };
    }

    private static object? Convert(object value, IMistType target)
    {
        target = OperatorAdmissibility.Underlying(target);
        var name = target.FullyQualifiedName;
        var integral = Number(value);

        if(IntegralConstant.IsIntegral(target))
        {
            return integral is { } fitted && IntegralConstant.Fits(fitted, target) ? fitted : null;
        }

        var signed = integral is { } whole && whole >= long.MinValue && whole <= long.MaxValue;

        return value switch
        {
            Int128 number when name == WellKnownTypes.Double.FullyQualifiedName => signed ? (long)number : (double)(ulong)number,
            Int128 number when name == WellKnownTypes.Single.FullyQualifiedName => signed ? (long)number : (float)(ulong)number,
            Int128 number when name == WellKnownTypes.Decimal.FullyQualifiedName => signed ? (long)number : (decimal)(ulong)number,
            float real when name == WellKnownTypes.Double.FullyQualifiedName => (double)real,
            _ when name == KindOf(value) => value,
            _ => null,
        };
    }

    private static string? KindOf(object value)
    {
        return value switch
        {
            double => WellKnownTypes.Double.FullyQualifiedName,
            float => WellKnownTypes.Single.FullyQualifiedName,
            decimal => WellKnownTypes.Decimal.FullyQualifiedName,
            bool => WellKnownTypes.Boolean.FullyQualifiedName,
            char => WellKnownTypes.Char.FullyQualifiedName,
            _ => null,
        };
    }

    private static object? Wrap(Int128 value, IMistType type)
    {
        return OperatorAdmissibility.Underlying(type).FullyQualifiedName switch
        {
            var name when name == WellKnownTypes.SByte.FullyQualifiedName => (Int128)unchecked((sbyte)value),
            var name when name == WellKnownTypes.Byte.FullyQualifiedName => (Int128)unchecked((byte)value),
            var name when name == WellKnownTypes.Int16.FullyQualifiedName => (Int128)unchecked((short)value),
            var name when name == WellKnownTypes.UInt16.FullyQualifiedName => (Int128)unchecked((ushort)value),
            var name when name == WellKnownTypes.Int32.FullyQualifiedName => (Int128)unchecked((int)value),
            var name when name == WellKnownTypes.UInt32.FullyQualifiedName => (Int128)unchecked((uint)value),
            var name when name == WellKnownTypes.Int64.FullyQualifiedName => (Int128)unchecked((long)value),
            var name when name == WellKnownTypes.UInt64.FullyQualifiedName => (Int128)unchecked((ulong)value),
            _ => null,
        };
    }

    private static bool IsBuiltIn(Method? declared)
    {
        return declared is null or { IsSupplied: true };
    }
}