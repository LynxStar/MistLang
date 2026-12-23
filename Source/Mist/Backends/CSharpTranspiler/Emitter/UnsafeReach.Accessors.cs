using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal sealed partial class UnsafeReach
{
    public static bool RefusesNative(Expression target)
    {
        return current is { } reach && reach.IsUnreached(target);
    }

    public static string? Promoted(Expression target, PropertyAccessor accessor, string name, bool isSetter, AsyncAccessorReceiver? carried)
    {
        if(current is not { } reach || AsyncAccessors.Member(target) is not { } member)
        {
            return null;
        }

        var (declaring, modifiers) = member is Property property ? (property.DeclaringType!, property.Modifiers) : (((Indexer)member).DeclaringType!, ((Indexer)member).Modifiers);
        var receiverType = AsyncAccessorReceiver.ExplicitReceiver(target) is { } written and not ThisExpression ? written.Type : reach.receiver;
        var level = AccessorAccess.Level(accessor, modifiers.Accessibility, carried?.Owner ?? declaring, member);
        if(reach.Reaches(level, modifiers.IsStatic, declaring, receiverType))
        {
            return null;
        }

        var called = reach.accessors.Promoted(member, accessor, Owner(declaring, modifiers.IsStatic, receiverType, reach.result), name, isSetter, carried);
        return $"{called}({(modifiers.IsStatic || carried is not null ? Leading(declaring, isStatic: true, null) : "")}";
    }

    public static string? StoredLater(AssignmentExpression assignment, DiagnosticBag diagnostics)
    {
        if(current is not { } reach || !reach.StoresLater(assignment))
        {
            return null;
        }

        var value = new CSharpWriter();
        BodyEmitter.EmitEntering(assignment.Value, assignment.Target.Type, value, diagnostics);
        return reach.Stored(assignment.Target, value.ToString(), diagnostics);
    }

    public static string? StoredLater(CompoundAssignmentExpression compound, Func<string, string> operate, DiagnosticBag diagnostics)
    {
        return current is { } reach && reach.StoresLater(compound)
            ? reach.Stored(compound.Target, operate(BodyEmitter.RenderAt(compound.Target, BodyEmitter.PostfixPrecedence, diagnostics)), diagnostics)
            : null;
    }

    /// <summary>
    /// Whether an assignment awaits its value first and then stores it through a lambda. A promoted accessor, operator or
    /// constructor in the value cannot complete by blocking, which is what <see cref="SuspendsWithinAccess"/> falls back on.
    /// </summary>
    private bool StoresLater(AssignmentExpression assignment)
    {
        return !assignment.IsCoalescing && IsLocated(assignment.Target) && RequiresAwait(assignment.Value) && IsPlainStore(assignment.Target)
            && !LifetimeLowering.Active.Replaces(assignment, out _);
    }

    private bool StoresLater(CompoundAssignmentExpression compound)
    {
        return compound.IncrementForm == IncrementForm.None && !BodyEmitter.IsFlagChange(compound) && !AsyncAccessors.UsesStorage(compound.Target)
            && (IsLocated(compound.Target) || IsUnreached(compound.Target)) && RequiresAwait(compound.Value) && IsPlainStore(compound.Target)
            && (IsFixed(compound.Target) || compound.Target is MemberAccessExpression { Receiver: LocalReferenceExpression });
    }

    private static bool RequiresAwait(Expression value)
    {
        return AsyncCallGraph.OwnNodes(value).OfType<Expression>().Any(AsyncPromotion.RequiresSpecialAwait);
    }

    private bool IsPlainStore(Expression target)
    {
        return (IsFixed(target) ? !TypeNameEmitter.IsValueKind(receiver)
                : target is MemberAccessExpression { IsConditional: false, Receiver: var holder } && !TypeNameEmitter.IsValueKind(holder.Type))
            && !BodyEmitter.StoresThroughState(target);
    }

    private static bool IsFixed(Expression target)
    {
        return target switch
        {
            FieldReferenceExpression or PropertyReferenceExpression => true,
            MemberAccessExpression { IsConditional: false, Receiver: var holder } => holder is ThisExpression or TypeReferenceExpression
                || (TypeNameEmitter.IsValueKind(holder.Type) && IsFixed(holder)),
            _ => false,
        };
    }

    private string Stored(Expression target, string value, DiagnosticBag diagnostics)
    {
        var (holder, holderType, slot) = ("(object?)null", "object?", target);
        if(!IsFixed(target) && target is MemberAccessExpression access)
        {
            var held = new LocalReferenceExpression(access.Receiver.Node, new LocalVariable("__t", access.Receiver.Type));
            holder = BodyEmitter.Render(access.Receiver, diagnostics);
            holderType = TypeNameEmitter.Emit(access.Receiver.Type);
            slot = new MemberAccessExpression(access.Node, held, access.MemberName, access.Type, member: access.Member);
        }

        var stored = new LocalReferenceExpression(target.Node, new LocalVariable("__v", target.Type));
        var store = BodyEmitter.Render(new AssignmentExpression(target.Node, slot, stored, target.Type), diagnostics);
        return $"{Assigned()}<{holderType}, {TypeNameEmitter.Emit(target.Type)}>({holder}, {value}, (__t, __v) => {store})";
    }
}