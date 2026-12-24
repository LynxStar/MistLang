using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// The cast a .NET enum needs where Mist takes it for its number. A Mist enum is emitted as a struct that declares
/// the conversion; C# converts an enum of its own to a number only when told to. Arithmetic gets no cast: C# answers
/// <c>DayOfWeek.Monday + 1</c> with a <c>DayOfWeek</c>, and a cast operand would change what the program prints. Mist
/// types that sum as a number, so a comparison casts the number's side too, whose C# type may still be the enum.
/// </summary>
internal static class ClrEnumNumber
{
    public static bool Has(IMistType type)
    {
        return Underlying(type) is not null;
    }

    public static string? Cast(IMistType? from, IMistType? slot)
    {
        if(slot is null || Underlying(from) is not { } underlying)
        {
            return null;
        }

        var number = BodyEmitter.Unaliased(TypeNameEmitter.Closed(slot));
        return ConversionRelation.IsIdentity(underlying, number)
            || ConversionRelation.WidensNumerically(underlying.FullyQualifiedName, number.FullyQualifiedName)
                ? TypeNameEmitter.Emit(number)
                : null;
    }

    public static bool ComparesNumber(BinaryExpression binary)
    {
        return Compares(binary.OperatorKind) && (Has(binary.Left.Type) || Has(binary.Right.Type))
            && !ConversionRelation.IsIdentity(Plain(binary.Left.Type), Plain(binary.Right.Type));
    }

    public static string Compared(IMistType operand)
    {
        return TypeNameEmitter.Emit(Underlying(operand) ?? Plain(operand));
    }

    public static Expression ComparedVariant(ComparisonPattern comparison)
    {
        var (variant, number) = (comparison.Bound, Plain(Present(comparison.NarrowedType)));
        return Cast(variant.Type, number) is null ? variant : new CastExpression(variant.Node, variant, number, [], number);
    }

    public static string? ComparedConstant(ComparisonPattern comparison)
    {
        var compared = Present(comparison.NarrowedType);
        return Underlying(compared) is not null && IntegralConstant.IsIntegral(comparison.Bound.Type) ? TypeNameEmitter.Emit(Plain(compared)) : null;
    }

    private static IMistType Present(IMistType type)
    {
        return OptionalUnion.InnerType(Plain(type)) ?? type;
    }

    private static bool Compares(BinaryOperatorKind op)
    {
        return op is BinaryOperatorKind.Equal or BinaryOperatorKind.NotEqual
            or BinaryOperatorKind.LessThan or BinaryOperatorKind.LessThanOrEqual
            or BinaryOperatorKind.GreaterThan or BinaryOperatorKind.GreaterThanOrEqual;
    }

    private static IMistType? Underlying(IMistType? type)
    {
        return type is not null && Plain(type) is EnumType { Assembly.Kind: MistAssemblyKind.Ambient } declared ? declared.UnderlyingType : null;
    }

    private static IMistType Plain(IMistType type)
    {
        return BodyEmitter.Unaliased(TypeNameEmitter.Closed(type));
    }
}