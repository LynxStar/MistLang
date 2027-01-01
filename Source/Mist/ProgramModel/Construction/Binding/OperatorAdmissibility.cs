using Mist.ProgramAnalysis;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Binding;

/// <summary>
/// One home for the binder, which types the expression by it, and the operator rule, which reports by
/// it, so the two cannot disagree about what the language allows. An intrinsic or projected type takes
/// equality against itself because its equality is the CLR's to define and Roslyn's to judge, where a
/// Mist class has none unless it declares one. An indeterminate operand defers the decision, except
/// that equality on a type parameter requires an applicable operator, and any other operator beside one is a
/// declared operator where one applies and a string where it joins one. Unknown admits NOTHING, which
/// is the unknown-type spec's rule, and a union admits nothing either, its constituents being what an
/// operator would have to agree on.
/// </summary>
internal static class OperatorAdmissibility
{
    public static IMistType? ResultType(
        BinaryOperatorKind op, IMistType left, IMistType right, Func<WellKnownType, IMistType> wellKnown, TypeInterner? interner = null,
        IReadOnlyList<Int128?>? constants = null)
    {
        return Binary(op, left, right, wellKnown, constants, interner).Type;
    }

    public static OperatorChoice Binary(
        BinaryOperatorKind op, IMistType left, IMistType right, Func<WellKnownType, IMistType> wellKnown,
        IReadOnlyList<Int128?>? constants = null, TypeInterner? interner = null)
    {
        if(BitwiseOperators.IsBinary(op))
        {
            var first = Underlying(left);
            var second = Underlying(right);
            if(!BitwiseOperators.IsShift(op) && EnumClosings.Declared(first) is { IsFlags: true })
            {
                return OperatorChoice.Typed(TypeIdentity.Same(first, second) ? first : null);
            }

            if(BitwiseOperators.Width(first) == 0 || BitwiseOperators.Width(second) == 0)
            {
                return OperatorChoice.None;
            }

            var preservesLeft = BitwiseOperators.IsShift(op)
                || (first.FullyQualifiedName == second.FullyQualifiedName && !Is(first, WellKnownTypes.Char));
            return OperatorChoice.Typed(preservesLeft ? first
                : PairsWithSigned(first, second) ? wellKnown(WellKnownTypes.UInt64)
                : Binary(BinaryOperatorKind.Add, first, second, wellKnown, constants, interner).Type);
        }

        var equality = op is BinaryOperatorKind.Equal or BinaryOperatorKind.NotEqual;
        if((EnumClosings.Declared(Underlying(left))?.Packing is not null || EnumClosings.Declared(Underlying(right))?.Packing is not null)
            && !(equality && TypeIdentity.Same(Underlying(left), Underlying(right)))
            && !(op is BinaryOperatorKind.Add or BinaryOperatorKind.Concatenate && (Is(Underlying(left), WellKnownTypes.String) || Is(Underlying(right), WellKnownTypes.String))))
        {
            return OperatorChoice.None;
        }

        if(IsIndeterminate(left, allowTypeParameter: false) || IsIndeterminate(right, allowTypeParameter: false))
        {
            return OperatorChoice.Typed(left);
        }

        var open = !equality && (left is TypeParameter || right is TypeParameter);

        if(left is UnknownType || right is UnknownType || left is UnionType || right is UnionType)
        {
            return open ? OperatorChoice.Typed(left) : OperatorChoice.None;
        }

        if(DeclaredKind(op) is { } kind
            && OperatorSelection.Select(kind, [left, right], constants, interner) is var (selected, tied)
            && (selected is not null || tied.Count > 0)
            && !(open && tied.Append(selected).Any(candidate => candidate is { Declaration.Modifiers.IsIntrinsic: true })))
        {
            if(equality && selected is not null && (PackedStorage.IsPacked(left) || PackedStorage.IsPacked(right))
                && (!TypeIdentity.Same(left, selected.ParameterTypes[0]) || !TypeIdentity.Same(right, selected.ParameterTypes[1])))
            {
                return OperatorChoice.Typed(PackedStorage.Compares(left, right) ? wellKnown(WellKnownTypes.Boolean) : null);
            }

            return new OperatorChoice(selected?.ReturnType, selected, tied);
        }

        if(open)
        {
            return OperatorChoice.Typed(op == BinaryOperatorKind.Add && Is(Underlying(right), WellKnownTypes.String) ? wellKnown(WellKnownTypes.String) : left);
        }

        return PairsWithSigned(left, right) && !FitsUInt64(left, constants?[0]) && !FitsUInt64(right, constants?[1])
            && op is not (BinaryOperatorKind.Concatenate or BinaryOperatorKind.LogicalAnd or BinaryOperatorKind.LogicalOr)
            ? OperatorChoice.None
            : OperatorChoice.Typed(Builtin(op, left, right, wellKnown, interner));
    }

