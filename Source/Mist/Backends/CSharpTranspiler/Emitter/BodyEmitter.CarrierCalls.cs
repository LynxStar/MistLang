using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    private static void RefuseConditionalLocation(InvocationExpression call, DiagnosticBag diagnostics)
    {
        if(call is { Receiver: MemberAccessExpression { IsConditional: true }, Method: { } method }
            && ExtensionCalls.Carrier(method) is not null && StructReceivers.ByLocation(method) && AsyncLentLocations.AsyncBody(method) is null)
        {
            EmissionDiagnostics.Report(diagnostics, "conditional call lending its receiver by location", method.Name, call.Node);
        }
    }

    private static void EmitCarrierCall(
        InvocationExpression call, MemberAccessExpression callee, string carrier, CSharpWriter writer, DiagnosticBag diagnostics,
        (IReadOnlyList<IMistType>, IReadOnlyList<TypeParameter>?)? typeArguments = null)
    {
        var (arguments, parameters) = typeArguments ?? ExtensionBlockEmitter.CallTypeArguments(call.Method, callee.TypeArguments);
        writer.Append($"{carrier}.{CalleeName(call.Method!.Name, arguments, parameters)}{EmitTypeArguments(arguments, parameters)}(");
        var declaredParameters = call.Method.SourceDeclaration?.ParametersList ?? call.Method.ParametersList;
        if(!call.Method.Modifiers.IsStatic)
        {
            if(StructReceivers.ByLocation(call.Method))
            {
                writer.Append("ref ");
                EmitLocation(callee.Receiver, writer, diagnostics);
            }
            else
            {
                EmitExpression(callee.Receiver, writer, diagnostics);
                if(ExtensionCalls.NeedsNonNullReceiver(callee.Receiver.Type, call.Method))
                {
                    writer.Append("!");
                }
            }

            if(HasArguments(call.Arguments, declaredParameters)
                || DefaultWitnesses.MethodArguments(call.Method, callee.TypeArguments, callee.Receiver.Type, call.ContextTypes).Count > 0)
            {
                writer.Append(", ");
            }
        }

        EmitWitnesses(call, writer, diagnostics, callee.Receiver.Type);
        EmitArguments(call.Arguments, declaredParameters, call.ParameterTypes, writer, diagnostics, call.Method);
        writer.Append(")");
    }

    private static void EmitAsyncStructCall(InvocationExpression call, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var method = call.Method!;
        if(call.Receiver is MemberAccessExpression { IsConditional: true })
        {
            AsyncStructReceiver.RefuseConditional(call, writer, diagnostics);
            return;
        }

        var receiver = Operands.ReceiverOf(call);
        var type = receiver is null or ThisExpression
            ? ReceiverSpelling.CellOwner ?? RespelledGroups.OpenOwner(method.DeclaringType!)
            : receiver.Type;
        var typeArguments = call.Receiver switch
        {
            MemberAccessExpression access => access.TypeArguments,
            MethodReferenceExpression reference => reference.TypeArguments,
            _ => [],
        };
        var name = CollidingName(method, type) ?? method.Name;
        writer.Append($"{TypeNameEmitter.StaticOwner(type)}.{CalleeName(name, typeArguments, method.TypeParametersList)}{EmitTypeArguments(typeArguments, method.TypeParametersList)}(");
        receiver ??= new ThisExpression(call.Node, type);
        if(EmitAsyncReceiverCell(receiver, type, writer, diagnostics) is { } reason)
        {
            if(!RefStructs.Is(type))
            {
                AsyncLentLocations.Refuse(method, call.Node, reason, diagnostics);
            }

            writer.Append("default!)");
            return;
        }

        if(HasArguments(call.Arguments, call.Parameters) || DefaultWitnesses.MethodArguments(method, typeArguments, type, call.ContextTypes).Count > 0)
        {
            writer.Append(", ");
        }

        EmitWitnesses(call, writer, diagnostics, type);
        EmitArguments(call.Arguments, call.Parameters, call.ParameterTypes, writer, diagnostics, method);
        writer.Append(")");
    }

    internal static string? EmitAsyncReceiverCell(Expression receiver, IMistType type, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(AsyncReceiverStorage.Location(receiver) is { } location)
        {
            return AsyncLentLocations.EmitCell(location, type, writer);
        }

        if(AsyncReceiverStorage.CopyRefusal(receiver) is { } reason)
        {
            return reason;
        }

        writer.Append($"new {AsyncLentLocations.CellType(TypeNameEmitter.Emit(type))}(");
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
        var callee = new MemberAccessExpression(call.Node, receiver, method.Name, reference.Type, reference.TypeArguments);
        var arguments = reference.TypeArguments.Count == 0 && !method.Modifiers.IsStatic && method.ClosedBlock is not null
            ? ExtensionBlockEmitter.CallTypeArguments(method, [])
            : ([.. block.TypeParametersList, .. reference.TypeArguments], ExtensionBlockEmitter.CarrierTypeParameters(method, block));
        EmitCarrierCall(call, callee, ExtensionCalls.Carrier(method)!, writer, diagnostics, arguments);
    }
}