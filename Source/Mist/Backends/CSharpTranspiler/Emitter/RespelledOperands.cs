using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

/// <summary>
/// The conversion an operand of a declared operator is written with. C# looks for an operator in the type of each
/// operand, and it counts one declaration reached through two spellings of one construction, which differ only in
/// tuple element names, as two candidates that tie. Mist holds the two spellings to be one type
/// (assembly-type-provider Requirement 7.7), so one operand takes the other's spelling. The spellings compared are the
/// operands' own: a parameter that names its elements itself ties nothing, and converting to it would part two
/// operands that agree. The right operand is the one converted, since the operator is selected through the left,
/// unless its parameter needs the type it was derived into.
/// </summary>
internal static class RespelledOperands
{
    public static string? Conversion(IReadOnlyList<Expression> operands, int position, Operator declared, IReadOnlyList<IMistType>? closed)
    {
        var parameters = closed ?? [.. declared.ParametersList.Select(parameter => parameter.Type)];

        return Respelled(operands, declared, parameters) is var (converted, spelling) && converted == position
            ? TypeNameEmitter.Emit(spelling)
            : Pinned(operands[position], position, declared, parameters);
    }

    public static string? Target(CompoundAssignmentExpression compound)
    {
        return compound is { Operator: { Modifiers.IsIntrinsic: false, DeclaringType: ClassType } declared, ParameterTypes: { } parameters }
            && Respelled([compound.Target, compound.Value], declared, parameters) is (0, var spelling)
            ? TypeNameEmitter.Emit(spelling)
            : null;
    }

    public static string? Result(BinaryExpression binary)
    {
        if(binary is not { Operator: { Modifiers.IsIntrinsic: false } declared, ParameterTypes: { } parameters }
            || Respelled([binary.Left, binary.Right], declared, parameters) is not (0, var spelling))
        {
            return null;
        }

        var held = TypeNameEmitter.Emit(binary.Type);
        return TypeNameEmitter.Emit(TypeSubstitution.ForReceiver(spelling).Apply(declared.ReturnType, interner: null)) == held ? null : held;
    }

    private static (int Converted, ConstructedType Spelling)? Respelled(
        IReadOnlyList<Expression> operands, Operator declared, IReadOnlyList<IMistType> parameters)
    {
        if(operands.Count != 2 || parameters.Count != 2)
        {
            return null;
        }

        var (first, second) = (Written(operands[0], 0, declared, parameters), Written(operands[1], 1, declared, parameters));
        if(Reached(first, declared) is not { } left || Reached(second, declared) is not { } right
            || !ConversionRelation.IsIdentity(left, right) || TypeNameEmitter.Emit(left) == TypeNameEmitter.Emit(right))
        {
            return null;
        }

        return ConversionRelation.IsIdentity(Present(second), right) || ConversionRelation.IsIdentity(Present(parameters[1]), right)
            ? (1, left)
            : (0, right);
    }

    private static string? Pinned(Expression operand, int position, Operator declared, IReadOnlyList<IMistType> parameters)
    {
        return position >= declared.ParametersList.Count
            ? null
            : OverloadPinning.CastFor(operand, declared.ParametersList[position], parameters[position], declared)
                ?? InheritedStructOperands.Conversion(operand, parameters[position])
                ?? ClrEnumNumber.Cast(operand.Type, parameters[position]);
    }

    private static IMistType Written(Expression operand, int position, Operator declared, IReadOnlyList<IMistType> parameters)
    {
        return Pinned(operand, position, declared, parameters) is null ? operand.Type : parameters[position];
    }

    private static ConstructedType? Reached(IMistType operand, Operator declared)
    {
        for(var type = Present(operand); type is not null; type = Bases(type).FirstOrDefault(IsConcrete))
        {
            if(type is ConstructedType constructed && ReferenceEquals(constructed.Definition, declared.DeclaringType))
            {
                return constructed;
            }
        }

        return null;
    }

    private static IEnumerable<IMistType> Bases(IMistType type)
    {
        return type is TypeParameter parameter
            ? parameter.ConstraintsList.OfType<TypeConstraint>().Select(constraint => Present(constraint.ConstraintType))
            : ConversionRelation.Bases(type);
    }

    private static bool IsConcrete(IMistType type)
    {
        return type is ConcreteType or TypeParameter or ConstructedType { Definition: ConcreteType };
    }

    private static IMistType Present(IMistType type)
    {
        var written = BodyEmitter.Unaliased(TypeNameEmitter.Closed(type));

        return OptionalUnion.InnerType(written) is { } inner ? BodyEmitter.Unaliased(inner) : written;
    }
}