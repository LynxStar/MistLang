using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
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

        writer.Append($"{StoredLists.CallbackAdapter(callee!, element, argument.Type)}(");
        EmitExpression(argument, writer, diagnostics);
        writer.Append(", static (apply, item) => apply(item))");
        return true;
    }

    private static void EmitLendingCallee(InvocationExpression invocation, MemberAccessExpression callee, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var name = ConstructionLowering.MarksElements(invocation) ? ConstructionLowering.MarkingAny : ConstructionLowering.LendingAny;
        if(invocation.Method!.Modifiers.IsStatic)
        {
            var (closing, declared) = ExtensionBlockEmitter.CallTypeArguments(invocation.Method, callee.TypeArguments);
            writer.Append($"{ConstructionLowering.Runtime()}.{name}{EmitTypeArguments(closing, declared)}");
            return;
        }

        _ = ConstructionLowering.Runtime();
        EmitMemberAccess(callee, ExtensionBlockEmitter.CallTypeArguments(invocation.Method, callee.TypeArguments), writer, diagnostics, name,
            ConvertedReceivers.Of(invocation.Method, callee.Receiver.Type) ?? DynamicOperands.ExtendedAs(invocation.Method, callee.Receiver));
    }

    private static void EmitQueryPerExecutor(InvocationExpression query, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var source = ((MemberAccessExpression)query.Receiver).Receiver;
        var read = TemporaryName();
        writer.Append($"({ConstructionLowering.Runtime()}.{ConstructionLowering.UsesEfCore}({Render(source, diagnostics)}, out var {read}) ? ");
        using var bound = new BoundCallScope(new() { [source] = read });
        using(ConstructionLowering.Write(query, forProvider: true))
        {
            EmitDirectCore(query, writer, diagnostics);
        }

        writer.Append(" : ");
        using(ConstructionLowering.Write(query, forProvider: false))
        {
            EmitDirectCore(query, writer, diagnostics);
        }

        writer.Append(")");
    }

    private static string? ElementMark(LambdaExpression lambda, DiagnosticBag diagnostics)
    {
        if(ConstructionLowering.MarkedBy(lambda) is not { } marked)
        {
            return null;
        }

        var element = lambda.Parameters[0];
        var source = marked.Source is null ? "null" : Render(marked.Source, diagnostics);
        var payload = ConstructionLowering.HoldsPayload(marked.Element) ? ", static union => union.Payload" : "";
        return $"{ConstructionLowering.Runtime()}.{ConstructionLowering.Mark}<{TypeNameEmitter.Emit(element.Type)}>({source}, {LocalNames.Identifier(element)}{payload})";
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