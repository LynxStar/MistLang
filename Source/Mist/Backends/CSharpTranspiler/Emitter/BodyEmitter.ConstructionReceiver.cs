using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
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

    internal static void EmitConstructionReceiver(
        ConcreteType owner, string call, string initial, bool initializeFields, CSharpWriter writer, Action<string> emit)
    {
        var state = TemporaryName();
        var runtime = ConstructionLowering.Runtime();
        using var receiver = EnterConstructionReceiver(state);
        writer.WriteLine($"{runtime}.State {state} = {initial};");
        if(initializeFields)
        {
            foreach(var field in owner.FieldsList.Where(field => !field.Modifiers.IsStatic
                && field.Initializer is not null && ConstructionLowering.Carries(field.Type)))
            {
                writer.WriteLine($"{runtime}.State.Field(ref {state}, {ConstructionLowering.FieldKey(field)}) = true;");
            }
        }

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