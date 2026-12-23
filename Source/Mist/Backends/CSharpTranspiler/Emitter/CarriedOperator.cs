using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

// Named target methods retain generic operator contracts that CLR operator declarations cannot express.
internal static class CarriedOperator
{
    public static bool Applies(BinaryExpression binary)
    {
        return Applies(binary.Operator);
    }

    public static bool Applies(UnaryExpression unary)
    {
        return Applies(unary.Operator);
    }

    public static bool Applies(CompoundAssignmentExpression compound)
    {
        return Applies(compound.Operator);
    }

    public static bool Applies(Operator? op)
    {
        return op is { Modifiers.IsIntrinsic: false }
            && (op.DeclaringType is ConcreteType { IsIntrinsic: true } || op.TypeParametersList.Count > 0 || OperatorMethods.Applies(op) || BorrowsAtLocation(op));
    }

    public static bool BorrowsAtLocation(Operator op)
    {
        return AsyncPromotion.Declaration(op).ParametersList.Any(LendingConvention.ByLocation);
    }

    public static string Name(Operator op)
    {
        var prefix = op.DeclaringType is ConcreteType { IsIntrinsic: true } ? op.DeclaringType.Name + "_" : "";
        var instance = UnionSpecialization.CurrentMethod();
        return prefix + (ReferenceEquals(instance?.Method, op) ? UnionSpecialization.Name(op, instance.Arguments) : op.Name);
    }

    public static string Call(BinaryExpression binary, DiagnosticBag diagnostics)
    {
        var op = binary.Operator!;
        return Call(op, binary.OperatorClosing, binary.ParameterTypes, Arguments(op, [binary.Left, binary.Right], binary.ParameterTypes, diagnostics));
    }

    public static string Call(UnaryExpression unary, DiagnosticBag diagnostics)
    {
        var op = unary.Operator!;
        return Call(op, unary.OperatorClosing, unary.ParameterTypes, Arguments(op, [unary.Operand], unary.ParameterTypes, diagnostics));
    }

    public static string Call(CompoundAssignmentExpression compound, string target, DiagnosticBag diagnostics)
    {
        var op = compound.Operator!;
        var parameters = AsyncPromotion.Declaration(op).ParametersList;
        var writer = new CSharpWriter();
        Expression[] arguments = parameters.Count == 1 ? [compound.Target] : [compound.Target, compound.Value];
        writer.Append(ArgumentKeywords.Prefix(parameters[0], op));
        BodyEmitter.EmitPreparedArgument(arguments, parameters[0], compound.ParameterTypes?.ElementAtOrDefault(0), target, writer, diagnostics, op);

        if(parameters.Count > 1)
        {
            writer.Append(", ");
            writer.Append(ArgumentKeywords.Prefix(parameters[1], op));
            BodyEmitter.EmitFilledArgument(arguments, 1, parameters[1],
                compound.ParameterTypes?.ElementAtOrDefault(1), writer, diagnostics, op);
        }

        return Call(op, compound.OperatorClosing, compound.ParameterTypes, writer.ToString());
    }

    private static string Arguments(Operator op, IReadOnlyList<Expression> operands, IReadOnlyList<IMistType>? types, DiagnosticBag diagnostics)
    {
        var writer = new CSharpWriter();
        BodyEmitter.EmitArguments(operands, op.ParametersList, types, writer, diagnostics, op);
        return writer.ToString();
    }

    private static string Call(Operator op, TypeSubstitution closing, IReadOnlyList<IMistType>? parameterTypes, string operands)
    {
        if(OperatorMethods.Applies(op))
        {
            return OperatorMethods.Call(op, OperatorMethods.Owner(op, converted: null, closing), [operands], diagnostics: null);
        }

        var arguments = op.TypeParametersList.Select(parameter => closing.Apply(parameter, null)).ToArray();
        arguments = arguments.Select(TypeNameEmitter.Closed).ToArray();

        var name = arguments.Length > 0 ? UnionSpecialization.Name(op, arguments) : op.Name;
        var declaring = op.DeclaringType!;
        if(declaring is ConcreteType { IsIntrinsic: true })
        {
            CarriedOperatorUses.Record(op, arguments);
        }

        var factories = OperatorMethods.FactoryArguments(op, OperatorMethods.Owner(op, converted: null, closing));
        operands = string.Join(", ", factories.Append(operands));
        var owner = declaring is ConcreteType { IsIntrinsic: true }
            ? $"{TypeNames.Of("MistIntrinsics")}." + declaring.Name + "_"
            : TypeNameEmitter.Emit(UnsafeReach.ClosedOwner(declaring, parameterTypes?.ToArray() ?? [])) + ".";
        return $"{owner}{name}({operands})";
    }

    public static void Emit(Operator op, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(AsyncOperatorEmitter.Emit(op, writer, diagnostics))
        {
            return;
        }

        using var reach = SlotReach.OfOperator(op);
        AttributeEmitter.EmitLines(op.DeclaredAttributesList, writer, diagnostics);
        writer.WriteLine($"public static {MethodEmitter.EmitSignature(op, diagnostics, Name(op))}");
        using(writer.Block())
        {
            if(op.Body is not null)
            {
                BodyEmitter.EmitMethodBody(op, op.Body, writer, diagnostics);
            }
        }
    }
}