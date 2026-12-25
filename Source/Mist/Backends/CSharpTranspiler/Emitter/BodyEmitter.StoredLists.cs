using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    private static bool EmitStoredListCallback(Expression argument, Method? callee, IMistType? target, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(StoredLists.LentCallbackElement(callee, target) is not { } element || DelegateShape.Of(argument.Type) is null)
        {
            return false;
        }

        var adapter = callee!.Name == "ForEach" ? "LendAction" : "LendPredicate";
        writer.Append($"{ConstructionLowering.Runtime()}.{adapter}<{TypeNameEmitter.Emit(element)}, {TypeNameEmitter.Emit(argument.Type)}>(");
        EmitExpression(argument, writer, diagnostics);
        writer.Append(", static (apply, item) => apply(item))");
        return true;
    }

    private static void EmitListStore(AssignmentExpression assignment, IndexExpression target, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        EmitListReceiver(StoredLists.Storage(target.Receiver.Type)!, target.Receiver, conditional: false, writer, diagnostics);
        var position = new CSharpWriter();
        EmitIndexPosition(target, position, diagnostics);
        var value = new CSharpWriter();
        EmitEntering(assignment.Value, target.Type, value, diagnostics);
        writer.Append(StoredLists.Store(target, position.ToString(), value.ToString()) ?? $"[{position}] = {value}");
    }

    private static void EmitListReceiver(IMistType list, Expression? receiver, bool conditional, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        writer.Append($"(({TypeNameEmitter.Emit(list)}{(conditional ? "?" : "")})");
        if(receiver is null)
        {
            writer.Append(ReceiverSpelling.This);
        }
        else
        {
            EmitTypedReceiver(receiver, writer, diagnostics);
        }

        writer.Append(")");
    }
}