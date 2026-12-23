using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal sealed partial class UnsafeReach
{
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

    private Entries WrittenLater(NewExpression creation, string target)
    {
        var helper = accessors.Helper("Written", name =>
        [
            $"private static __TTarget {name}<__TTarget, __T>(__TTarget target, __T value, {TypeNames.Of("System.Func")}<__TTarget, __T, __TTarget> write)",
            "{",
            "    return write(target, value);",
            "}",
        ]);
        var created = TypeNameEmitter.Emit(creation.Type);
        var calls = creation.Initializer.Reverse()
            .Select(entry => $"{helper}<{created}, {TypeNameEmitter.Emit(BodyEmitter.InitializedSlot(entry) ?? entry.Value.Type)}>(");
        return new Entries(string.Concat(calls), target, "", entry => $", ({target}, __v) => {{ {entry} return {target}; }})", "", Value: "__v");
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
        return $"{Assigned(inPlace: false)}<{holderType}, object?, {TypeNameEmitter.Emit(target.Type)}>({holder}, null, {value}, (__t, __k, __v) => {store})";
    }
}