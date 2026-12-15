using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    internal static bool NeedsConditionalBranch(InvocationExpression call)
    {
        return call.Receiver is MemberAccessExpression { IsConditional: true }
            && (CompletesPromoted(call) || BindsCallOperands(call)
                || GenericReadonlyLoan.ReturnsLoan(call.Method) || RoutesExtensionReceiver(call)
                || Unconsumed(call).Any(Evaluates));
    }

    private static bool RoutesExtensionReceiver(InvocationExpression call)
    {
        return call.Method is { ClosedBlock: not null } method && ExtensionCalls.Carrier(method) is not null
            && !StructReceivers.ByLocation(method)
            && CallTypeArguments(call) is var (_, parameters, _) && parameters.Any(SlotRoutes.IsValueRouted);
    }

    internal static void EmitConditionalBranch(
        InvocationExpression call, CSharpWriter writer, DiagnosticBag diagnostics, string? lead = null, IMistType? slot = null)
    {
        if(AsyncStructReceiver.NeedsCell(call.Method))
        {
            AsyncStructReceiver.RefuseConditional(call, writer, diagnostics);
            return;
        }

        var receiver = ((MemberAccessExpression)call.Receiver).Receiver;
        using var hoisted = EmitHoisted(receiver, writer, diagnostics);
        var (present, test) = PresentCall(call, diagnostics);
        writer.WriteLine($"if ({test})");
        using(writer.Block())
        {
            EmitSequenced(present, lead, writer, diagnostics, slot: slot);
        }
    }

    private static void EmitConditionalValue(InvocationExpression call, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(AsyncStructReceiver.NeedsCell(call.Method))
        {
            AsyncStructReceiver.RefuseConditional(call, writer, diagnostics);
            return;
        }

        var (present, test) = PresentCall(call, diagnostics);
        writer.Append($"({test} ? ");
        EmitExpression(present, writer, diagnostics);
        writer.Append($" : default({TypeNameEmitter.Emit(call.Type)}))");
    }

    private static (InvocationExpression Call, string Test) PresentCall(InvocationExpression call, DiagnosticBag diagnostics)
    {
        var access = (MemberAccessExpression)call.Receiver;
        var name = TemporaryName();
        var local = new LocalVariable(name, OptionalUnion.InnerType(access.Receiver.Type) ?? access.Receiver.Type);
        var target = new MemberAccessExpression(access.Node,
            new LocalReferenceExpression(access.Receiver.Node, local), access.MemberName, access.Type,
            access.TypeArguments, member: access.Member)
        {
            BoundReceiverType = access.BoundReceiverType,
            Captures = access.Captures,
        };
        var invocation = new InvocationExpression(call.Node, target, call.Arguments,
            OptionalUnion.InnerType(call.Type) ?? call.Type, call.Method, call.ParameterTypes)
        {
            ReceiverPath = call.ReceiverPath,
            Captures = call.Captures,
            CatchAdapter = call.CatchAdapter,
            DefaultClosing = call.DefaultClosing,
            ContextTypes = call.ContextTypes,
            InAsyncContext = call.InAsyncContext,
            InvokeMethod = call.InvokeMethod,
            IsImplicit = call.IsImplicit,
            WrittenRef = call.WrittenRef,
        };
        return (invocation, $"{RenderAt(access.Receiver, RelationalPrecedence, diagnostics)} is {{ }} {name}");
    }
}