    /// <summary>
    /// Beside a ulong only the sign of the signed constant matters. Zero also stands for a switch whose
    /// arms all convert independently and for an enum member still awaiting binding. The operator rule
    /// checks the latter again once all members are bound.
    /// </summary>
    public static IReadOnlyList<Int128?> ConstantsOf(Expression left, Expression right)
    {
        var pairs = PairsWithSigned(left.Type, right.Type);
        return [constantOf(left), constantOf(right)];

        Int128? constantOf(Expression operand)
        {
            if(!pairs || Is(Underlying(operand.Type), WellKnownTypes.UInt64))
            {
                return ConstantConversion.IntegerConstant(operand);
            }

            while(operand is AsExpression { Kind: AsConversionKind.Identity } identity)
            {
                operand = identity.Operand;
            }

            if(operand is SwitchExpression choice)
            {
                return choice.Arms.All(arm => converts(arm.Result)) ? Int128.Zero : null;
            }

            var read = new Dictionary<EnumMember, object?>();
            return DefaultConstant.Evaluate(operand, read, operatorOperand: true) as Int128?
                ?? (read.Keys.Any(member => member.Value is null or UnresolvedExpression) ? Int128.Zero : null);
        }

        bool converts(Expression result)
        {
            var type = Underlying(result.Type);
            return Array.Exists(Unnegatable, candidate => Is(type, candidate)) || FitsUInt64(type, constantOf(result));
        }
    }

    private static bool PairsWithSigned(IMistType left, IMistType right)
    {
        var (first, second) = (Underlying(left), Underlying(right));
        return (Is(first, WellKnownTypes.UInt64) && signed(second)) || (Is(second, WellKnownTypes.UInt64) && signed(first));

        static bool signed(IMistType type)
        {
            return IsSigned(type) || Is(type, WellKnownTypes.Int64);
        }
    }

    private static bool FitsUInt64(IMistType type, Int128? constant)
    {
        return constant >= 0 && (Is(Underlying(type), WellKnownTypes.Int32) || Is(Underlying(type), WellKnownTypes.Int64));
    }

    private static IMistType? Builtin(
        BinaryOperatorKind op, IMistType left, IMistType right, Func<WellKnownType, IMistType> wellKnown, TypeInterner? interner)
    {
        var leftBase = Underlying(left);
        var rightBase = Underlying(right);
        if((EnumClosings.Declared(leftBase)?.Packing is not null || EnumClosings.Declared(rightBase)?.Packing is not null)
            && op is not (BinaryOperatorKind.Equal or BinaryOperatorKind.NotEqual or BinaryOperatorKind.Concatenate)
            && !Is(leftBase, WellKnownTypes.String) && !Is(rightBase, WellKnownTypes.String))
        {
            return null;
        }

        return op switch
        {
            BinaryOperatorKind.LogicalAnd or BinaryOperatorKind.LogicalOr
                => Is(leftBase, WellKnownTypes.Boolean) && Is(rightBase, WellKnownTypes.Boolean)
                    ? wellKnown(WellKnownTypes.Boolean)
                    : null,
            BinaryOperatorKind.Equal or BinaryOperatorKind.NotEqual
                => Promoted(leftBase, rightBase) is not null
                    || (Is(leftBase, WellKnownTypes.Boolean) && Is(rightBase, WellKnownTypes.Boolean))
                    || (Is(leftBase, WellKnownTypes.String) && Is(rightBase, WellKnownTypes.String))
                    || PackedStorage.Compares(leftBase, rightBase)
                    || SameEnum(left, right)
                    || SameForeignOrAnonymous(left, right)
                    ? wellKnown(WellKnownTypes.Boolean)
                    : null,
            BinaryOperatorKind.LessThan or BinaryOperatorKind.GreaterThan
                or BinaryOperatorKind.LessThanOrEqual or BinaryOperatorKind.GreaterThanOrEqual
                => Promoted(leftBase, rightBase) is not null || (SameEnum(left, right) && OrdersAsANumber(leftBase))
                    ? wellKnown(WellKnownTypes.Boolean)
                    : null,
            BinaryOperatorKind.Concatenate => wellKnown(WellKnownTypes.String),
            BinaryOperatorKind.Add when Is(leftBase, WellKnownTypes.String) || Is(rightBase, WellKnownTypes.String)
                => joins(leftBase) && joins(rightBase) ? wellKnown(WellKnownTypes.String) : null,
            _ => Promoted(leftBase, rightBase) is { } promoted ? wellKnown(promoted) : null,
        };

        bool joins(IMistType operand)
        {
            return !RefStructs.Is(operand) || (interner is not null && interner.Emitted.JoinsText(operand, interner));
        }
    }

