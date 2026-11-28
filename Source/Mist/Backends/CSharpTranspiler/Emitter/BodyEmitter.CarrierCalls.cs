using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    private static void EmitCarrierCall(
        InvocationExpression call, MemberAccessExpression callee, string carrier, CSharpWriter writer, DiagnosticBag diagnostics,
        (IReadOnlyList<IMistType>, IReadOnlyList<TypeParameter>?)? typeArguments = null, string? handed = null)
    {
        var (arguments, parameters) = typeArguments ?? ExtensionBlockEmitter.CallTypeArguments(call.Method, callee.TypeArguments);
        writer.Append($"{carrier}.{CalleeName(call.Method!.Name, arguments, parameters)}{EmitTypeArguments(arguments, parameters)}(");
        if(!call.Method.Modifiers.IsStatic)
        {
            if(handed is not null)
            {
                writer.Append(handed);
            }
            else if(StructReceivers.ByLocation(call.Method))
            {
                EmitLocation(callee.Receiver, writer, diagnostics);
            }
            else
            {
                EmitExpression(callee.Receiver, writer, diagnostics);
            }

            if(ExtensionCalls.NeedsNonNullReceiver(callee.Receiver.Type, call.Method))
            {
                writer.Append("!");
            }

            if(HasArguments(call.Arguments, call.Method.ParametersList)
                || DefaultWitnesses.MethodArguments(call.Method, callee.TypeArguments, callee.Receiver.Type, call.ContextTypes).Count > 0)
            {
                writer.Append(", ");
            }
        }

        EmitWitnesses(call, writer, diagnostics);
        EmitArguments(call.Arguments, call.Method.ParametersList, call.ParameterTypes, writer, diagnostics, call.Method);
        writer.Append(")");
    }

    /// <summary>
    /// A bare call of a sibling in an extension block: C# resolves no extension member through an implicit receiver, and infers
    /// no block type parameter for a static carrier, which has no receiver to infer it from. So the call names the carrier, hands
    /// an instance sibling the block's receiver as a call through that receiver would, and spells the block's type parameters
    /// for a static one.
    /// </summary>
    private static bool IsBlockSibling(InvocationExpression call)
    {
        return call is { Receiver: MethodReferenceExpression, Method: { DeclaringBlock: { } block } method } && ExtensionCalls.Carrier(method) is not null
            && (method.Modifiers.IsStatic ? block.TypeParametersList.Count > 0 : CellEmitter.ExtensionReceiver is not null);
    }

    private static void EmitSiblingCall(InvocationExpression call, CSharpWriter writer, DiagnosticBag diagnostics, string? handed = null)
    {
        var reference = (MethodReferenceExpression)call.Receiver;
        var method = call.Method!;
        var block = method.DeclaringBlock!;
        Expression receiver = CellEmitter.ExtensionReceiver is { } self ? new LocalReferenceExpression(call.Node, self) : reference;
        var callee = new MemberAccessExpression(call.Node, receiver, method.Name, reference.Type, reference.TypeArguments);
        var arguments = reference.TypeArguments.Count == 0 && !method.Modifiers.IsStatic ? ExtensionBlockEmitter.CallTypeArguments(method, [])
            : ([.. block.TypeParametersList, .. reference.TypeArguments], ExtensionBlockEmitter.CarrierTypeParameters(method, block));
        EmitCarrierCall(call, callee, ExtensionCalls.Carrier(method)!, writer, diagnostics, arguments, handed);
    }
}