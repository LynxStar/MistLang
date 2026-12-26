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

    private static string ElementRead(LocalReferenceExpression read, ConstructionLowering.ElementRead element, DiagnosticBag diagnostics)
    {
        var later = element.Marked.Aggregate(LocalRead(read), (value, marked) =>
            $"{ConstructionLowering.Runtime()}.{ConstructionLowering.LaterElement}({value}, {MarkedRead(LocalRead(marked), ConstructionLowering.ReadOf(marked), diagnostics)})");
        return MarkedRead(later, element, diagnostics);
    }

    private static string MarkedRead(string value, ConstructionLowering.ElementRead? element, DiagnosticBag diagnostics)
    {
        return element is not { IsHeld: true } ? value
            : $"{ConstructionLowering.Runtime()}.{ConstructionLowering.LendingElement}({value}{(element.Source is null ? "" : $", {Render(element.Source, diagnostics)}")})";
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