    public static IMistType? UnaryResultType(UnaryOperatorKind op, IMistType operand)
    {
        return Unary(op, operand).Type;
    }

    /// <summary>
    /// A transformation promises only its selected return contract, never its operand's predicate.
    /// Standard shells also admit signed numeric negation and Boolean not without loaded declarations;
    /// unsigned and char negation remain refused rather than acquiring target-language promotions.
    /// </summary>
    public static OperatorChoice Unary(UnaryOperatorKind op, IMistType operand, TypeInterner? interner = null)
    {
        var underlying = Underlying(operand);
        if(op == UnaryOperatorKind.BitwiseNot)
        {
            return OperatorChoice.Typed(BitwiseOperators.Width(underlying) > 0 || EnumClosings.Declared(underlying) is { IsFlags: true } ? underlying : null);
        }

        if(underlying is ErrorType or UnknownType or UnionType)
        {
            return OperatorChoice.None;
        }

        if(IsIndeterminate(underlying))
        {
            return OperatorChoice.Typed(underlying);
        }

        var kind = op switch
        {
            UnaryOperatorKind.Negate => OperatorKind.Minus,
            UnaryOperatorKind.LogicalNot => OperatorKind.Exclamation,
            _ => (OperatorKind?)null,
        };

        if(kind is { } declared
            && OperatorSelection.Select(declared, [operand], constants: null, interner) is var (selected, tied)
            && (selected is not null || tied.Count > 0))
        {
            return new OperatorChoice(selected?.ReturnType, selected, tied);
        }

        return OperatorChoice.Typed(op switch
        {
            UnaryOperatorKind.Negate => IsNumeric(underlying) && !Array.Exists(Unnegatable, type => Is(underlying, type))
                ? underlying : null,
            UnaryOperatorKind.LogicalNot => Is(underlying, WellKnownTypes.Boolean) ? underlying : null,
            _ => operand,
        });
    }

    private static OperatorKind? DeclaredKind(BinaryOperatorKind op)
    {
        return op switch
        {
            BinaryOperatorKind.Add => OperatorKind.Plus,
            BinaryOperatorKind.Subtract => OperatorKind.Minus,
            BinaryOperatorKind.Multiply => OperatorKind.Star,
            BinaryOperatorKind.Divide => OperatorKind.Slash,
            BinaryOperatorKind.Modulo => OperatorKind.Modulo,
            BinaryOperatorKind.Equal => OperatorKind.EqualEqual,
            BinaryOperatorKind.NotEqual => OperatorKind.NotEqual,
            BinaryOperatorKind.LessThan => OperatorKind.LessThan,
            BinaryOperatorKind.GreaterThan => OperatorKind.GreaterThan,
            BinaryOperatorKind.LessThanOrEqual => OperatorKind.LessThanOrEqual,
            BinaryOperatorKind.GreaterThanOrEqual => OperatorKind.GreaterThanOrEqual,
            _ => null,
        };
    }

    internal static bool Accepts(IMistType parameter, IMistType argument)
    {
        return ConversionClassifier.Classify(argument, parameter) is ConversionKind.Identity or ConversionKind.Implicit or ConversionKind.Unclassified;
    }

