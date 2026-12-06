using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Refinements;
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
/// everywhere but as the receiver of its own members, which is how a struct local behaves. Lent by location, a
/// field reached through the base is the reference the base answers for it, and the binding itself is its own
/// variable seen as the object the parameter's place holds, so a write through either lands where it did on a
/// carrier type.
/// </summary>
internal static partial class BodyEmitter
{
    [ThreadStatic]
    private static Expression? bare;

    [ThreadStatic]
    private static HashSet<Expression>? located;

    private static IDisposable? LocatingThroughBase(Expression argument)
    {
        var path = LocatedPath(argument);

        if(path is null)
        {
            return null;
        }

        located ??= new HashSet<Expression>(ReferenceEqualityComparer.Instance);
        return located.Add(path) ? new LocatedScope(path) : null;
    }

    private static Expression? LocatedPath(Expression argument)
    {
        var top = Unlocated(argument);

        if(top is LocalReferenceExpression { Local: var local } && SlotBases.Binds(local))
        {
            return top;
        }

        for(var step = top; step is MemberAccessExpression { Member: FieldResult } access; step = Unlocated(access.Receiver))
        {
            if(SlotBases.Locates(access) is not null)
            {
                return access;
            }

            if(!OwnedTypes.IsValue(Requirement.Unrefined(access.Receiver.Type)))
            {
                return null;
            }
        }

        return null;
    }

    private static Expression Unlocated(Expression expression)
    {
        while(true)
        {
            var next = expression switch
            {
                CloneExpression clone when CloneDemand.IsSkipped(clone) => clone.Source,
                _ => SameValueConversion(expression) ?? Operands.Unwrapped(expression),
            };

            if(ReferenceEquals(next, expression))
            {
                return expression;
            }

            expression = next;
        }
    }

    private sealed class LocatedScope(Expression path) : IDisposable
    {
        public void Dispose()
        {
            _ = located?.Remove(path);
        }
    }

    private static bool IsLocated(Expression expression)
    {
        return located?.Contains(expression) == true;
    }

    private static void EmitLocatedThroughBase(Expression expression, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(expression is LocalReferenceExpression { Local: var local } && SlotBases.Answered(local.Type) is { } bound)
        {
            writer.Append($"System.Runtime.CompilerServices.Unsafe.As<{SlotBases.Spelled(bound)}, object>(ref {LocalNames.Of(local)})");
            return;
        }

        var access = (MemberAccessExpression)expression;
        writer.Append($"(({SlotBases.Spelled(SlotBases.Answered(access.Receiver.Type)!)})(object)");
        EmitBaseReceiver(access.Receiver, writer, diagnostics);
        writer.Append($").{SlotBases.Reference(SlotBases.Locates(access)!)}()");
    }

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