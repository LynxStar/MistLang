using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;

namespace Mist.ProgramModel.Construction.Binding;

internal enum OperandForm
{
    Ordinary,
    Failed,
    Unplaced,
    Unknown,
    Anonymous
}

internal interface IOperandTypeFacts
{
    OperandForm FormOf(IMistType operand);
    IMistType? Carried(IMistType operand);
    IEnumType? DeclaredEnum(IMistType operand);
    bool IsPackedEnum(IEnumType declared);
    IMistType? EnumUnderlying(IMistType operand);
    bool Same(IMistType left, IMistType right);
    bool IsIdentity(IMistType left, IMistType right);
    bool IsPacked(IMistType operand);
    bool IsRefStruct(IMistType operand);
}

internal interface IDeclaredOperators
{
    OperatorOutcome Select(OperatorKind kind, IReadOnlyList<IMistType> operands);
    IMistType ReturnType(IOperatorCandidate chosen);
}

internal interface IBinaryOperators : IDeclaredOperators
{
    IMistType Known(string name);
    bool JoinsText(IMistType operand);
}

internal interface IConstantOperand
{
    IMistType Type { get; }
    IConstantOperand? IdentityOperand { get; }
    IReadOnlyList<IConstantOperand>? Arms { get; }
    Int128? Written();
    Int128? Evaluate();
    bool AwaitsMember();
}

internal readonly struct AdmittedOperator(IMistType? result, OperatorOutcome? declared)
{
    public IMistType? Result { get; } = result;

    public OperatorOutcome? Declared { get; } = declared;
}

internal sealed class OperatorAdmission(IOperandTypeFacts facts)
{
    public IMistType Underlying(IMistType operand)
    {
        if(operand is IRefinedType refined)
        {
            return Underlying(refined.BaseType);
        }

        if(operand is ITypeAlias named && named.AliasedType is IMistType aliased)
        {
            return Underlying(aliased);
        }

        if(facts.Carried(operand) is IMistType carried)
        {
            return Underlying(carried);
        }

        return operand;
    }

    public AdmittedOperator Unary(UnaryOperatorKind op, IMistType operand, IDeclaredOperators operators)
    {
        var underlying = Underlying(operand);
        if(op == UnaryOperatorKind.BitwiseNot)
        {
            return Typed(When(NumericOperands.Width(underlying) > 0 || IsFlags(underlying), underlying));
        }

        var form = facts.FormOf(underlying);
        if(form == OperandForm.Failed || form == OperandForm.Unknown || underlying is IUnionType)
        {
            return Typed(null);
        }

        if(form == OperandForm.Unplaced || underlying is ITypeParameter)
        {
            return Typed(underlying);
        }

        if(OperatorForms.DeclaredUnary(op) is OperatorKind kind)
        {
            var outcome = operators.Select(kind, [operand]);
            if(IsFound(outcome))
            {
                return Chosen(outcome, operators);
            }

            if(op == UnaryOperatorKind.Negate)
            {
                return Typed(When(NumericOperands.IsNumeric(underlying) && !NumericOperands.IsUnsigned(underlying), underlying));
            }

            return Typed(When(NumericOperands.Is(underlying, "Standard.Boolean"), underlying));
        }

        return Typed(operand);
    }

    public AdmittedOperator Binary(
        BinaryOperatorKind op, IMistType left, IMistType right, IReadOnlyList<Int128?>? constants, IBinaryOperators operators)
    {
        var first = Underlying(left);
        var second = Underlying(right);
        if(OperatorForms.IsBitwise(op))
        {
            return Typed(Bitwise(op, first, second, constants, operators));
        }

        var equality = OperatorForms.IsEquality(op);
        if((IsPackedEnum(first) || IsPackedEnum(second))
            && !(equality && facts.Same(first, second))
            && !((op == BinaryOperatorKind.Add || op == BinaryOperatorKind.Concatenate) && HasText(first, second)))
        {
            return Typed(null);
        }

        if(IsUnresolved(left) || IsUnresolved(right))
        {
            return Typed(left);
        }

        var open = !equality && (left is ITypeParameter || right is ITypeParameter);
        if(AdmitsNothing(left) || AdmitsNothing(right))
        {
            return Typed(When(open, left));
        }

        if(OperatorForms.Declared(op) is OperatorKind kind)
        {
            var outcome = operators.Select(kind, [left, right]);
            if(IsFound(outcome) && !(open && HasIntrinsic(outcome)))
            {
                if(equality && outcome.Winner is IOperatorCandidate selected
                    && (facts.IsPacked(left) || facts.IsPacked(right))
                    && (!facts.Same(left, selected.ParameterTypes[0]) || !facts.Same(right, selected.ParameterTypes[1])))
                {
                    return Typed(Truth(ComparesStorage(left, right), operators));
                }

                return Chosen(outcome, operators);
            }
        }

        if(open)
        {
            if(op == BinaryOperatorKind.Add && NumericOperands.Is(second, "Standard.String"))
            {
                return Typed(operators.Known("Standard.String"));
            }

            return Typed(left);
        }

        if(PairsWithSigned(first, second) && !FitsUInt64(first, At(constants, 0)) && !FitsUInt64(second, At(constants, 1))
            && op != BinaryOperatorKind.Concatenate && !OperatorForms.IsLogical(op))
        {
            return Typed(null);
        }

        return Typed(Builtin(op, first, second, operators));
    }

