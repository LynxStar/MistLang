using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    private static bool TryEmitConstructedSetter(
        AssignmentExpression assignment, Expression target, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var member = AsyncAccessors.Member(target);
        if(member is null || !ConstructionLowering.TracksSetterCall(member) || AsyncAccessors.IsUse(assignment))
        {
            return false;
        }

        var key = ConstructionLowering.SetterKey(member);
        var tracksReceiver = ConstructionLowering.TracksSetterReceiver(member);
        if(target is MemberAccessExpression { IsConditional: true } conditional)
        {
            return !tracksReceiver && TryEmitConditionalSetter(assignment, conditional, key, writer, diagnostics);
        }

        var value = RenderConstructionValue(assignment.Value, target.Type, diagnostics);
        EmitConstructedSetterAt(assignment, target, value, key, tracksReceiver, writer, diagnostics);
        return true;
    }

    private static void EmitConstructedSetterAt(
        AssignmentExpression assignment, Expression target, string value, string key, bool tracksReceiver,
        CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(tracksReceiver && target is IndexExpression { Slice: null } index)
        {
            EmitConstructedIndexerSetter(assignment, index, value, key, writer, diagnostics);
            return;
        }

        if(tracksReceiver && target is MemberAccessExpression { Receiver: var receiver and not (LocalReferenceExpression or ThisExpression) }
            && TryEmitWithAccessorLocation(receiver, (assignment.Value, value), writer, diagnostics,
                (location, argument) => EmitStagedSetter(target, argument!, key, ShareAccessorReceiver($"{location}.Constructed"), writer, diagnostics)))
        {
            return;
        }

        if(AsyncAccessors.Member(target) is { } member && WithBoxedAccessorReceiver(target, member, writer, diagnostics,
            state => EmitStagedSetter(target, value, key, state, writer, diagnostics)))
        {
            return;
        }

        using var bound = BindReturnedOwner(target, diagnostics, out var returned);
        var receiverState = tracksReceiver ? ShareAccessorReceiver(returned ?? AccessorReceiverState(target, diagnostics)) : null;
        EmitStagedSetter(target, value, key, receiverState, writer, diagnostics);
    }

    private static bool TryEmitConditionalSetter(
        AssignmentExpression assignment, MemberAccessExpression target, string key, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(target is not { Member: PropertyResult result, BoundReceiverType: { } owner })
        {
            return false;
        }

        var slot = TypeSubstitution.ForMember(owner as ConstructedType, result, interner: null).Apply(result.Property.Type, interner: null);
        var present = TemporaryName();
        var local = new LocalReferenceExpression(target.Node, new LocalVariable(present, owner));
        var direct = new MemberAccessExpression(target.Node, local, target.MemberName, slot, member: result) { BoundReceiverType = owner };
        var receiver = TaggedOptional.VoidArm(target.Receiver.Type) is null ? present : $"{present}.WithoutVoid()";
        writer.Append("(");
        EmitCoalesceTest(target.Receiver, present, writer, diagnostics);
        writer.Append(" ? ");
        using var bound = new BoundCallScope(new() { [local] = receiver });
        var value = RenderConstructionValue(assignment.Value, slot, diagnostics);
        var state = ConstructionLowering.UsesBoxedAccessorReceiver(result.Property) ? BoxedReceiverState(receiver) : null;
        var saved = TemporaryName();
        var runtime = ConstructionLowering.Runtime();
        EmitStagedSetter(direct, value, key, state, writer, diagnostics);
        writer.Append($" is var {saved} ? {runtime}.Read<{TypeNameEmitter.Emit(assignment.Type)}>({saved}.Value, {saved}.Constructed) : default : ");
        EmitAbsentConstruction(target, assignment.Type, writer, diagnostics);
        writer.Append(")");
        return true;
    }

    private static void EmitConstructedIndexerSetter(
        AssignmentExpression assignment, IndexExpression index, string value, string key, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var receiver = index.Receiver;
        if(receiver is not (LocalReferenceExpression or ThisExpression))
        {
            var parameter = index.FromEnd?.ParameterType ?? index.ParameterType ?? index.Index.Type;
            var argument = RenderAccessorIndexArgument(index, parameter, diagnostics);
            var emitted = !blockingAwaits && ContainsAwait(assignment.Value)
                ? TryEmitAwaitedIndexerSetter(index, argument, value, key, writer, diagnostics)
                : TryEmitWithAccessorLocation(receiver, (index.Index, argument), writer, diagnostics,
                    (location, offset) => emitAtIndex(ResolveAccessorIndex(index, offset!, diagnostics), $"{location}.Constructed"));
            if(emitted)
            {
                return;
            }
        }

        EmitStagedSetter(index, value, key, ShareAccessorReceiver(AccessorReceiverState(index, diagnostics)), writer, diagnostics);

        void emitAtIndex(string argument, string receiverState)
        {
            using var bound = new BoundCallScope(new() { [index.Index] = argument });
            EmitStagedSetter(index, value, key, ShareAccessorReceiver(receiverState), writer, diagnostics);
        }
    }

    private static bool TryEmitAwaitedIndexerSetter(
        IndexExpression index, string argument, string value, string key, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(AccessorLocation(index.Receiver, diagnostics) is not { } location)
        {
            return false;
        }

        var (capture, replayed, _) = ReplayConstructionLocation(index.Receiver, location, diagnostics);
        if(capture is null)
        {
            return false;
        }

        // No ref location survives the awaited value, so it is reacquired afterwards; the index is still resolved first.
        var savedIndex = TemporaryName();
        var savedValue = TemporaryName();
        var savedLocation = TemporaryName();
        writer.Append($"({capture} ? (");
        using(var bound = new BoundCallScope(new() { [index.Receiver] = $"({replayed}).Value" }))
        {
            writer.Append(ResolveAccessorIndex(index, argument, diagnostics));
        }

        writer.Append($" is var {savedIndex} ? ({value} is var {savedValue} ? ({replayed} is var {savedLocation} ? ");
        using var resumed = new BoundCallScope(new() { [index.Receiver] = $"{savedLocation}.Value", [index.Index] = savedIndex });
        EmitStagedSetter(index, savedValue, key, ShareAccessorReceiver($"{savedLocation}.Constructed"), writer, diagnostics);
        writer.Append(" : default) : default) : default) : default)");
        return true;
    }

    internal static void EmitPromotedSetterArgument(
        AssignmentExpression assignment, Expression target, object member, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var state = ConstructionLowering.TracksSetterReceiver(member) ? AccessorReceiverState(target, diagnostics) : null;
        var runtime = ConstructionLowering.Runtime();
        writer.Append($"{runtime}.StageSetter(");
        EmitConstructionValue(assignment.Value, target.Type, writer, diagnostics);
        writer.Append($", {ConstructionLowering.SetterKey(member)}, {ShareAccessorReceiver(state) ?? "true"}, out _)");
    }

    private static void EmitStagedSetter(
        Expression target, string value, string key, string? state, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var access = RenderSetterLocation(target, diagnostics);
        var saved = TemporaryName();
        writer.Append($"(({access} = {StagedSetterArgument(value, key, state, $"var {saved}")}) is var _ ? {saved} : default)");
    }

    private static string StagedSetterArgument(string value, string key, string? state, string result = "_")
    {
        var receiver = state ?? "true";
        return $"{ConstructionLowering.Runtime()}.StageSetter({value}, {key}, {receiver}, out {result})";
    }

    private static string RenderSetterLocation(Expression target, DiagnosticBag diagnostics)
    {
        using var storing = UnsafeReach.Storing(target);
        if(!AsyncAccessors.IsUse(target))
        {
            return RenderLocation(target, diagnostics);
        }

        var writer = new CSharpWriter();
        using var element = LocatingElement(target);
        EmitDirectCore(target, writer, diagnostics, nativeSetter: true);
        return writer.ToString();
    }
}