    internal static IMistType Underlying(IMistType type)
    {
        return type switch
        {
            RefinedType refined => Underlying(refined.BaseType),
            TypeAlias { AliasedType: { } aliased } => Underlying(aliased),
            LiftedType lifted => Underlying(lifted.Type),
            UnknownValueType value => Underlying(value.Domain),
            CapturedValue captured => Underlying(captured.Domain),
            _ => type,
        };
    }

    private static bool SameForeignOrAnonymous(IMistType left, IMistType right)
    {
        var leftDefinition = Definition(Underlying(left));
        var rightDefinition = Definition(Underlying(right));

        if(leftDefinition is AnonymousType || rightDefinition is AnonymousType)
        {
            return ConversionRelation.IsIdentity(leftDefinition, rightDefinition);
        }

        if(leftDefinition.FullyQualifiedName != rightDefinition.FullyQualifiedName)
        {
            return false;
        }

        return leftDefinition is ConcreteType { IsIntrinsic: true } or ClassType { Assembly.Kind: MistAssemblyKind.Standard }
            or DeclaredType { Assembly.HasMistSource: false };
    }

    private static IMistType Definition(IMistType type)
    {
        return type is ConstructedType constructed ? constructed.Definition : type;
    }

    private static bool SameEnum(IMistType left, IMistType right)
    {
        var (leftEnum, rightEnum) = (Underlying(left), Underlying(right));

        return EnumClosings.Declared(leftEnum) is not null && EnumClosings.Declared(rightEnum) is not null
            && leftEnum.FullyQualifiedName == rightEnum.FullyQualifiedName;
    }

    /// <summary>
    /// No enum declares an ordering operator, so standard-library Requirement 6.4 refuses one except where the enum
    /// converts to a number the target compares by itself. The target looks for no operator on the underlying type.
    /// </summary>
    private static bool OrdersAsANumber(IMistType type)
    {
        return EnumClosings.Underlying(type) is not { } declared
            || (Underlying(declared) is var underlying
                && (IsIndeterminate(underlying) || IsNumeric(underlying) || underlying.FullyQualifiedName is "System.IntPtr" or "System.UIntPtr"));
    }

    private static bool IsIndeterminate(IMistType type, bool allowTypeParameter = true)
    {
        return type is ErrorType or NotProjectedType or MethodGroupType || (allowTypeParameter && type is TypeParameter);
    }

    private static readonly WellKnownType[] NumericPromotionOrder =
    [
        WellKnownTypes.Decimal, WellKnownTypes.Double, WellKnownTypes.Single,
        WellKnownTypes.UInt64, WellKnownTypes.Int64, WellKnownTypes.UInt32,
    ];

    private static readonly WellKnownType[] Unnegatable =
    [
        WellKnownTypes.Byte, WellKnownTypes.UInt16, WellKnownTypes.UInt32, WellKnownTypes.UInt64, WellKnownTypes.Char,
    ];

    private static readonly WellKnownType[] IntegralOperands =
    [
        WellKnownTypes.Int32, WellKnownTypes.Int16, WellKnownTypes.SByte, WellKnownTypes.Byte,
        WellKnownTypes.UInt16, WellKnownTypes.Char,
    ];

    private static WellKnownType? Promoted(IMistType left, IMistType right)
    {
        if(!IsNumeric(left) || !IsNumeric(right))
        {
            return null;
        }

        foreach(var candidate in NumericPromotionOrder)
        {
            if(Is(left, candidate) || Is(right, candidate))
            {
                var other = Is(left, candidate) ? right : left;

                return candidate == WellKnownTypes.UInt32 && IsSigned(other) ? WellKnownTypes.Int64 : candidate;
            }
        }

        return WellKnownTypes.Int32;
    }

    internal static bool IsNumeric(IMistType type)
    {
        return NumericPromotionOrder.Concat(IntegralOperands).Any(candidate => Is(type, candidate));
    }

    private static bool IsSigned(IMistType type)
    {
        return Is(type, WellKnownTypes.Int32) || Is(type, WellKnownTypes.Int16) || Is(type, WellKnownTypes.SByte);
    }

    private static bool Is(IMistType type, WellKnownType wellKnown)
    {
        return type.FullyQualifiedName == wellKnown.FullyQualifiedName;
    }
}