    private IMistType? Bitwise(
        BinaryOperatorKind op, IMistType first, IMistType second, IReadOnlyList<Int128?>? constants, IBinaryOperators operators)
    {
        var shift = OperatorForms.IsShift(op);
        if(!shift && IsFlags(first))
        {
            return When(facts.Same(first, second), first);
        }

        if(NumericOperands.Width(first) == 0 || NumericOperands.Width(second) == 0)
        {
            return null;
        }

        if(shift || (first.FullyQualifiedName == second.FullyQualifiedName && !NumericOperands.Is(first, "Standard.Char")))
        {
            return first;
        }

        if(PairsWithSigned(first, second))
        {
            return operators.Known("Standard.UInt64");
        }

        return Binary(BinaryOperatorKind.Add, first, second, constants, operators).Result;
    }

    private IMistType? Builtin(BinaryOperatorKind op, IMistType first, IMistType second, IBinaryOperators operators)
    {
        if(OperatorForms.IsLogical(op))
        {
            return Truth(AreBoth(first, second, "Standard.Boolean"), operators);
        }

        if(OperatorForms.IsEquality(op))
        {
            return Truth(
                NumericOperands.Promoted(first, second) is string || AreBoth(first, second, "Standard.Boolean")
                    || AreBoth(first, second, "Standard.String") || ComparesStorage(first, second)
                    || SameEnum(first, second) || SameForeignOrAnonymous(first, second),
                operators);
        }

        if(OperatorForms.IsOrdering(op))
        {
            return Truth(
                NumericOperands.Promoted(first, second) is string || (SameEnum(first, second) && OrdersAsANumber(first)),
                operators);
        }

        if(op == BinaryOperatorKind.Concatenate)
        {
            return operators.Known("Standard.String");
        }

        if(op == BinaryOperatorKind.Add && HasText(first, second))
        {
            if(Joins(first, operators) && Joins(second, operators))
            {
                return operators.Known("Standard.String");
            }

            return null;
        }

        if(NumericOperands.Promoted(first, second) is string promoted)
        {
            return operators.Known(promoted);
        }

        return null;
    }

    public IReadOnlyList<Int128?> Constants(IConstantOperand left, IConstantOperand right)
    {
        var pairs = PairsWithSigned(Underlying(left.Type), Underlying(right.Type));
        return [ConstantOf(left, pairs), ConstantOf(right, pairs)];
    }

    private Int128? ConstantOf(IConstantOperand operand, bool pairs)
    {
        if(!pairs || NumericOperands.Is(Underlying(operand.Type), "Standard.UInt64"))
        {
            return operand.Written();
        }

        return SignedConstant(operand);
    }

    private Int128? SignedConstant(IConstantOperand operand)
    {
        if(operand.IdentityOperand is IConstantOperand same)
        {
            return SignedConstant(same);
        }

        if(operand.Arms is IReadOnlyList<IConstantOperand> arms)
        {
            foreach(var arm in arms)
            {
                if(!ConvertsToUInt64(arm))
                {
                    return null;
                }
            }

            return Int128.Zero;
        }

        if(operand.Evaluate() is Int128 value)
        {
            return value;
        }

        if(operand.AwaitsMember())
        {
            return Int128.Zero;
        }

        return null;
    }

    private bool ConvertsToUInt64(IConstantOperand arm)
    {
        var underlying = Underlying(arm.Type);
        return NumericOperands.IsUnsigned(underlying) || FitsUInt64(underlying, ConstantOf(arm, true));
    }

    private static bool PairsWithSigned(IMistType first, IMistType second)
    {
        return (NumericOperands.Is(first, "Standard.UInt64") && IsSignedOrWide(second))
            || (NumericOperands.Is(second, "Standard.UInt64") && IsSignedOrWide(first));
    }

    private static bool IsSignedOrWide(IMistType operand)
    {
        return NumericOperands.IsSigned(operand) || NumericOperands.Is(operand, "Standard.Int64");
    }

