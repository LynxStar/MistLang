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

    private static bool Applies(Operator? op)
    {
        return op is { Modifiers.IsIntrinsic: false }
            && (op.DeclaringType is ConcreteType { IsIntrinsic: true } || op.TypeParametersList.Count > 0 || OperatorMethods.Applies(op) || BorrowsAtLocation(op));
    }

    public static bool BorrowsAtLocation(Operator op)
    {
        return op.ParametersList.Any(LendingConvention.ByLocation);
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
        return Call(op, binary.OperatorClosing, binary.ParameterTypes,
            [Argument(op.ParametersList[0], binary.Left, diagnostics), Argument(op.ParametersList[1], binary.Right, diagnostics)]);
    }

    public static string Call(UnaryExpression unary, DiagnosticBag diagnostics)
    {
        var op = unary.Operator!;
        return Call(op, unary.OperatorClosing, unary.ParameterTypes, [Argument(op.ParametersList[0], unary.Operand, diagnostics)]);
    }

    public static string Call(CompoundAssignmentExpression compound, string target, DiagnosticBag diagnostics)
    {
        var op = compound.Operator!;
        var first = LendingConvention.ByLocation(op.ParametersList[0])
            ? $"ref {target}" : target;
        return Call(op, compound.OperatorClosing, compound.ParameterTypes, [first, Argument(op.ParametersList[1], compound.Value, diagnostics)]);
    }

    private static string Argument(Parameter parameter, Expression operand, DiagnosticBag diagnostics)
    {
        if(!LendingConvention.ByLocation(parameter))
        {
            return BodyEmitter.Render(operand, diagnostics);
        }

        var writer = new CSharpWriter();
        writer.Append(ArgumentKeywords.For(parameter));
        BodyEmitter.EmitLocation(operand, writer, diagnostics);
        return writer.ToString();
    }

    private static string Call(Operator op, TypeSubstitution closing, IReadOnlyList<IMistType>? parameterTypes, IReadOnlyList<string> operands)
    {
        if(OperatorMethods.Applies(op))
        {
            return OperatorMethods.Call(op, OperatorMethods.Owner(op, converted: null, closing), operands, diagnostics: null);
        }

        var arguments = op.TypeParametersList.Select(parameter => closing.Apply(parameter, null)).ToArray();
        arguments = arguments.Select(TypeNameEmitter.Closed).ToArray();

        var name = arguments.Length > 0 ? UnionSpecialization.Name(op, arguments) : op.Name;
        var declaring = op.DeclaringType!;
        if(declaring is ConcreteType { IsIntrinsic: true })
        {
            CarriedOperatorUses.Record(op, arguments);
        }

        var owner = declaring is ConcreteType { IsIntrinsic: true }
            ? $"{TypeNames.Of("MistIntrinsics")}." + declaring.Name + "_"
            : TypeNameEmitter.Emit(UnsafeReach.ClosedOwner(declaring, parameterTypes?.ToArray() ?? [])) + ".";
        return $"{owner}{name}({string.Join(", ", operands)})";
    }

    public static void Emit(Operator op, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(AsyncOperatorEmitter.Emit(op, writer, diagnostics))
        {
            return;
        }

        using var reach = SlotReach.OfOperator(op);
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