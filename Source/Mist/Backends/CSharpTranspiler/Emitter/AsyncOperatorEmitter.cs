using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static class AsyncOperatorEmitter
{
    public static bool Emit(Method operation, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(!AsyncOperators.Applies(operation))
        {
            return false;
        }

        if(Unsupported(operation) is { } position)
        {
            AsyncMemberPosition.Refuse(operation.DeclarationNode ?? operation.Body!.Node, position, diagnostics);
            return true;
        }

        if(operation is CastOperator { ClonesThrough: not null } conversion)
        {
            CloneConversionEmitter.Emit(conversion, writer, diagnostics);
            return true;
        }

        AttributeEmitter.EmitLines(operation.DeclaredAttributesList, writer, diagnostics);
        var modifiers = MemberModifierEmitter.Emit(operation.Modifiers, false);
        writer.WriteLine($"{modifiers}async {MethodEmitter.EmitSignature(operation, diagnostics, AsyncOperators.Name(operation))}");
        using(writer.Block())
        {
            if(operation.Body is { } body)
            {
                BodyEmitter.EmitMethodBody(operation, body, writer, diagnostics);
            }
        }

        return true;
    }

    private static string? Unsupported(Method operation)
    {
        if(operation.DeclaringType?.Assembly.IsLibrary == true && operation.Modifiers.Accessibility == Accessibility.Public)
        {
            return "an externally callable library operator or conversion";
        }

        if(operation.DeclaringType is { } declaring && AbstractInheritance.Reached(SlotLift.Reached(declaring), interner: null)
            .Any(slot => slot.Definition.UnprojectedMemberNames.Contains(NativeName(operation))))
        {
            return "a native operator contract";
        }

        if(operation is Operator op)
        {
            if(op.Kind is OperatorKind.LogicalAnd or OperatorKind.LogicalOr)
            {
                return "a short-circuit operator declaration";
            }

            if(AsyncOperators.LeavesUnpaired(op))
            {
                return "a comparison paired with a synchronous C# operator";
            }
        }

        if(operation.Modifiers.IsRef || operation.ParametersList.Exists(parameter => LendingConvention.RequiresOriginal(parameter)
            || RefStructs.Is(parameter.Type)) || RefStructs.Is(operation.ReturnType))
        {
            return "an operator with by-reference or stack-bound storage";
        }

        if(operation.TypeParametersList.Count > 0 || operation.ContextBindingsList.Count > 0 || (operation.DeclaringType is ConcreteType owner
            && (DefaultWitnesses.Stored(owner).Count > 0 || ConstructorWitnesses.Stored(owner).Count > 0)))
        {
            return "a specialized operator signature";
        }

        return null;
    }

    private static string NativeName(Method operation)
    {
        return operation switch
        {
            CastOperator cast => cast.IsImplicit ? "op_Implicit" : "op_Explicit",
            Operator { IsUnary: true, Kind: OperatorKind.Minus } => "op_UnaryNegation",
            Operator { IsUnary: true, Kind: OperatorKind.Plus } => "op_UnaryPlus",
            _ => operation.Name,
        };
    }

    public static bool EmitUse(Expression expression, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(AsyncOperators.Called(expression) is not { } operation || !AsyncOperators.Applies(operation))
        {
            return false;
        }

        if(expression is CompoundAssignmentExpression or CastExpression { IsConditional: true })
        {
            AsyncMemberPosition.Refuse(expression.Node, "a compound update or lifted conversion", diagnostics);
            writer.Append("default!");
            return true;
        }

        var (arguments, parameters) = Operands(expression);
        var owner = UnsafeReach.ClosedOwner(operation.DeclaringType!, [.. parameters ?? [], expression.Type]);
        var call = new CSharpWriter();
        call.Append($"(await {TypeNameEmitter.EmitNamed(owner)}.{AsyncOperators.Name(operation)}(");
        BodyEmitter.EmitArguments(arguments, operation.ParametersList, parameters, call, diagnostics, operation);
        call.Append("))");
        var result = call.ToString();
        writer.Append(expression is ImplicitConversionExpression conversion ? CastLowering.Widen(conversion, result) : result);
        return true;
    }

    internal static (IReadOnlyList<Expression> Arguments, IReadOnlyList<IMistType>? Parameters) Operands(Expression expression)
    {
        return expression switch
        {
            BinaryExpression binary => ([binary.Left, binary.Right], binary.ParameterTypes),
            UnaryExpression unary => ([unary.Operand], unary.ParameterTypes),
            CastExpression cast => ([cast.Operand], [cast.ParameterType ?? cast.Operand.Type]),
            ImplicitConversionExpression conversion => ([conversion.Operand], [conversion.ParameterType ?? conversion.Operand.Type]),
            _ => throw new InvalidOperationException("Missing operands of an async operator."),
        };
    }
}