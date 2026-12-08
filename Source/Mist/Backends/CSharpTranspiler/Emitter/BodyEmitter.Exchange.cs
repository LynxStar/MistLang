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
        writer.Append(ExchangeLowering.Swap(RenderLocation(swap.Left, diagnostics), RenderLocation(swap.Right, diagnostics)));
    }

    private static void EmitReplace(ReplaceExpression replace, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var slot = RenderLocation(replace.Slot, diagnostics);
        var value = new CSharpWriter();
        if(replace is { IsTake: true, Value: DefaultExpression fill } && DefaultSynthesis.StorageZero(fill.Type) is { } zero)
        {
            value.Append(zero);
        }
        else
        {
            EmitEntering(replace.Value, replace.Slot.Type, value, diagnostics);
        }

        var slotType = AnonymousReach.Mentions(replace.Slot.Type) ? null : TypeNameEmitter.Emit(replace.Slot.Type);
        writer.Append(ExchangeLowering.Replace(slot, value.ToString(), slotType));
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
        return location is LocalReferenceExpression local ? LocalNames.Of(local.Local) : Render(location, diagnostics);
    }
}