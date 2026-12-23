using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    private static bool EmitHiddenIndexReceiver(IndexExpression index, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(HiddenSlot.Closing(index, EnclosingType) is not { } closing)
        {
            return false;
        }

        if(TypeNameEmitter.IsReferenceKind(TypeNameEmitter.Closed(index.Receiver.Type)))
        {
            writer.Append($"(({TypeNameEmitter.EmitUnannotated(closing)})");
            EmitSubExpression(index.Receiver, PrefixPrecedence, writer, diagnostics);
            writer.Append(")");
            return true;
        }

        writer.Append($"{HiddenSlotRelays.View(index.Indexer!, closing, diagnostics)}(");
        EmitHiddenReceiver(index.Receiver, writer, diagnostics);
        writer.Append(")");
        return true;
    }

    private static bool EmitHiddenCallee(InvocationExpression call, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(call is not { Receiver: MemberAccessExpression { IsConditional: false } access, Method: { } method }
            || TypeNameEmitter.IsReferenceKind(TypeNameEmitter.Closed(access.Receiver.Type)) || HiddenSlot.Closing(call) is not { } closing)
        {
            return false;
        }

        var typeArguments = ExtensionBlockEmitter.CallTypeArguments(method, access.TypeArguments);
        var arguments = EmitTypeArguments(typeArguments.Arguments, typeArguments.Parameters);
        if(arguments.Length > 0)
        {
            arguments = $"<{TypeNameEmitter.Emit(access.Receiver.Type)}, {arguments[1..]}";
        }

        var location = new CSharpWriter();
        EmitHiddenReceiver(access.Receiver, location, diagnostics);
        var captures = IsPlainRead(access.Receiver) && call.Arguments.Any(argument => !IsPlainRead(argument) && !EvaluatesNothing(argument));
        writer.Append($"{HiddenSlotRelays.Call(method, closing, typeArguments.Arguments, captures, diagnostics)}{arguments}({location}");
        writer.Append(captures ? $", {location.ToString()["ref ".Length..]}" : "");
        return true;
    }

    /// <summary>
    /// The access an await inside it splits, which C# allows no reference returned by a call to cross. Each accessor is
    /// called with the receiver's own location instead, which C# reacquires after the await.
    /// </summary>
    private static string? SuspendedHiddenAccess(Expression access, DiagnosticBag diagnostics)
    {
        var target = access switch
        {
            AssignmentExpression assignment => assignment.Target,
            CompoundAssignmentExpression compound => compound.Target,
            _ => access,
        };

        if(target is not IndexExpression { Indexer: { } slot } index || blockingAwaits || !ContainsAwait(access)
            || TypeNameEmitter.IsReferenceKind(TypeNameEmitter.Closed(index.Receiver.Type)) || HiddenSlot.Closing(index, EnclosingType) is not { } closing)
        {
            return null;
        }

        if(access is not (IndexExpression or AssignmentExpression { IsCoalescing: false }) && !IsPlainRead(index.Receiver))
        {
            AsyncLentLocations.Refuse("this[]", access.Node, "the receiver would be evaluated again after the await. Bind it to a local first", diagnostics);
            return "default!";
        }

        var receiver = new CSharpWriter();
        EmitHiddenReceiver(index.Receiver, receiver, diagnostics);
        var marker = OverloadNames.Marker(slot) is { } mark ? $"{OverloadNames.MarkerArgument(mark)}, " : "";
        var position = new CSharpWriter();
        EmitIndexPosition(index, position, diagnostics);
        if(access is IndexExpression)
        {
            return $"{get($"{position}")})";
        }

        if(access is AssignmentExpression { IsCoalescing: false } plain)
        {
            return $"{set($"{position}")}, {entering(plain.Value)})";
        }

        var held = TemporaryName();
        var read = $"{get($"({position}) is var {held} ? {held} : default!")})";
        if(access is AssignmentExpression coalescing)
        {
            var stored = $"({read} ?? {set(held)}, {entering(coalescing.Value)}))";
            return IsDiscarded(coalescing) ? $"_ = {stored}" : stored;
        }

        var update = (CompoundAssignmentExpression)access;
        var old = TemporaryName();
        var updated = CarriedOperator.Applies(update) ? Operation(update, old, diagnostics) : $"({TypeNameEmitter.Emit(update.Target.Type)})({Operation(update, old, diagnostics)})";
        var written = TemporaryName();
        var result = update.IncrementForm == IncrementForm.Postfix ? old : written;
        var whole = $"({read} is var {old} && {set(held)}, {updated}) is var {written} ? {result} : default!)";
        return IsDiscarded(update) ? $"_ = {whole}" : whole;

        string get(string at)
        {
            return $"{HiddenSlotRelays.Get(slot, closing, diagnostics)}({receiver}, {marker}{at}";
        }

        string set(string at)
        {
            return $"{HiddenSlotRelays.Set(slot, closing, diagnostics)}({receiver}, {marker}{at}";
        }

        string entering(Expression value)
        {
            var entered = new CSharpWriter();
            EmitEntering(value, index.Type, entered, diagnostics);
            return entered.ToString();
        }
    }

    private static void EmitIndexPosition(IndexExpression index, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(OverloadPinning.CastForIndex(index) is { } pinned)
        {
            EmitPinnedArgument(index.Index, index.ParameterType ?? index.Indexer!.ParametersList[0].Type, pinned, writer, diagnostics);
            return;
        }

        EmitCoerced(index.Index, index.ParameterType, writer, diagnostics);
    }

    private static void EmitHiddenReceiver(Expression receiver, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        writer.Append("ref ");
        if(ReadonlyStorage.Of(receiver, member: null, FlowGraphs.Shared.Clones) is null && !IsReadonlyReceiverElement(receiver))
        {
            EmitLocation(receiver, writer, diagnostics);
            return;
        }

        EmitTemporaryLocation(receiver, writer, diagnostics);
    }
}