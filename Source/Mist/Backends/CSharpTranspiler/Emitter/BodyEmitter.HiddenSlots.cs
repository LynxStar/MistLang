using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Backends.CSharpTranspiler.Naming;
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

        writer.Append($"{HiddenSlotRelays.View(index.Indexer!, closing, diagnostics)}({HeldReceiver(index.Receiver, closing, diagnostics, lendsSelection: false)})");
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

        var follows = call.Arguments.Any(argument => !IsPlainRead(argument) && !EvaluatesNothing(argument));
        var replay = !blockingAwaits && call.Arguments.Any(ContainsAwait) ? ReplayedReceiver.Of(method.Name, access.Receiver, access, diagnostics, lendsSelection: true) : null;
        writer.Append($"{HiddenSlotRelays.Call(method, closing, typeArguments.Arguments, suspends: replay is not null, diagnostics)}{arguments}(");
        writer.Append(replay?.First ?? (follows ? HeldReceiver(access.Receiver, closing, diagnostics, lendsSelection: true) : HiddenReceiver(access.Receiver, diagnostics, lendsSelection: true)));
        return true;
    }

    /// <summary>
    /// The access an await inside it splits, which C# allows no reference returned by a call to cross. Each accessor is
    /// called with the receiver's own location instead, which C# reacquires after the await, and the reference read there first.
    /// </summary>
    private static string? SuspendedHiddenAccess(Expression access, DiagnosticBag diagnostics)
    {
        var target = access switch
        {
            AssignmentExpression assignment => assignment.Target,
            CompoundAssignmentExpression { Value: not FlagChangeExpression } compound => compound.Target,
            _ => access,
        };

        if(target is not IndexExpression { Indexer: { } slot } index || blockingAwaits || !ContainsAwait(access)
            || TypeNameEmitter.IsReferenceKind(TypeNameEmitter.Closed(index.Receiver.Type)) || HiddenSlot.Closing(index, EnclosingType) is not { } closing)
        {
            return null;
        }

        if(ReplayedReceiver.Of("this[]", index.Receiver, access, diagnostics, lendsSelection: false) is not { } receiver)
        {
            return "default!";
        }

        var marker = OverloadNames.Marker(slot) is { } mark ? $"{OverloadNames.MarkerArgument(mark)}, " : "";
        var position = new CSharpWriter();
        EmitIndexPosition(index, position, diagnostics);
        if(access is IndexExpression)
        {
            return get($"{position}");
        }

        if(access is AssignmentExpression { IsCoalescing: false } plain)
        {
            return set(receiver.First, $"{position}", entering(plain.Value));
        }

        var held = TemporaryName();
        var entered = index.ParameterType is { } parameter ? UnsafeReach.Entered(parameter, $"{position}") : $"{position}";
        var read = get($"({entered} is var {held} ? {held} : default!)");
        if(access is AssignmentExpression coalescing)
        {
            var stored = $"({read} ?? {set(receiver.Again, held, entering(coalescing.Value))})";
            return IsDiscarded(coalescing) ? $"_ = {stored}" : stored;
        }

        var update = (CompoundAssignmentExpression)access;
        var old = TemporaryName();
        var updated = CarriedOperator.Applies(update) ? Operation(update, old, diagnostics) : $"({TypeNameEmitter.Emit(update.Target.Type)})({Operation(update, old, diagnostics)})";
        var written = TemporaryName();
        var result = update.IncrementForm == IncrementForm.Postfix ? old : written;
        var whole = $"({read} is var {old} && {set(receiver.Again, held, updated)} is var {written} ? {result} : default!)";
        return IsDiscarded(update) ? $"_ = {whole}" : whole;

        string get(string at)
        {
            return $"{HiddenSlotRelays.Get(slot, closing, diagnostics)}({receiver.First}, {marker}{at})";
        }

        string set(string reached, string at, string value)
        {
            return $"{HiddenSlotRelays.Set(slot, closing, diagnostics)}({reached}, {marker}{at}, {value})";
        }

        string entering(Expression value)
        {
            var stored = new CSharpWriter();
            EmitEntering(value, index.Type, stored, diagnostics);
            return stored.ToString();
        }
    }

    private static void EmitIndexPosition(IndexExpression index, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        EmitIndexArgument(index, writer, diagnostics, () => EmitPlainIndexPosition(index, writer, diagnostics));
    }

    private static void EmitPlainIndexPosition(IndexExpression index, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(OverloadPinning.CastForIndex(index) is { } pinned)
        {
            EmitPinnedArgument(index.Index, index.ParameterType ?? index.Indexer!.ParametersList[0].Type, pinned, writer, diagnostics);
            return;
        }

        if(!EmitClrDelegate(index.Index, index.ParameterType, writer, diagnostics))
        {
            EmitCoerced(index.Index, index.ParameterType, writer, diagnostics);
        }
    }

    private static string HeldReceiver(Expression receiver, IMistType closing, DiagnosticBag diagnostics, bool lendsSelection)
    {
        return $"ref {HiddenSlotRelays.Held(closing)}({HiddenReceiver(receiver, diagnostics, lendsSelection)}, out var {TemporaryName()})";
    }

    private static string HiddenReceiver(Expression receiver, DiagnosticBag diagnostics, bool lendsSelection)
    {
        if(IsLoopVariable(receiver))
        {
            return $"ref {TypeNames.Of("System.Runtime.CompilerServices.Unsafe")}.AsRef(in {Render(receiver, diagnostics)})";
        }

        var writer = new CSharpWriter();
        writer.Append("ref ");
        if(IsHiddenLocation(receiver) && (lendsSelection || !IsSelection(receiver)))
        {
            EmitLocation(receiver, writer, diagnostics);
        }
        else
        {
            EmitTemporaryLocation(receiver, writer, diagnostics);
        }

        return writer.ToString();
    }

    private static bool IsHiddenLocation(Expression receiver)
    {
        return ReadonlyStorage.Of(receiver, member: null, FlowGraphs.Shared.Clones) is null && !IsReadonlyReceiverElement(receiver);
    }

    private static bool IsLoopVariable(Expression receiver)
    {
        return receiver is LocalReferenceExpression { Local: { IsReadonly: true, IsRef: false, Parameter: null } };
    }

    private static bool IsSelection(Expression receiver)
    {
        return PlanLocation(receiver).KindFor(receiver, readOnly: false) is not (LocationKind.Direct or LocationKind.Temporary);
    }

    private sealed record ReplayedReceiver(string First, string Again)
    {
        public static ReplayedReceiver? Of(string member, Expression receiver, Expression access, DiagnosticBag diagnostics, bool lendsSelection)
        {
            var bound = "true";
            string location;
            var name = TemporaryName();
            var isLocal = receiver is LocalReferenceExpression or ThisExpression;
            if(lendsSelection && IsHiddenLocation(receiver) && IsSelection(receiver))
            {
                AsyncLentLocations.Refuse(member, access.Node, "the receiver would be selected again after the await. Bind it to a local first", diagnostics);
                return null;
            }

            if(!isLocal && (!IsHiddenLocation(receiver) || PlanLocation(receiver).KindFor(receiver, readOnly: false) != LocationKind.Direct))
            {
                var value = CloneDemand.PrivateCopy(receiver) is { } copy ? RenderPrivateCopy(receiver, copy, diagnostics) : Render(receiver, diagnostics);
                (bound, location) = ($"({value}) is var {name}", name);
            }
            else if(!isLocal && receiver is not MemberAccessExpression { Receiver: ThisExpression } && ResumableLocationRoot(receiver) is { } root)
            {
                var saved = CaptureLocationRoot(root, readOnly: false, diagnostics);
                (bound, location) = ($"{saved.Value} is var {name}", saved.Restore(receiver, name, readOnly: false, diagnostics));
            }
            else if(IsPlainRead(receiver) || boundParts?.ContainsKey(receiver) == true || UnitHoisting.ReplacementOf(receiver) is not null)
            {
                location = IsLoopVariable(receiver) ? Render(receiver, diagnostics) : RenderBoundLocation(receiver, readOnly: false, diagnostics);
            }
            else
            {
                AsyncLentLocations.Refuse(member, access.Node, "the receiver would be evaluated again after the await. Bind it to a local first", diagnostics);
                return null;
            }

            var held = TemporaryName();
            var lent = $"{(IsLoopVariable(receiver) ? "in" : "ref")} {location}";
            return new ReplayedReceiver($"{bound}, {lent}, ({location} is var {held} ? {held} : default!)", $"true, {lent}, {held}");
        }
    }
}