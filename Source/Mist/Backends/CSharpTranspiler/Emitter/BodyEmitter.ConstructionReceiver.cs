using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    [ThreadStatic]
    private static string? constructionReceiver;

    internal static string? ShareConstructionReceiver()
    {
        return constructionReceiver is null ? null : $"{ConstructionLowering.Runtime()}.State.Share(ref {constructionReceiver})";
    }

    private static IDisposable EnterConstructionReceiver(string? state)
    {
        var previous = constructionReceiver;
        constructionReceiver = state;
        return new ConstructionReceiverScope(previous);
    }

    private sealed class ConstructionReceiverScope(string? previous) : IDisposable
    {
        public void Dispose()
        {
            constructionReceiver = previous;
        }
    }

    private static string? ReceiverConstruction(InvocationExpression invocation, DiagnosticBag diagnostics)
    {
        if(invocation.Receiver is MethodReferenceExpression)
        {
            return constructionReceiver;
        }

        return invocation.Receiver is MemberAccessExpression { Receiver: var receiver }
            && (IsPlainRead(receiver) || receiver is ThisExpression)
                ? ConstructionFlag(receiver, RenderLocation(receiver, diagnostics))
                : null;
    }

    internal static IDisposable DeclareConstructionReceiver(ConcreteType owner, string initial, bool initializeFields, CSharpWriter writer)
    {
        var state = TemporaryName();
        var runtime = ConstructionLowering.Runtime();
        writer.WriteLine($"{runtime}.State {state} = {initial};");
        if(initializeFields)
        {
            foreach(var key in InstanceStorage.Of(owner).Where(slot => slot.Initializer is not null).Select(StructFieldInitializers.StateKey).OfType<string>())
            {
                writer.WriteLine($"{runtime}.State.Field(ref {state}, {key}) = true;");
            }
        }

        return EnterConstructionReceiver(state);
    }

    internal static void EmitConstructionReceiver(
        ConcreteType owner, string call, string initial, bool initializeFields, CSharpWriter writer, Action<string> emit)
    {
        using var receiver = DeclareConstructionReceiver(owner, initial, initializeFields, writer);
        var state = constructionReceiver!;
        writer.WriteLine("try");
        using(writer.Block())
        {
            emit(state);
        }

        writer.WriteLine("finally");
        using(writer.Block())
        {
            writer.WriteLine($"{call}.Returned({state});");
        }
    }
}