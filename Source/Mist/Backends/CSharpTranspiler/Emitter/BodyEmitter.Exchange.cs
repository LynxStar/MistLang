using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    private static void EmitSwap(SwapExpression swap, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(PackedSwap(swap, diagnostics) is { } packed)
        {
            writer.Append(packed);
            return;
        }

        var left = RenderLocation(swap.Left, diagnostics);
        var right = RenderLocation(swap.Right, diagnostics);
        var leftState = ConstructedLocation(swap.Left, left, diagnostics);
        var rightState = ConstructedLocation(swap.Right, right, diagnostics);
        if(leftState is not null || rightState is not null)
        {
            writer.Append($"{ConstructionLowering.Runtime()}.Swap({leftState ?? $"ref {left}"}, {rightState ?? $"ref {right}"})");
            return;
        }

        var storage = RebindsCapturedStorage(swap.Left) || RebindsCapturedStorage(swap.Right)
            ? CapturedReceivers.BoxType(swap.Left.Type)
            : null;
        writer.Append(ExchangeLowering.Swap(left, right, storage));
    }

    private static void EmitReplace(ReplaceExpression replace, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(PackedReplacement(replace, diagnostics) is { } packed)
        {
            writer.Append(packed);
            return;
        }

        if(TryEmitConstructedReplacement(replace, writer, diagnostics))
        {
            writer.Append(".Value");
            return;
        }

        var slot = RenderLocation(replace.Slot, diagnostics);
        var slotType = AnonymousReach.Mentions(replace.Slot.Type) ? null : TypeNameEmitter.Emit(replace.Slot.Type);
        var storage = RebindsCapturedStorage(replace.Slot) ? CapturedReceivers.BoxType(replace.Slot.Type) : null;
        writer.Append(ExchangeLowering.Replace(slot, ReplacementValue(replace, diagnostics), slotType, storage));
    }

    [ThreadStatic]
    private static bool inReplacementValue;

    private static string ReplacementValue(ReplaceExpression replace, DiagnosticBag diagnostics)
    {
        var value = new CSharpWriter();
        if(replace is { IsTake: true, Value: DefaultExpression fill } && DefaultSynthesis.StorageZero(fill.Type) is { } zero)
        {
            value.Append(zero);
        }
        else
        {
            var outer = inReplacementValue;
            inReplacementValue = true;
            try
            {
                EmitEntering(replace.Value, replace.Slot.Type, value, diagnostics);
            }
            finally
            {
                inReplacementValue = outer;
            }
        }

        return value.ToString();
    }

    private static void EmitReplacingAssignment(AssignmentExpression assignment, object? owner, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var target = assignment.Target;
        string? test = null;
        if(target is MemberAccessExpression { IsConditional: true, Member: FieldResult field, BoundReceiverType: { } receiverType } conditional)
        {
            var captured = TemporaryName();
            test = $"{RenderAt(conditional.Receiver, RelationalPrecedence, diagnostics)} is {{ }} {captured}";
            var type = TypeSubstitution.ForMember(receiverType as ConstructedType, field, interner: null).Apply(field.Field.Type, interner: null);
            var local = new LocalReferenceExpression(conditional.Node, new LocalVariable(captured, receiverType));
            target = new MemberAccessExpression(conditional.Node, local, conditional.MemberName, type, member: field);
        }

        if(test is not null)
        {
            var conditionalStore = new CSharpWriter();
            if(TryEmitConstructedAssignment(assignment, target, conditionalStore, diagnostics))
            {
                writer.Append(ExchangeLowering.Conditional(test, conditionalStore.ToString() + ".Value", TypeNameEmitter.Emit(assignment.Type)));
                return;
            }
        }

        var slot = RenderLocation(target, diagnostics);
        var value = new CSharpWriter();
        EmitEntering(assignment.Value, target.Type, value, diagnostics);
        var old = TemporaryName();
        var release = DropInsertion.EndChain(old, target.Type, blocking: true);
        var slotType = TypeNameEmitter.Closed(target.Type);
        if(TypeNameEmitter.IsReferenceKind(slotType) && !TaskResult.IsValueTask(slotType))
        {
            // Even a non-optional reference slot can initially hold CLR null before its first store.
            release = $"if ({old} is not null) {{ {release} }}";
        }

        var flag = owner is null ? null : LifetimeLowering.FlagOf(owner);
        var take = Operands.Unwrapped(assignment.Value) is ReplaceExpression { IsTake: true };
        var store = ExchangeLowering.Assign(slot, value.ToString(), TypeNameEmitter.Emit(target.Type), old, release, flag, take);
        writer.Append(test is null ? store : ExchangeLowering.Conditional(test, store, TypeNameEmitter.Emit(assignment.Type)));
    }

    private static string RenderLocation(Expression location, DiagnosticBag diagnostics)
    {
        if(location is LocalReferenceExpression local)
        {
            return OptionalLoan(local) ?? LocalNames.Of(local.Local);
        }

        using var element = LocatingElement(location);
        return Render(location, diagnostics);
    }
}