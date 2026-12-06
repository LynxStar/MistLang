using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

/// <summary>
/// A member reached through a closing <see cref="SlotBases"/> answers is dispatched on the object, whose
/// carrier type the program cannot name. The call's result and a read are cast back to the type Mist gave
/// them, as when the receiver had a type, so nothing downstream is dispatched on the object too; a written
/// location and a discarded call stay bare, as C# requires. A lambda or method group passed into a call
/// dispatched on the object takes the delegate type its parameter names, which is the one form C# lets such
/// a call take. A value entering a place of another type, such as an abstract its class implements, is cast
/// there through object, since C# converts the base to nothing else. A struct binding is read as a copy
/// everywhere but as the receiver of its own members, which is how a struct local behaves.
/// </summary>
internal static partial class BodyEmitter
{
    [ThreadStatic]
    private static Expression? bare;

    private static IDisposable Bare(Expression expression)
    {
        return new BareScope(expression);
    }

    private sealed class BareScope : IDisposable
    {
        private readonly Expression? previous;

        public BareScope(Expression expression)
        {
            previous = bare;
            bare = expression;
        }

        public void Dispose()
        {
            bare = previous;
        }
    }

    private static bool ReachedThroughBase(MemberAccessExpression access)
    {
        return access.Receiver is not TypeReferenceExpression && SlotBases.Answered(access.Receiver.Type) is not null;
    }

    private static void EmitBaseReceiver(Expression receiver, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(receiver is LocalReferenceExpression local && SlotBases.Copies(local.Local))
        {
            writer.Append(LocalNames.Of(local.Local));
            return;
        }

        EmitSubExpression(receiver, PrefixPrecedence, writer, diagnostics);
    }

    private static bool DispatchesOnObject(InvocationExpression invocation)
    {
        return invocation.Receiver is MemberAccessExpression { Receiver: not TypeReferenceExpression } callee
            && (ReachedThroughBase(callee)
                || (Unaliased(TypeNameEmitter.Closed(callee.Receiver.Type)) is ConstructedType closing
                    && TypeNameEmitter.ContainsUnknown(closing)
                    && TypeNameEmitter.Emit(closing) == "dynamic"));
    }

    private static bool PassesDelegate(Expression argument)
    {
        return argument is LambdaExpression or FunctionReferenceExpression or MethodReferenceExpression;
    }

    private static string? CallResultCast(InvocationExpression invocation)
    {
        return !ReferenceEquals(bare, invocation) && invocation.Receiver is MemberAccessExpression callee && ReachedThroughBase(callee)
            ? ResultCast(invocation.Type)
            : null;
    }

    private static string? ReadCast(MemberAccessExpression access)
    {
        return !ReferenceEquals(bare, access) && access.Member is FieldResult or PropertyResult && ReachedThroughBase(access)
            && InstanceSlotReads.Through(access) is null
                ? ResultCast(access.Type)
                : null;
    }

    private static string? IndexedThroughBase(IndexExpression access)
    {
        return ReferenceEquals(bare, access) ? null : ResultCast(access.Type);
    }

    private static string? BaseEntering(Expression value, IMistType? slot)
    {
        return slot is not null && SlotBases.Answered(value.Type) is not null && SlotBases.Answered(slot) is null
            && ResultCast(slot) is { } spelled && spelled != "object"
                ? spelled
                : null;
    }

    private static string? ResultCast(IMistType? type)
    {
        if(type is null || TypeNameEmitter.ContainsUnknown(TypeNameEmitter.Closed(type)))
        {
            return null;
        }

        var spelled = TypeNameEmitter.Emit(type);
        return spelled is "void" or "dynamic" || spelled.Contains("dynamic", StringComparison.Ordinal) || OptionalUnion.IsVoid(type) ? null : spelled;
    }
}