using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model.Expressions;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    private static bool EmitConstrainedConstructionCallee(InvocationExpression invocation, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(ConstructionDispatch.Owner(invocation) is not { } owner
            || invocation is not { Receiver: MemberAccessExpression access, Method: { } method })
        {
            return false;
        }

        var receiver = access.Receiver;
        var typeArguments = ExtensionBlockEmitter.CallTypeArguments(method, access.TypeArguments);
        var arguments = EmitTypeArguments(typeArguments.Arguments, typeArguments.Parameters);
        if(arguments.Length > 0)
        {
            arguments = $"<{TypeNameEmitter.Emit(receiver.Type)}, {arguments[1..]}";
        }

        writer.Append($"{TypeNameEmitter.EmitUnannotated(owner)}.{ConstructionDispatch.Name(method)}{arguments}(");
        if(IsDirectLocation(receiver) && ReadonlyStorage.Of(receiver, member: null, FlowGraphs.Shared.Clones) is null
            && !IsReadonlyReceiverElement(receiver))
        {
            EmitConstrainedLocation(receiver, !blockingAwaits && invocation.Arguments.Any(ContainsAwait), writer, diagnostics);
        }
        else
        {
            var saved = TemporaryName();
            var cell = TypeNames.Of("System.Runtime.CompilerServices.StrongBox");
            writer.Append("ref (");
            EmitConstructionValue(receiver, receiver.Type, writer, diagnostics);
            writer.Append($" is var {saved} ? new {cell}<{TypeNameEmitter.Emit(receiver.Type)}>({saved}.Value) : null!).Value!, "
                + $"{saved}.Value, {saved}.Constructed");
        }

        return true;
    }

    private static void EmitConstrainedLocation(Expression receiver, bool suspends, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var runtime = ConstructionLowering.Runtime();
        var storage = RenderLocation(receiver, diagnostics);
        if(suspends && ResumableLocationRoot(receiver) is { } root && StaticLocationField(root) is null)
        {
            EmitResumableConstrainedLocation(receiver, root, writer, diagnostics);
            return;
        }

        if(suspends || receiver is LocalReferenceExpression)
        {
            var flag = ConstructionFlag(receiver, storage);
            var state = ShareAccessorReceiver(flag) ?? "true";
            writer.Append($"ref {storage}, {runtime}.CaptureReference({storage}), {state}");
            return;
        }

        var location = ConstructedLocation(receiver, storage, diagnostics);
        var captured = TemporaryName();
        var constructed = TemporaryName();
        writer.Append($"ref {runtime}.Constrained({location ?? $"ref {storage}"}, out var {captured}, out var {constructed}), {captured}, {constructed}");
    }

    private static void EmitResumableConstrainedLocation(Expression receiver, Expression root, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var saved = CaptureLocationRoot(root, readOnly: false, diagnostics);
        var capture = TemporaryName();
        var binding = $"{saved.Value} is var {capture}";
        var first = root is IndexExpression
            ? $"({binding} ? {capture}.Array : null!)[{capture}.Index]"
            : $"({binding} ? {capture} : null!)";
        // Keep the first argument a field or array location so C# can recreate its address after suspension.
        using(var bound = new BoundCallScope(new() { [saved.Operand] = first }))
        {
            writer.Append($"ref {RenderLocation(receiver, diagnostics)}, ");
        }

        using(var bound = new BoundCallScope(new() { [saved.Operand] = saved.Access(capture) }))
        {
            var runtime = ConstructionLowering.Runtime();
            var storage = RenderLocation(receiver, diagnostics);
            var location = ConstructedLocation(receiver, storage, diagnostics, root as IndexExpression, capture);
            var state = location is null ? "true" : $"{runtime}.State.Share(ref ({location}).Constructed)";
            writer.Append($"{runtime}.CaptureReference({storage}), {state}");
        }
    }
}