    private static bool FitsUInt64(IMistType operand, Int128? constant)
    {
        return constant is Int128 value && value >= Int128.Zero
            && (NumericOperands.Is(operand, "Standard.Int32") || NumericOperands.Is(operand, "Standard.Int64"));
    }

    private static Int128? At(IReadOnlyList<Int128?>? constants, int index)
    {
        if(constants is IReadOnlyList<Int128?> known)
        {
            return known[index];
        }

        return null;
    }

    private bool IsFlags(IMistType operand)
    {
        return facts.DeclaredEnum(operand) is IEnumType declared && declared.IsFlags;
    }

    private bool IsPackedEnum(IMistType operand)
    {
        return facts.DeclaredEnum(operand) is IEnumType declared && facts.IsPackedEnum(declared);
    }

    private bool IsUnresolved(IMistType operand)
    {
        var form = facts.FormOf(operand);
        return form == OperandForm.Failed || form == OperandForm.Unplaced;
    }

    private bool AdmitsNothing(IMistType operand)
    {
        return operand is IUnionType || facts.FormOf(operand) == OperandForm.Unknown;
    }

    private bool ComparesStorage(IMistType left, IMistType right)
    {
        return facts.IsPacked(left) && facts.Same(left, right);
    }

    private bool Joins(IMistType operand, IBinaryOperators operators)
    {
        return !facts.IsRefStruct(operand) || operators.JoinsText(operand);
    }

    private bool SameEnum(IMistType first, IMistType second)
    {
        return facts.DeclaredEnum(first) is IEnumType && facts.DeclaredEnum(second) is IEnumType
            && first.FullyQualifiedName == second.FullyQualifiedName;
    }

    private bool OrdersAsANumber(IMistType operand)
    {
        if(facts.EnumUnderlying(operand) is IMistType declared)
        {
            var underlying = Underlying(declared);
            return IsUnresolved(underlying) || underlying is ITypeParameter || NumericOperands.IsNumeric(underlying)
                || NumericOperands.Is(underlying, "System.IntPtr") || NumericOperands.Is(underlying, "System.UIntPtr");
        }

        return true;
    }

    private bool SameForeignOrAnonymous(IMistType first, IMistType second)
    {
        var left = Definition(first);
        var right = Definition(second);
        if(facts.FormOf(left) == OperandForm.Anonymous || facts.FormOf(right) == OperandForm.Anonymous)
        {
            return facts.IsIdentity(left, right);
        }

        if(left.FullyQualifiedName != right.FullyQualifiedName)
        {
            return false;
        }

        if(left is IConcreteType concrete && concrete.Modifiers.IsIntrinsic)
        {
            return true;
        }

        if(left is IClassType && left.Assembly.Kind == MistAssemblyKind.Standard)
        {
            return true;
        }

        return (left is IMemberType || left is IEnumType || left is ITypeAlias || left is INewtype) && !left.Assembly.HasMistSource;
    }

    private static IMistType Definition(IMistType operand)
    {
        if(operand is IConstructedType constructed)
        {
            return constructed.Definition;
        }

        return operand;
    }

    private static bool AreBoth(IMistType first, IMistType second, string name)
    {
        return NumericOperands.Is(first, name) && NumericOperands.Is(second, name);
    }

    private static bool HasText(IMistType first, IMistType second)
    {
        return NumericOperands.Is(first, "Standard.String") || NumericOperands.Is(second, "Standard.String");
    }

    private static bool IsFound(OperatorOutcome outcome)
    {
        return outcome.Winner is IOperatorCandidate || outcome.Tied.Count > 0;
    }

    private static bool HasIntrinsic(OperatorOutcome outcome)
    {
        foreach(var candidate in outcome.Tied)
        {
            if(candidate.Declared.Modifiers.IsIntrinsic)
            {
                return true;
            }
        }

        return outcome.Winner is IOperatorCandidate selected && selected.Declared.Modifiers.IsIntrinsic;
    }

    private static AdmittedOperator Chosen(OperatorOutcome outcome, IDeclaredOperators operators)
    {
        if(outcome.Winner is IOperatorCandidate selected)
        {
            return new AdmittedOperator(operators.ReturnType(selected), outcome);
        }

        return new AdmittedOperator(null, outcome);
    }

    private static AdmittedOperator Typed(IMistType? result)
    {
        return new AdmittedOperator(result, null);
    }

    private static IMistType? When(bool admitted, IMistType result)
    {
        if(admitted)
        {
            return result;
        }

        return null;
    }

    private static IMistType? Truth(bool admitted, IBinaryOperators operators)
    {
        if(admitted)
        {
            return operators.Known("Standard.Boolean");
        }

        return null;
    }
}