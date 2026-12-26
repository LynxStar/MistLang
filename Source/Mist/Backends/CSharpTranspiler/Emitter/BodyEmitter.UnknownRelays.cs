using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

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
            var reference = (MethodReferenceExpression)invocation.Receiver;
            if(relay.Method.DeclaringType is AbstractType)
            {
                writer.Append($"{HandedReceiver(reference, ReceiverSpelling.This)}.{relay.Name}");
                return relay;
            }

            EmitMethodReference(reference, writer, relay.Name);
            return relay;
        }

        writer.Append(UnknownReturns.Opening(relay.Returned, invocation.Type));
        EmitMemberAccess(callee, relay.Stated is null ? ExtensionBlockEmitter.CallTypeArguments(invocation.Method, callee.TypeArguments) : ([], null), writer, diagnostics, relay.Name,
            lendSelectedReceiver: lendSelectedReceiver, awaitFollows: awaitFollows);
        return relay;
    }

    private static string? EmitViewedExtension(InvocationExpression call, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(call is not { Method: { ClrReceiver.IsRef: false, ReceiverBlock: { } block } method, Receiver: MemberAccessExpression { IsConditional: false } callee }
            || !DynamicOperands.Spells(callee.Receiver.Type) || ConvertedReceivers.Taken(method) is not { } taken)
        {
            return null;
        }

        var receiver = RenderAt(callee.Receiver, PrefixPrecedence, diagnostics);
        var entered = UnknownEntries.EnterExtended(receiver, taken);
        var (arguments, parameters) = ExtensionBlockEmitter.CallTypeArguments(method, callee.TypeArguments);
        writer.Append($"{TypeNames.Of(block.NamespaceName, block.CarrierName)}.{IdentifierSpelling.Of(method.Name)}{(entered is null ? "" : EmitTypeArguments(arguments, parameters))}");
        return entered ?? receiver;
    }

    private static void EmitMethodReference(MethodReferenceExpression methodRef, CSharpWriter writer, string? relay = null)
    {
        var nativeBase = ImplicitReceiver is { } enclosing
            ? QualifiedCall.ThroughSelectedDefault(enclosing, methodRef.Method, methodRef.DefaultClosing, ImplicitWriter)
                ?? HiddenBaseCall.ReceiverType(enclosing, methodRef.Method) ?? NativeDefaultCall.ReceiverType(enclosing, methodRef.Method, spellsQualified: true)
            : null;
        var closingBase = nativeBase is null ? QualifiedCall.Through(ImplicitReceiver, methodRef.Method) : null;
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
        else if(EnclosingType is null && methodRef.Method.Modifiers.IsStatic && FieldReceiver.Emitting is { } emitting
            && HiddenBaseCall.ReceiverType(emitting, methodRef.Method) is { } hiddenOwner)
        {
            writer.Append(TypeNameEmitter.Emit(hiddenOwner) + ".");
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
        var qualifiedCallee = closingBase is not null && colliding is not null ? null
            : QualifiedCall.Name(ImplicitReceiver, methodRef.Method, methodRef.DefaultClosing, ImplicitWriter);
        writer.Append(
            CalleeName(qualifiedCallee ?? colliding ?? LocalNames.Of(methodRef.Method), methodRef.TypeArguments, methodRef.Method.TypeParametersList)
            + AbstractDispatch.RouteTypeArguments(ConfinedDefaultRelays.IsOpen(qualifiedCallee) ? qualifiedCallee : colliding, EmitTypeArguments(methodRef.TypeArguments, methodRef.Method.TypeParametersList)));
    }

    private static bool EmitRelayedAccess(Expression access, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(EmitPlace(access, writer, diagnostics))
        {
            return true;
        }

        if(UnknownAccessorRelays.Of(access) is not { } relay)
        {
            return false;
        }

        writer.Append(UnknownReturns.Opening(relay.Returned, access.Type));
        EmitRelayedTarget(access, relay, writer, diagnostics);
        writer.Append($"){(relay.Returned == UnknownReturn.Declared ? ".Value" : UnknownReturns.Closing(relay.Returned))}");
        writer.Append(access is IndexExpression copied && CopiesElement(copied) && !IsLocated(copied) ? $".{SlotBases.Copy}" : "");
        return true;
    }

    internal static bool NeedsLocation(AssignmentExpression assignment)
    {
        return RebindsCapturedStorage(assignment.Target) || ConstructionLowering.Carries(TypeNameEmitter.Closed(assignment.Target.Type)) || MayWriteConstructedContents(assignment.Target)
            || OwnedTypes.IsOwnedValue(assignment.Target.Type, FlowGraphs.Shared.Clones);
    }

    private static bool EmitPlaceStore(AssignmentExpression assignment, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(UnknownPlaceRelays.Of(assignment.Target) is not { IsStored: true, Relay: { } relay, Root: var root })
        {
            return false;
        }

        writer.Append($"(({UnknownPlaceRelays.Spelled(relay, assignment.Target.Type)})(object)");
        EmitBaseReceiver(root, writer, diagnostics);
        writer.Append(").Store(");
        EmitEntering(assignment.Value, assignment.Target.Type, writer, diagnostics);
        writer.Append(")");
        return true;
    }

    private static bool EmitConfinedStore(AssignmentExpression assignment, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(assignment is not { IsCoalescing: false, Target: MemberAccessExpression { Member: PropertyResult { Property: var stored } } target }
            || QualifiedCall.Name(QualifiedCall.Receiver(target.Receiver), stored) is not { } name || !ConfinedDefaultRelays.IsProperty(name)
            || ConfinedDefaultRelays.Storing(Render(target, diagnostics), ContainsAwait(assignment.Value)) is not { } store)
        {
            return false;
        }

        writer.Append($"{store}(");
        EmitEntering(assignment.Value, assignment.Target.Type, writer, diagnostics);
        writer.Append(")");
        return true;
    }

    private static bool EmitPlace(Expression place, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(UnknownPlaceRelays.Of(place) is not { } route)
        {
            return false;
        }

        if(route is { As: null, Relay: null })
        {
            var field = (MemberAccessExpression)place;
            diagnostics.ReportAtNodeTyped(ProgramAnalysisDiagnostics.ReferenceToNonLocation, place.Node, null,
                new NameValue(UnknownViewReferences.Describe($"'{field.MemberName}'", field.Receiver)), new EnumValue("written"));
            writer.Append("default!");
            return true;
        }

        if(place is IndexExpression && (boundParts?.ContainsKey(route.Root) == true))
        {
            return false;
        }

        writer.Append($"(({(route.Relay is { } relay ? UnknownPlaceRelays.Spelled(relay, place.Type) : TypeNameEmitter.Emit(route.As!))})(object)");
        EmitBaseReceiver(route.Root, writer, diagnostics);
        writer.Append(")");

        if(place is IndexExpression element)
        {
            writer.Append("[");
            EmitIndexArgument(element, writer, diagnostics, () => EmitCoerced(element.Index, element.ParameterType, writer, diagnostics));
            writer.Append("]");
        }
        else
        {
            writer.Append($".{(route.Relay is null ? IdentifierSpelling.Of(((MemberAccessExpression)place).MemberName) : "At")}");
        }

        return true;
    }

    internal static void EmitRelayedTarget(Expression access, UnknownAccessorRelay relay, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(access is MemberAccessExpression property)
        {
            EmitMemberAccess(property, ([], null), writer, diagnostics, relay.Name);
            writer.Append("(");
        }
        else if(access is IndexExpression element)
        {
            EmitRelayedIndex(element, relay, writer, diagnostics);
        }
    }

    private static void EmitRelayedIndex(IndexExpression element, UnknownAccessorRelay relay, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        ReportUnreachedSlice(element.Slice, element.Receiver.Type, element.Node, diagnostics);
        if(!EmitLentElementReceiver(element, writer, diagnostics))
        {
            using var inPlace = LocatingValue(element.Receiver);
            EmitSubExpression(element.Receiver, PostfixPrecedence, writer, diagnostics);
        }

        writer.Append($".{relay.Name}({(relay.IsExact ? $"({TypeNameEmitter.Emit(element.ParameterType!)})(" : "")}");
        EmitIndexArgument(element, writer, diagnostics, () => EmitCoerced(element.Index, element.ParameterType, writer, diagnostics));
        writer.Append(relay.IsExact ? ")" : "");
    }

    private static bool ReadsTupleAtRunTime(Expression value, IMistType? slot)
    {
        return value is not SwitchExpression && slot is not null && UnknownEntries.IsTuple(slot) && DynamicOperands.Is(value) && !HandedTuples.IsHandedWhole(value);
    }

    // C# compiles a member, list or union pattern only against a static type. Every other pattern keeps asking the value itself, whose own type may convert to its declared one only in parts.
    private static bool EmitStatically(Expression value, int precedence, IEnumerable<Pattern> tested, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(DynamicOperands.TypeInGeneric(value) is { } typed && tested.SelectMany(BodyWalker.DescendantsAndSelf).Any(each => each is CatchAllPattern { Binding: not null }))
        {
            writer.Append($"({typed})");
            EmitSubExpression(value, PrefixPrecedence, writer, diagnostics);
            return true;
        }

        if(!ReadsAtRunTime(value) || (TypeParameterOccurrences.BearsUnknown(value.Type) && !UnknownEntries.IsTuple(value.Type) && !UnknownEntries.IsArray(value.Type))
            || !((TypeNameEmitter.Closed(value.Type) is UnionType union && !OptionalUnion.IsOptional(union)) || tested.Any(ReadsMembersUntyped)))
        {
            return false;
        }

        var read = UnknownEntries.Read(RenderAt(value, PrefixPrecedence, diagnostics), value.Type);
        writer.Append(precedence > PrefixPrecedence ? $"({read})" : read);
        return true;
    }

    private static void EmitTypedReceiver(Expression receiver, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var typed = DynamicOperands.TypeInGeneric(receiver);
        writer.Append(typed is null ? "" : $"(({typed})");
        EmitSubExpression(receiver, typed is null ? PostfixPrecedence : PrefixPrecedence, writer, diagnostics);
        writer.Append(typed is null ? "" : ")");
    }

    private static bool ReadsAtRunTime(Expression value)
    {
        return value is TupleLiteralExpression tuple ? tuple.Elements.Any(ReadsAtRunTime) : DynamicOperands.Is(value);
    }

    private static bool ReadsMembersUntyped(Pattern pattern)
    {
        return pattern switch
        {
            PropertyPattern property => property is { TypeTest: null, Subpatterns.Count: > 0 },
            ListPattern => true,
            NegatedPattern negated => ReadsMembersUntyped(negated.Operand),
            ConjunctionPattern conjunction => conjunction.Operands.TakeWhile(operand => operand is not TypeTestPattern).Any(ReadsMembersUntyped),
            DisjunctionPattern disjunction => disjunction.Operands.Any(ReadsMembersUntyped),
            TuplePattern tuple => tuple.Elements.Any(ReadsMembersUntyped),
            _ => false,
        };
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