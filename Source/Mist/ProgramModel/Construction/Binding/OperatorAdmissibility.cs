using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;

namespace Mist.ProgramModel.Construction.Binding;

/// <summary>
/// The compiler's entry to <see cref="OperatorAdmission"/>, which decides. Nothing here chooses an operator or a type.
/// </summary>
internal static class OperatorAdmissibility
{
    private static readonly OperatorAdmission Admission = new(new OperandTypeFacts());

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
        return Choice(Admission.Binary(op, left, right, constants, new BinaryOperators(wellKnown, constants, interner)));
    }

    public static IReadOnlyList<Int128?> ConstantsOf(Expression left, Expression right)
    {
        return Admission.Constants(new ConstantOperand(left), new ConstantOperand(right));
    }

    public static IMistType? UnaryResultType(UnaryOperatorKind op, IMistType operand)
    {
        return Unary(op, operand).Type;
    }

    public static OperatorChoice Unary(UnaryOperatorKind op, IMistType operand, TypeInterner? interner = null)
    {
        return Choice(Admission.Unary(op, operand, new DeclaredOperators(null, interner)));
    }

    internal static bool Accepts(IMistType parameter, IMistType argument)
    {
        return ConversionClassifier.Classify(argument, parameter) is ConversionKind.Identity or ConversionKind.Implicit or ConversionKind.Unclassified;
    }

    internal static IMistType Underlying(IMistType type)
    {
        return Admission.Underlying(type);
    }

    internal static bool IsNumeric(IMistType type)
    {
        return NumericOperands.IsNumeric(type);
    }

    private static OperatorChoice Choice(AdmittedOperator admitted)
    {
        return admitted.Declared is { } declared
            ? new OperatorChoice(admitted.Result, (ClosedOperator?)declared.Winner, (IReadOnlyList<ClosedOperator>)declared.Tied)
            : OperatorChoice.Typed(admitted.Result);
    }
}