using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    private static void EmitCarrierCall(
        InvocationExpression call, MemberAccessExpression callee, string carrier, CSharpWriter writer, DiagnosticBag diagnostics,
        (IReadOnlyList<IMistType>, IReadOnlyList<TypeParameter>?)? typeArguments = null)
    {
        var usesRuntimeSlots = ReadsSlotsFromOperands(call)
            || (CallTypeArguments(call) is var (arguments, parameters, _)
                && RoutedCallSlots(arguments, parameters).Any(slot => slot.Argument is not LiftedType));
        if(usesRuntimeSlots && (call.Receiver is MemberAccessExpression || LentConversions(call).Count > 0
            || (call.Method is { } method && AsyncPromotion.Declaration(method).ParametersList.Any(parameter => BorrowedCarrier.PassesLoan(parameter, method)))))
        {
            EmitCallWithBindings(call, () => WriteCarrierCall(call, callee, carrier, writer, diagnostics, typeArguments), writer, diagnostics);
            return;
        }

        WriteCarrierCall(call, callee, carrier, writer, diagnostics, typeArguments);
    }

    private static void WriteCarrierCall(
        InvocationExpression call, MemberAccessExpression callee, string carrier, CSharpWriter writer, DiagnosticBag diagnostics,
        (IReadOnlyList<IMistType>, IReadOnlyList<TypeParameter>?)? typeArguments)
    {
        var (arguments, parameters) = typeArguments ?? ExtensionBlockEmitter.CallTypeArguments(call.Method, callee.TypeArguments);
        var declaredName = call.Method!.Name;
        var relay = UnknownLocationRelays.Of(call);
        var stated = UnknownLocationRelays.StatedArguments(relay, call);
        var takesReceiver = !call.Method.Modifiers.IsStatic && relay?.ExtendsOwner != true;
        if(relay?.ExtendsOwner == true)
        {
            EmitSubExpression(callee.Receiver, PostfixPrecedence, writer, diagnostics);
        }

        writer.Append(relay is not null ? $"{(relay.ExtendsOwner ? "" : carrier)}.{relay.Name}({stated}"
            : $"{ExtensionCalls.HeldCarrier(call.Method, arguments, parameters) ?? carrier}.{CalleeName(OverloadNames.Of(call.Method) ?? declaredName, arguments, parameters)}{EmitTypeArguments(arguments, parameters)}(");
        writer.Append(stated is null || !takesReceiver ? "" : ", ");
        if(takesReceiver)
        {
            if(StructReceivers.ByLocation(call.Method))
            {
                writer.Append("ref ");
                EmitLocation(callee.Receiver, writer, diagnostics);
            }
            else
            {
                var extended = ExtensionCalls.Extended(call.Method);
                var bound = extended is not null && UnionSpecialization.BlockCopyParameters(call.Method) is not null
                    ? DynamicOperands.StaticType(callee.Receiver, call.Method.BlockClosing.Apply(extended, interner: null)) : null;
                if(!EmitReceiverEntering(callee.Receiver, extended, writer, diagnostics, bound)
                    && ExtensionCalls.NeedsNonNullReceiver(callee.Receiver.Type, call.Method))
                {
                    writer.Append("!");
                }
            }
        }

        var preceding = stated is not null || takesReceiver;
        string? construction = null;
        if(ConstructionLowering.TracksExtension(call.Method) && (ConstructionLowering.WithinQuery ? call.Arguments.Any(ConstructionLowering.StatesArgument)
            : call.Arguments.Any(argument => ConstructionLowering.PassesAliases(TypeNameEmitter.Closed(argument.Type)))))
        {
            construction = TemporaryName();
            writer.Append(preceding ? ", " : "");
            writer.Append(ConstructionCallArgument(construction, returnsConstruction: false));
            preceding = true;
        }

        EmitWitnesses(call, writer, diagnostics, preceding, callee.Receiver.Type, call.Parameters);
        EmitArguments(call.Arguments, call.Parameters, call.ParameterTypes, writer, diagnostics, call.Method, construction, relay: relay, receiver: relay is null ? null : callee.Receiver);
        writer.Append(")");
    }

    private static void EmitAsyncStructCall(InvocationExpression call, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(call.Receiver is MemberAccessExpression { IsConditional: true })
        {
            AsyncStructReceiver.RefuseConditional(call, writer, diagnostics);
            return;
        }

        if(SlotBindings(call) is { Count: > 0 } bindings)
        {
            EmitBoundCall(call, bindings, () => EmitAsyncStructCellCall(call, writer, diagnostics), writer, diagnostics);
            return;
        }

        EmitAsyncStructCellCall(call, writer, diagnostics);
    }

    private static bool EmitAsyncSlotReceiverCall(InvocationExpression call, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(call.Receiver is not MemberAccessExpression { IsConditional: false } callee
            || call.DefaultClosing is not null
            || Requirement.Unrefined(TypeNameEmitter.Closed(callee.Receiver.Type)) is not TypeParameter receiver
            || AsyncSlotReceiver.Slot(call.Method) is not { } slot
            || AsyncReceiverStorage.Location(callee.Receiver) is not { } location)
        {
            return false;
        }

        var cell = new CSharpWriter();
        if(EmitAsyncReceiverCell(location, receiver, slot, cell, diagnostics) is not null)
        {
            if(!SlotWriters.IsLent(slot) || PlanReceiverLoan(location, receiver) is not { } plan)
            {
                return false;
            }

            EmitReceiverLoan(plan, receiver, cell, diagnostics);
        }

        var type = TypeNameEmitter.Emit(receiver);
        var arguments = EmitTypeArguments(callee.TypeArguments, slot.TypeParametersList);
        // An argument can assign the caller's variable, which must not change the object a class receiver calls.
        var lent = call.Arguments.Count == 0 ? cell.ToString() : $"{AsyncLoanRuntime.PlainType(type)}.Receiving({cell})";
        writer.Append($"{type}.{AsyncSlotReceiver.Name(slot)}{AsyncSlotReceiver.WithReceiver(type, arguments)}({lent}");
        EmitWitnesses(call, writer, diagnostics, afterReceiver: true);
        EmitArguments(call.Arguments, call.Parameters, call.ParameterTypes, writer, diagnostics, call.Method);
        writer.Append(")");
        return true;
    }

    private static string? BoxedSlotName(Method? method, IMistType? receiverType, Expression? receiver)
    {
        return receiver is not (null or ThisExpression) ? SlotWriters.BoxedName(method, receiverType)
            : EnclosingType is AbstractType owner && !ReceiverSpelling.Carries && DefaultMemberDuplication.Written is null ? SlotWriters.BoxedName(method, owner) : null;
    }

    private static void EmitAsyncStructCellCall(InvocationExpression call, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var method = call.Method!;
        var sibling = CellDefaults.Called(call);
        var callee = sibling is null ? QualifiedCall.Callee(call)! : method;
        var receiver = Operands.ReceiverOf(call);
        var type = receiver is null or ThisExpression
            ? ReceiverSpelling.CellOwner ?? RespelledGroups.OpenOwner(callee.DeclaringType!)
            : receiver.Type;
        var typeArguments = call.Receiver switch
        {
            MemberAccessExpression access => access.TypeArguments,
            MethodReferenceExpression reference => reference.TypeArguments,
            _ => [],
        };
        var selecting = receiver is ThisExpression && !QualifiedCall.RestatesOn(receiver) ? receiver.Type : type;
        var name = sibling ?? (QualifiedCall.RestatesOn(receiver) && QualifiedCall.RestatedAnswer(method) is Method own ? QualifiedCall.OwnName(own)
            : QualifiedCall.Name(selecting, method, call.DefaultClosing, receiver is null ? ImplicitWriter : null, receiver) ?? CollidingName(method, type, receiver) ?? method.Name);
        writer.Append(UnsafeReach.Celled(callee, receiver, typeArguments)
            ?? $"{TypeNameEmitter.Emit(type)}.{CalleeName(name, typeArguments, method.TypeParametersList)}{EmitTypeArguments(typeArguments, method.TypeParametersList)}(");
        if(receiver is null)
        {
            receiver = new ThisExpression(call.Node, type);
            LifetimeLowering.Active.Restate(call.Receiver, receiver);
        }

        if(EmitAsyncReceiverCell(receiver, type, AsyncPromotion.Declaration(callee), writer, diagnostics) is { } reason)
        {
            if(!RefStructs.Is(type))
            {
                AsyncLentLocations.Refuse(method, call.Node, reason, diagnostics);
            }

            writer.Append("default!)");
            return;
        }

        EmitWitnesses(call, writer, diagnostics, afterReceiver: true, carrierReceiver: type);
        EmitArguments(call.Arguments, call.Parameters, call.ParameterTypes, writer, diagnostics, method);
        writer.Append(")");
    }

    internal static string? EmitAsyncReceiverCell(Expression receiver, IMistType type, object member, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(AsyncReceiverStorage.Location(receiver) is { } location)
        {
            var marks = LifetimeLowering.MarksAfter(receiver);
            var cell = new CSharpWriter();
            LifetimeLowering.Open(marks, cell);
            var unavailable = AsyncLentLocations.EmitCell(location, type, cell);
            LifetimeLowering.Close(marks, cell);
            if(unavailable is null)
            {
                writer.Append(receiver is ThisExpression && ReceiverSpelling.IsLent ? cell.ToString() : AsReceiverLoan(cell.ToString(), type, member));
            }

            if(unavailable is not null && UsesAsyncReceiverLoan(type)
                && EmitProjectedAsyncLoan(location, new AsyncLoanProjection(TypeNameEmitter.Closed(type), IsOptional: false), writer, diagnostics))
            {
                return null;
            }

            return unavailable is not null && EmitAsyncReceiverLoan(location, type, member, writer, diagnostics) ? null : unavailable;
        }

        if(UsesAsyncReceiverLoan(type) && IsSuspendingPlainSelection(receiver)
            && EmitProjectedAsyncLoan(receiver, new AsyncLoanProjection(TypeNameEmitter.Closed(type), IsOptional: false), writer, diagnostics))
        {
            return null;
        }

        if(AsyncReceiverStorage.CopyRefusal(receiver) is { } reason)
        {
            return reason;
        }

        writer.Append(AsReceiverLoan($"new {AsyncLentLocations.CellType(TypeNameEmitter.Emit(type))}(", type, member));
        EmitExpression(receiver, writer, diagnostics);
        writer.Append(")");
        return null;
    }

    private static bool IsBlockSibling(InvocationExpression call)
    {
        return call is { Receiver: MethodReferenceExpression, Method: { DeclaringBlock: { } block } method }
            && ExtensionCalls.Carrier(method) is not null
            && (method.Modifiers.IsStatic ? block.TypeParametersList.Count > 0 : ReferenceEquals(ReceiverSpelling.Extension, block) && block.Receiver is not null);
    }

    private static void EmitSiblingCall(InvocationExpression call, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var reference = (MethodReferenceExpression)call.Receiver;
        var method = call.Method!;
        var block = method.DeclaringBlock!;
        Expression receiver = method.Modifiers.IsStatic ? reference : new LocalReferenceExpression(call.Node, block.Receiver!);
        LifetimeLowering.Active.Restate(reference, receiver);
        var callee = new MemberAccessExpression(call.Node, receiver, method.Name, reference.Type, reference.TypeArguments);
        var arguments = reference.TypeArguments.Count == 0 && !method.Modifiers.IsStatic && method.ClosedBlock is not null
            ? ExtensionBlockEmitter.CallTypeArguments(method, [])
            : ([.. block.TypeParametersList, .. reference.TypeArguments], ExtensionBlockEmitter.CarrierTypeParameters(method, block));
        EmitCarrierCall(call, callee, ExtensionCalls.Carrier(method)!, writer, diagnostics, arguments);
    }

    private static bool EmitReceiverEntering(Expression receiver, IMistType? extended, CSharpWriter writer, DiagnosticBag diagnostics, string? bound = null)
    {
        using var viewed = ThroughAncestor(receiver, extended);

        if((EnteringBase(receiver.Type, extended) ?? UnknownUnions.Reading(receiver, extended)) is var (opening, closing))
        {
            writer.Append(opening);
            EmitSubExpression(receiver, PrefixPrecedence, writer, diagnostics);
            writer.Append(closing);
            return true;
        }

        writer.Append(bound is null ? "" : $"({bound})(");
        EmitExpression(receiver, writer, diagnostics);
        writer.Append(bound is null ? "" : ")");
        return false;
    }
}