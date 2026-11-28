using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    private static bool EmitReceiverDrop(Expression expression, IReadOnlyList<(string Flag, bool Owned, string? Receiver)> marks, CSharpWriter writer)
    {
        if(expression is not InvocationExpression { Receiver: MethodReferenceExpression, Method: { } drop } || !ThisTiers.DropsReceiver(drop))
        {
            return false;
        }

        LifetimeLowering.Open(marks, writer);
        writer.Append(ReceiverSpelling.This);
        LifetimeLowering.Close(marks, writer);
        writer.Append($".{IdentifierSpelling.Of(drop.Name)}()");
        return true;
    }

    private static (string? Flag, string Release)? SpentReceiver(Method method, CSharpWriter writer)
    {
        return DropInsertion.ReleasedReceiver(method, LifetimeLowering.Active) is var (receiver, release)
            ? (release is LifetimeRelease.Guarded ? LifetimeLowering.Flag(receiver, owned: true, writer) : null, Released(LocalNames.Of(receiver), receiver.Type))
            : null;
    }
}