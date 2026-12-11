using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramModel;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

/// <summary>
/// A member reached through a closing <see cref="SlotBases"/> answers is reached statically: on the base, by the
/// forwarder <see cref="BaseMembers"/> gives it, or on the type the declaration inherits it from. The receiver is
/// cast there through object, so a struct the receiver holds boxed is reached in its own box rather than a copy. A
/// value entering a place of another type, such as an abstract its class implements, is cast there through object
/// too, since C# converts the base to nothing else. A struct binding is read as a copy everywhere but as the
/// receiver of its own members and where it is lent by location, which is how a struct local behaves.
/// </summary>
internal static partial class BodyEmitter
{
    [ThreadStatic]
    private static HashSet<Expression>? located;

    private static Reach? Based(object node)
    {
        return BaseMembers.Of(node) is { } reach && SlotBases.Has((MemberType)reach.Closing.Definition) ? reach : null;
    }

    private static void EmitReachedCallee(InvocationExpression invocation, MemberAccessExpression callee, Reach reach, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var (arguments, parameters) = ExtensionBlockEmitter.CallTypeArguments(invocation.Method, callee.TypeArguments);
        EmitReachReceiver(callee.Receiver, reach, writer, diagnostics);
        writer.Append(callee.IsConditional ? "?." : ".");
        writer.Append(BaseMembers.Owner(reach) is null
            ? SlotBases.Forwarder((MemberType)reach.Closing.Definition, reach.Member)
            : CalleeName(invocation.Method!.Name, arguments, parameters));
        writer.Append(EmitTypeArguments(arguments, parameters));
    }

    private static void EmitReachedMember(
        MemberAccessExpression access, Reach reach, (IReadOnlyList<IMistType> Arguments, IReadOnlyList<TypeParameter>? Parameters) typeArguments,
        string? memberName, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        EmitReachReceiver(access.Receiver, reach, writer, diagnostics);
        writer.Append(access.IsConditional ? "?." : ".");

        if(BaseMembers.Owner(reach) is not null)
        {
            writer.Append(CalleeName(memberName ?? access.MemberName, typeArguments.Arguments, typeArguments.Parameters));
            writer.Append(EmitTypeArguments(typeArguments.Arguments, typeArguments.Parameters));
            return;
        }

        var forwarder = SlotBases.Forwarder((MemberType)reach.Closing.Definition, reach.Member);
        writer.Append(forwarder.StartsWith("__Ref_", StringComparison.Ordinal) ? $"{forwarder}()" : forwarder);
    }

    private static void EmitReachReceiver(Expression receiver, Reach reach, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var owner = BaseMembers.Owner(reach);

        if(owner is null && receiver is LocalReferenceExpression { Local: var local } && SlotBases.Binds(local) && !SlotBases.Holds(local))
        {
            writer.Append(LocalNames.Of(local));
            return;
        }

        writer.Append($"(({(owner is null ? SlotBases.Spelled(reach.Closing) : TypeNameEmitter.Emit(owner))})(object)");
        EmitBaseReceiver(receiver, writer, diagnostics);
        writer.Append(")");
    }

    private static void EmitBaseReceiver(Expression receiver, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(receiver is LocalReferenceExpression local && SlotBases.Copies(local.Local))
        {
            writer.Append(LocalNames.Of(local.Local));
            return;
        }

        using var element = LocatingElement(receiver);
        EmitSubExpression(receiver, PrefixPrecedence, writer, diagnostics);
    }

    /// <summary>
    /// Whether an element read holds a struct boxed as its base, which is read as a copy wherever it is not a location, as
    /// a local holding one is.
    /// </summary>
    private static bool CopiesElement(IndexExpression element)
    {
        return SlotBases.Answered(element.Type) is { } based && SlotBases.IsCopied(based) && Based(element) is null;
    }

    private static IDisposable? LocatingElement(Expression target)
    {
        if(target is not IndexExpression element || !CopiesElement(element))
        {
            return null;
        }

        located ??= new HashSet<Expression>(ReferenceEqualityComparer.Instance);
        return located.Add(element) ? new LocatedScope(element) : null;
    }

    private static string Copied(LocalReferenceExpression reference)
    {
        var name = LocalNames.Of(reference.Local);

        if(SlotBases.Binds(reference.Local))
        {
            return SlotBases.Holds(reference.Local) && SlotBases.Answered(reference.Local.Type) is { } held
                ? $"(({SlotBases.Spelled(held)}){name}).{SlotBases.Copy}"
                : $"{name}.{SlotBases.Copy}";
        }

        // Cast through object, since a cast from a local spelled dynamic would bind at run time.
        var based = SlotBases.Answered(reference.Local.Type)!;
        return TypeNameEmitter.Emit(reference.Local.Type) == SlotBases.Spelled(based)
            ? $"{name}.{SlotBases.Copy}"
            : $"(({SlotBases.Spelled(based)})(object){name}).{SlotBases.Copy}";
    }

    /// <summary>The binding a test bound, as its comparisons read it.</summary>
    private static string BoundRead(TypeTestPattern typeTest, string bound)
    {
        return typeTest.Binding is { } binding && SlotBases.Holds(binding) && SlotBases.Answered(typeTest.NarrowedType) is { } based
            ? $"(({SlotBases.Spelled(based)}){bound})"
            : bound;
    }

    private static IDisposable? LocatingThroughBase(Expression argument)
    {
        if(Unlocated(argument) is IndexExpression element)
        {
            return LocatingElement(element);
        }

        if(Unlocated(argument) is not LocalReferenceExpression { Local: var local } top || !SlotBases.Copies(local))
        {
            return null;
        }

        located ??= new HashSet<Expression>(ReferenceEqualityComparer.Instance);
        return located.Add(top) ? new LocatedScope(top) : null;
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

    private static string? BaseEntering(Expression value, IMistType? slot)
    {
        return slot is not null && SlotBases.Answered(value.Type) is not null && SlotBases.Answered(slot) is null
            && Entered(slot) is { } spelled && spelled != "object"
                ? spelled
                : null;
    }

    private static string? Entered(IMistType type)
    {
        if(TypeNameEmitter.ContainsUnknown(TypeNameEmitter.Closed(type)))
        {
            return null;
        }

        var spelled = TypeNameEmitter.Emit(type);
        return spelled is "void" or "dynamic" || spelled.Contains("dynamic", StringComparison.Ordinal) || OptionalUnion.IsVoid(type) ? null : spelled;
    }
}