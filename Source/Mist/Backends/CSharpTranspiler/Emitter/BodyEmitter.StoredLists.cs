using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Model.Expressions;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    private static void EmitListStore(AssignmentExpression assignment, IndexExpression target, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        EmitTypedReceiver(target.Receiver, writer, diagnostics);
        var position = new CSharpWriter();
        EmitIndexPosition(target, position, diagnostics);
        var value = new CSharpWriter();
        EmitEntering(assignment.Value, target.Type, value, diagnostics);
        writer.Append(StoredLists.Store(target, position.ToString(), value.ToString()) ?? $"[{position}] = {value}");
    }
}