using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    private static void RefuseConditionalLocation(InvocationExpression call, DiagnosticBag diagnostics)
    {
        if(call is { Receiver: MemberAccessExpression { IsConditional: true }, Method: { } method }
            && ExtensionCalls.Carrier(method) is not null && StructReceivers.ByLocation(method))
        {
            EmissionDiagnostics.Report(diagnostics, "conditional call lending its receiver by location", method.Name, call.Node);
        }
    }

    private static void EmitCarrierCall(
        InvocationExpression call, MemberAccessExpression callee, string carrier, CSharpWriter writer, DiagnosticBag diagnostics,
        (IReadOnlyList<IMistType>, IReadOnlyList<TypeParameter>?)? typeArguments = null)
    {
        var (arguments, parameters) = typeArguments ?? ExtensionBlockEmitter.CallTypeArguments(call.Method, callee.TypeArguments);
        var declaredName = call.Method!.Name;
        writer.Append($"{carrier}.{CalleeName(OverloadNames.Of(call.Method) ?? declaredName, arguments, parameters)}{EmitTypeArguments(arguments, parameters)}(");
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
                if(!EmitReceiverEntering(callee.Receiver, (call.Method.SourceDeclaration ?? call.Method).DeclaringBlock?.ResolvedReceiverType, writer, diagnostics)
                    && ExtensionCalls.NeedsNonNullReceiver(callee.Receiver.Type, call.Method))
                {
                    writer.Append("!");
                }
            }
        }

        EmitWitnesses(call, writer, diagnostics, afterReceiver: !call.Method.Modifiers.IsStatic, callee.Receiver.Type, declaredParameters);
        EmitArguments(call.Arguments, declaredParameters, call.ParameterTypes, writer, diagnostics, call.Method);
        writer.Append(")");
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

    private static bool EmitReceiverEntering(Expression receiver, IMistType? extended, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(EnteringBase(receiver.Type, extended) is var (opening, closing))
        {
            writer.Append(opening);
            EmitSubExpression(receiver, PrefixPrecedence, writer, diagnostics);
            writer.Append(closing);
            return true;
        }

        EmitExpression(receiver, writer, diagnostics);
        return false;
    }
}