using Mist.ProgramAnalysis;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Binding;

/// <summary>
/// One home for the binder, which types the expression by it, and the operator rule, which reports by
/// it, so the two cannot disagree about what the language allows. An intrinsic or projected type takes
/// equality against itself because its equality is the CLR's to define and Roslyn's to judge, where a
/// Mist class has none unless it declares one. An indeterminate operand defers the decision, except
/// that equality on a type parameter requires an applicable operator. Unknown admits NOTHING, which
/// is the unknown-type spec's rule, and a union admits nothing either, its constituents being what an
/// operator would have to agree on.
/// </summary>
internal static class OperatorAdmissibility
{
    public static IMistType? ResultType(
        BinaryOperatorKind op, IMistType left, IMistType right, Func<WellKnownType, IMistType> wellKnown, TypeInterner? interner = null)
    {
        return Binary(op, left, right, wellKnown, constants: null, interner).Type;
    }

    public static OperatorChoice Binary(
        BinaryOperatorKind op, IMistType left, IMistType right, Func<WellKnownType, IMistType> wellKnown,
        IReadOnlyList<Int128?>? constants = null, TypeInterner? interner = null)
    {
        var equality = op is BinaryOperatorKind.Equal or BinaryOperatorKind.NotEqual;
        if(IsIndeterminate(left, allowTypeParameter: !equality) || IsIndeterminate(right, allowTypeParameter: !equality))
        {
            return OperatorChoice.Typed(left);
        }

        if(left is UnknownType || right is UnknownType || left is UnionType || right is UnionType)
        {
            return OperatorChoice.None;
        }

        if(DeclaredKind(op) is { } kind
            && OperatorSelection.Select(kind, [left, right], constants, interner) is var (selected, tied)
            && (selected is not null || tied.Count > 0))
        {
            return new OperatorChoice(selected?.ReturnType, selected, tied);
        }

        return OperatorChoice.Typed(Builtin(op, left, right, wellKnown, interner));
    }

    private static IMistType? Builtin(
        BinaryOperatorKind op, IMistType left, IMistType right, Func<WellKnownType, IMistType> wellKnown, TypeInterner? interner)
    {
        var leftBase = Underlying(left);
        var rightBase = Underlying(right);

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
                    || SameEnum(left, right)
                    || SameForeignOrAnonymous(left, right)
                    ? wellKnown(WellKnownTypes.Boolean)
                    : null,
            BinaryOperatorKind.LessThan or BinaryOperatorKind.GreaterThan
                or BinaryOperatorKind.LessThanOrEqual or BinaryOperatorKind.GreaterThanOrEqual
                => Promoted(leftBase, rightBase) is not null || (SameEnum(left, right) && OrdersAsANumber((EnumType)leftBase))
                    ? wellKnown(WellKnownTypes.Boolean)
                    : null,
            BinaryOperatorKind.Concatenate => wellKnown(WellKnownTypes.String),
            BinaryOperatorKind.Add when Is(leftBase, WellKnownTypes.String) || Is(rightBase, WellKnownTypes.String)
                => HasText(leftBase, interner) && HasText(rightBase, interner) ? wellKnown(WellKnownTypes.String) : null,
            _ => Promoted(leftBase, rightBase) is { } promoted ? wellKnown(promoted) : null,
        };
    }

    /// <summary>
    /// Any operand joined to a string has text but a ref struct, which cannot be boxed to be asked for it. C# reads
    /// one only through an implicit conversion the ref struct declares itself, never an inherited one. It takes the
    /// conversion to a string whatever else is declared, and otherwise the one whose target every other target
    /// converts to; closing a generic ref struct can declare either twice, which leaves C# none to take.
    /// </summary>
    private static bool HasText(IMistType operand, TypeInterner? interner)
    {
        if(!RefStructs.Is(operand))
        {
            return true;
        }

        var targets = ConversionRelation.DeclaredOn(operand)
            .Where(function => function.Operator.IsImplicit && ConversionRelation.IsIdentity(function.Parameter, operand) && !RefStructs.Is(function.Result))
            .Select(function => EmittedType.Stored(function.Result, interner))
            .ToList();
        var strings = targets.Count(target => Is(target, WellKnownTypes.String));

        return strings > 0
            ? strings == 1
            : targets.Count(target => targets.TrueForAll(other => ReferenceEquals(other, target) || StandardConversion.Exists(other, target, interner))) == 1;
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
        return parameter is TypeParameter
            || ConversionClassifier.Classify(argument, parameter) is ConversionKind.Identity or ConversionKind.Implicit or ConversionKind.Unclassified;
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

        return leftDefinition is ConcreteType { IsIntrinsic: true } or DeclaredType { Assembly.HasMistSource: false };
    }

    private static IMistType Definition(IMistType type)
    {
        return type is ConstructedType constructed ? constructed.Definition : type;
    }

    private static bool SameEnum(IMistType left, IMistType right)
    {
        return Underlying(left) is EnumType leftEnum && Underlying(right) is EnumType rightEnum
            && leftEnum.FullyQualifiedName == rightEnum.FullyQualifiedName;
    }

    /// <summary>
    /// No enum declares an ordering operator, so standard-library Requirement 6.4 refuses one except where the enum
    /// converts to a number the target compares by itself. The target looks for no operator on the underlying type.
    /// </summary>
    private static bool OrdersAsANumber(EnumType type)
    {
        return type.UnderlyingType is not { } declared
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