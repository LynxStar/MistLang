using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Model.Members;

namespace Mist.Backends.CSharpTranspiler.Emitter;

/// <summary>
/// The signature is built from <see cref="Operator.Symbol"/> rather than from the member's name, which
/// is the CLR spelling (<c>op_Addition</c>) and not a C# identifier.
/// </summary>
internal static class OperatorEmitter
{
    public static void Emit(Operator op, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(AsyncOperatorEmitter.Emit(op, writer, diagnostics))
        {
            return;
        }

        if(IntrinsicCloneEmitter.Forwards(op.Modifiers, op.DeclaringType))
        {
            IntrinsicCloneEmitter.EmitOperator(op, writer, diagnostics);
            return;
        }

        if(OperatorMethods.Applies(op))
        {
            AttributeEmitter.EmitLines(op.DeclaredAttributesList, writer, diagnostics);
            writer.WriteLine($"{MemberModifierEmitter.Emit(op.Modifiers, emitReadonly: false)}{MethodEmitter.EmitSignature(op, diagnostics, OperatorMethods.Name(op))}");
            using(writer.Block())
            {
                if(op.Body is not null)
                {
                    BodyEmitter.EmitMethodBody(op, op.Body, writer, diagnostics);
                }
            }

            return;
        }

        if(CarriedOperator.BorrowsAtLocation(op))
        {
            AttributeEmitter.EmitLines(op.DeclaredAttributesList, writer, diagnostics);
            CarriedOperator.Emit(op, writer, diagnostics);
            return;
        }

        using var reach = SlotReach.OfOperator(op);
        var modifiers = MemberModifierEmitter.Emit(op.Modifiers, emitReadonly: false);
        var returnType = MethodEmitter.EmitReturnType(op);
        var parameters = ParameterEmitter.Emit(op.ParametersList, diagnostics);

        AttributeEmitter.EmitLines(op.DeclaredAttributesList, writer, diagnostics);
        writer.WriteLine($"{modifiers}{returnType} operator {op.Symbol}({parameters})");
        using(writer.Block())
        {
            if(op.Body is not null)
            {
                BodyEmitter.EmitMethodBody(op, op.Body, writer, diagnostics);
            }
        }
    }
}