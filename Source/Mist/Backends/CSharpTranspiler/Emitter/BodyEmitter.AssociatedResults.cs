using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.Common.Diagnostics;
using Mist.ProgramModel;
using Mist.ProgramModel.Model.Expressions;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    private static bool RestoresCallResult(Expression expression)
    {
        return CallResult(expression) is not null;
    }

    private static AssociatedResult? CallResult(Expression expression)
    {
        return expression is InvocationExpression { Method: { Modifiers.IsRef: false } method }
            ? AssociatedResult.For((method.SourceDeclaration ?? method).ReturnType, TypeNameEmitter.Closed(expression.Type))
            : null;
    }

    private static bool EmitRestoredCallResult(Expression expression, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(CallResult(expression) is not { } result)
        {
            return false;
        }

        EmitAssociatedResult(result, writer, () => EmitUnmarkedValue(expression, writer, diagnostics));
        return true;
    }

    private static void EmitAssociatedResult(AssociatedResult result, CSharpWriter writer, Action emitValue)
    {
        if(result.Element is not { } element)
        {
            writer.Append($"(({TypeNameEmitter.Emit(result.Target)})(");
            emitValue();
            writer.Append("))");
            return;
        }

        var target = TypeNameEmitter.EmitUnannotated(result.Target);
        var source = TemporaryName();
        var restored = TemporaryName();
        var item = TemporaryName();

        // Arrays allocated with the erased element type need conversion even when every element already has the target type.
        writer.Append("((");
        emitValue();
        writer.Append($") switch {{ var {source} when (object?){source} is {target} {restored} => {restored}, ");
        if(OptionalUnion.IsOptional(result.Target))
        {
            writer.Append("null => null, ");
        }

        writer.Append($"var {source} => {TypeNames.Of("System.Array")}.ConvertAll({source}, static {item} => ");
        EmitAssociatedResult(element, writer, () => writer.Append(item));
        writer.Append(") })");
    }
}