using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;

namespace Mist.Backends.CSharpTranspiler.Emitter;

/// <summary>
/// Kept out of <see cref="EmitDirectValue"/> and <see cref="EmitCall"/>, whose frames repeat for every call in a chain: a local
/// added there shortens the longest chain that compiles.
/// </summary>
internal static partial class BodyEmitter
{
    private static UnknownLocationRelay? EmitRelayedCallee(
        InvocationExpression invocation, bool lendSelectedReceiver, bool awaitFollows, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(UnknownLocationRelays.Of(invocation) is not { } relay)
        {
            return null;
        }

        if(invocation.Receiver is not MemberAccessExpression callee)
        {
            EmitMethodReference((MethodReferenceExpression)invocation.Receiver, writer, relay.Name);
            return relay;
        }

        writer.Append(UnknownReturns.Opening(relay.Returned, invocation.Type));
        EmitMemberAccess(callee, relay.Stated is null ? ExtensionBlockEmitter.CallTypeArguments(invocation.Method, callee.TypeArguments) : ([], null), writer, diagnostics, relay.Name,
            lendSelectedReceiver: lendSelectedReceiver, awaitFollows: awaitFollows);
        return relay;
    }

    private static void EmitMethodReference(MethodReferenceExpression methodRef, CSharpWriter writer, string? relay = null)
    {
        var nativeBase = EnclosingType is { } enclosing
            ? QualifiedCall.ThroughSelectedDefault(enclosing, methodRef.Method, methodRef.DefaultClosing, BodyWriter)
                ?? HiddenBaseCall.ReceiverType(enclosing, methodRef.Method) ?? NativeDefaultCall.ReceiverType(enclosing, methodRef.Method, spellsQualified: true)
            : null;
        var closingBase = nativeBase is null ? QualifiedCall.Through(EnclosingType, methodRef.Method) : null;
        if((nativeBase ?? closingBase) is { } baseOwner)
        {
            writer.Append(methodRef.Method.Modifiers.IsStatic
                ? TypeNameEmitter.Emit(baseOwner) + "."
                : "((" + TypeNameEmitter.Emit(baseOwner) + ")" + HandedReceiver(methodRef, ReceiverSpelling.This) + ").");
        }
        else if(LifetimeLowering.MarksAfter(methodRef).Count > 0)
        {
            writer.Append(HandedReceiver(methodRef, ReceiverSpelling.This) + ".");
        }
        else
        {
            writer.Append(ReceiverSpelling.Qualifier(methodRef.Method.DeclaringType, methodRef.Method.Modifiers.IsStatic, methodRef.Method.Name));
        }

        if(relay is not null)
        {
            writer.Append(relay);
            return;
        }

        var colliding = closingBase is null
            ? CollidingName(methodRef.Method, methodRef.DefaultClosing, receiverExpression: null)
            : OverloadNames.Of(methodRef.Method);
        var qualifiedCallee = QualifiedCall.Name(ImplicitReceiver, methodRef.Method, methodRef.DefaultClosing, ImplicitWriter);
        writer.Append(
            CalleeName(qualifiedCallee ?? colliding ?? LocalNames.Of(methodRef.Method), methodRef.TypeArguments, methodRef.Method.TypeParametersList)
            + AbstractDispatch.RouteTypeArguments(ConfinedDefaultRelays.IsOpen(qualifiedCallee) ? qualifiedCallee : colliding, EmitTypeArguments(methodRef.TypeArguments, methodRef.Method.TypeParametersList)));
    }

    private static bool EmitRelayedAccess(Expression access, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(UnknownAccessorRelays.Of(access) is not { } relay)
        {
            return false;
        }

        writer.Append(UnknownReturns.Opening(relay.Returned, access.Type));
        if(access is MemberAccessExpression property)
        {
            EmitMemberAccess(property, ([], null), writer, diagnostics, relay.Name);
            writer.Append("(");
        }
        else if(access is IndexExpression element)
        {
            EmitRelayedIndex(element, relay, writer, diagnostics);
        }

        writer.Append($"){(relay.Returned == UnknownReturn.Declared ? ".Value" : UnknownReturns.Closing(relay.Returned))}");
        writer.Append(access is IndexExpression copied && CopiesElement(copied) && !IsLocated(copied) ? $".{SlotBases.Copy}" : "");
        return true;
    }

    internal static void EmitRelayedIndex(IndexExpression element, UnknownAccessorRelay relay, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        ReportUnreachedSlice(element.Slice, element.Receiver.Type, element.Node, diagnostics);
        if(!EmitLentElementReceiver(element, writer, diagnostics))
        {
            using var inPlace = LocatingValue(element.Receiver);
            EmitSubExpression(element.Receiver, PostfixPrecedence, writer, diagnostics);
        }

        writer.Append($".{relay.Name}({(relay.IsExact ? $"({TypeNameEmitter.Emit(element.ParameterType!)})(" : "")}");
        EmitCoerced(element.Index, element.ParameterType, writer, diagnostics);
        writer.Append(relay.IsExact ? ")" : "");
    }

    private static bool ReadsTupleAtRunTime(Expression value, IMistType? slot)
    {
        return value is not SwitchExpression && slot is not null && UnknownEntries.IsTuple(slot) && DynamicOperands.Is(value);
    }

    private static bool EmitTypedForBinder(AssignmentExpression assignment, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(ReceiverOf(assignment.Target) is not { } receiver || !RuntimeBinding.MayReach([receiver])
            || OverloadPinning.CastForBinder(assignment.Value, assignment.Target.Type) is not { } typed)
        {
            return false;
        }

        EmitPinnedArgument(assignment.Value, assignment.Target.Type, typed, writer, diagnostics);
        return true;
    }
}