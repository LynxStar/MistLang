using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    private static bool EmitReceiverDrop(Expression expression, IReadOnlyList<(string Flag, bool Owned, string? Receiver)> marks, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(expression is not InvocationExpression { Receiver: MethodReferenceExpression reference, Method: { } callee } invocation
            || !(ThisTiers.DropsReceiver(callee) || LocalLifetimes.ConsumesReceiver(invocation)))
        {
            return false;
        }

        var handing = new CSharpWriter();
        LifetimeLowering.Open(marks, handing);
        handing.Append(CellEmitter.ExtensionReceiver is { } receiver && !ReceiverSpelling.Carries ? CellEmitter.Read(receiver) : ReceiverSpelling.This);
        LifetimeLowering.Close(marks, handing);
        var handed = handing.ToString();

        if(IsBlockSibling(invocation))
        {
            EmitSiblingCall(invocation, writer, diagnostics, handed);
            return true;
        }

        if(ThisTiers.DropsReceiver(callee))
        {
            writer.Append($"{handed}.{IdentifierSpelling.Of(callee.Name)}()");
            return true;
        }

        var qualifier = ReceiverSpelling.Qualifier(callee.DeclaringType, isStatic: false);
        var name = Render(reference, diagnostics);
        writer.Append(name.StartsWith('(') ? name.Replace($"){ReceiverSpelling.This})", $"){handed})", StringComparison.Ordinal)
            : $"{handed}.{name[(name.StartsWith(qualifier, StringComparison.Ordinal) ? qualifier.Length : 0)..]}");
        writer.Append("(");
        EmitWitnesses(invocation, writer, diagnostics);
        EmitArguments(invocation.Arguments, invocation.Parameters, invocation.ParameterTypes, writer, diagnostics, invocation.Method);
        writer.Append(")");
        return true;
    }

    private static (string? Flag, string Release)? SpentReceiver(Method method, CSharpWriter writer)
    {
        return DropInsertion.ReleasedReceiver(method, LifetimeLowering.Active) is var (receiver, release)
            ? (release is LifetimeRelease.Guarded ? LifetimeLowering.Flag(receiver, owned: true, writer) : null, Released(LocalNames.Of(receiver), receiver.Type))
            : null;
    }
}