using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.Common.Diagnostics;
using Mist.ProgramModel;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    private static bool RestoresAssociatedResult(Expression expression)
    {
        return ResultToRestore(expression) is not null;
    }

    private static AssociatedResult? ResultToRestore(Expression expression)
    {
        var declared = expression switch
        {
            InvocationExpression { Method: { Modifiers.IsRef: false } method } => (method.SourceDeclaration ?? method).ReturnType,
            MemberAccessExpression { Member: PropertyResult { Property: { Modifiers.IsRef: false } property } }
                when !IsLocated(expression) => property.Type,
            _ => null,
        };

        return declared is null ? null : AssociatedResult.For(declared, TypeNameEmitter.Closed(expression.Type));
    }

    private static bool EmitRestoredAssociatedResult(Expression expression, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(ResultToRestore(expression) is not { } result)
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