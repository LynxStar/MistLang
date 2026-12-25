using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    [ThreadStatic]
    private static Dictionary<Expression, string>? ownerCalls;

    private static OwnerCallScope EnterOwnerValue(Expression value, string call)
    {
        var scope = new OwnerCallScope(ownerCalls);
        ownerCalls = ownerCalls is null
            ? new Dictionary<Expression, string>(ReferenceEqualityComparer.Instance)
            : new Dictionary<Expression, string>(ownerCalls, ReferenceEqualityComparer.Instance);
        bind(value);
        return scope;

        void bind(Expression result)
        {
            result = LocationOperand(result);
            if(result is SwitchExpression choice)
            {
                foreach(var arm in choice.Arms)
                {
                    bind(arm.Result);
                }
            }
            else
            {
                ownerCalls![result] = call;
            }
        }
    }

    private sealed class OwnerCallScope(Dictionary<Expression, string>? previous) : IDisposable
    {
        public void Dispose()
        {
            ownerCalls = previous;
        }
    }

    private static string? OwnerCall(Expression value)
    {
        return ownerCalls?.GetValueOrDefault(value);
    }

    private static bool EmitOwnerRead(Expression expression, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(OwnerCall(expression) is not { } call)
        {
            return false;
        }

        if(expression is DefaultExpression && ConstructionLowering.TracksStackOwner(TypeNameEmitter.Closed(expression.Type))
            && DefaultSynthesis.Expression(expression.Type, call) is { } factory)
        {
            writer.Append(factory);
            return true;
        }

        if(ReturnedOwnerSlot(expression, diagnostics, readOnly: true) is var (value, state))
        {
            writer.Append($"{ConstructionLowering.Runtime()}.ReadOwner({call}, {value}, {state})");
            return true;
        }

        if(expression is not (LocalReferenceExpression or ThisExpression or FieldReferenceExpression or MemberAccessExpression
                or PropertyReferenceExpression or BackingFieldReferenceExpression or IndexExpression))
        {
            return false;
        }

        _ = ownerCalls!.Remove(expression);
        if(AsyncAccessors.Member(expression) is { } member && ConstructionLowering.UsesGetterResult(member))
        {
            EmitOwnerGetter(expression, member, call, writer, diagnostics);
            return true;
        }

        if(ConstructionFlag(expression, RenderLocation(expression, diagnostics)) is not { } flag)
        {
            return false;
        }

        writer.Append($"{ConstructionLowering.Runtime()}.ReadOwner({call}, ");
        EmitExpression(expression, writer, diagnostics);
        writer.Append($", {flag})");
        return true;
    }

    private static void EmitOwnerGetter(Expression expression, object member, string call, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var runtime = ConstructionLowering.Runtime();
        var key = ConstructionLowering.GetterKey(member);
        using var bound = BindReturnedOwner(expression, diagnostics, out _, key);
        var receiver = member is Property { Modifiers.IsStatic: false, DeclaringType: StructType owner } && ConstructionLowering.TracksStructFields(owner)
            ? ShareAccessorReceiver(AccessorReceiverState(expression, diagnostics)) : null;
        writer.Append($"{runtime}.GetterOwner({call}, {runtime}.BeforeGetter({(receiver is null ? "" : $"{key}, {receiver}")}), ");
        EmitExpression(expression, writer, diagnostics);
        writer.Append($", {key})");
    }

    private static void EmitStagedOwner(Expression value, IMistType type, string key, string? receiver, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        EmitOwnerValue("StageOwner", value, type, $", {key}, {ShareAccessorReceiver(receiver) ?? "true"}", writer, diagnostics);
    }

    private static void EmitOwnerValue(
        string operation, Expression value, IMistType type, string trailing, CSharpWriter writer, DiagnosticBag diagnostics,
        string? existing = null, bool marked = false, string leading = "")
    {
        var runtime = ConstructionLowering.Runtime();
        var call = existing ?? TemporaryName();
        writer.Append($"{runtime}.{operation}({leading}{(existing is null ? $"{runtime}.Begin(out var {call})" : call)}, ");
        using(EnterOwnerValue(value, call))
        {
            if(marked)
            {
                EmitMarked(value, writer, diagnostics);
            }
            else
            {
                EmitEntering(value, type, writer, diagnostics);
            }
        }

        writer.Append($"{trailing})");
    }

    private static void EmitReturnedConstruction(string call, Expression value, IMistType type, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(ConstructionLowering.TracksStackOwner(TypeNameEmitter.Closed(type)))
        {
            EmitOwnerValue("ReturnOwner", value, type, $", {call}", writer, diagnostics);
            return;
        }

        writer.Append($"{ConstructionLowering.Runtime()}.Return({call}, ");
        EmitConstructionValue(value, type, writer, diagnostics);
        writer.Append(")");
    }

    internal static bool ReturnsConstruction(IMistType type)
    {
        var closed = TypeNameEmitter.Closed(type);
        return ConstructionLowering.Carries(closed) || ConstructionLowering.TracksStackOwner(closed);
    }

    private static (string Storage, string Flag)? OwnerSlot(Expression target, DiagnosticBag diagnostics, Property? stored = null)
    {
        if(!ConstructionLowering.TracksStackOwner(TypeNameEmitter.Closed(target.Type)))
        {
            return null;
        }

        if(stored is not null)
        {
            var slot = ConstructorSlot(target, stored, diagnostics);
            return ConstructionLowering.TracksStructProperty(stored)
                && PropertyStorageState(stored, slot, AccessorReceiverState(target, diagnostics)) is { } state ? (slot, state) : null;
        }

        var place = LocationOperand(target);
        if(ReturnedOwnerSlot(place, diagnostics) is { } returned)
        {
            return returned;
        }

        var storage = RenderLocation(place, diagnostics);
        return ConstructionFlag(place, storage) is { } flag ? (storage, flag) : null;
    }

    private static bool TryEmitOwnerAssignment(AssignmentExpression assignment, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var target = assignment.Target;
        if(assignment.IsCoalescing || !ConstructionLowering.TracksStackOwner(TypeNameEmitter.Closed(target.Type)))
        {
            return false;
        }

        var property = AsyncAccessors.Member(target) as Property;
        var direct = property is not null && (property.Setter is null || AbsorbedStorage.Written(target) is not null);
        if(!direct && AsyncAccessors.Member(target) is { } member && target is not MemberAccessExpression { IsConditional: true }
            && ConstructionLowering.AcceptsSetterState(member))
        {
            using var bound = BindReturnedOwner(target, diagnostics, out var returned);
            var receiver = ConstructionLowering.TracksSetterReceiver(member) ? returned ?? AccessorReceiverState(target, diagnostics) : null;
            writer.Append($"{RenderSetterLocation(target, diagnostics)} = ");
            EmitStagedOwner(assignment.Value, target.Type, ConstructionLowering.SetterKey(member), receiver, writer, diagnostics);
            return true;
        }

        if(OwnerSlot(target, diagnostics, direct ? property : null) is not var (storage, flag))
        {
            return false;
        }

        var end = LifetimeLowering.Active.Replaces(assignment, out var owner) || target is BackingFieldReferenceExpression
            ? ConstructionRelease(assignment.Target.Type, owner is null ? null : LifetimeLowering.FlagOf(owner)) : "null";
        EmitOwnerValue("AssignOwner", assignment.Value, assignment.Target.Type, $", {end}", writer, diagnostics, OwnerCall(assignment),
            leading: $"ref {storage}, ref {flag}, ");
        return true;
    }

    private static bool TryEmitOwnerReplacement(ReplaceExpression replace, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(OwnerSlot(replace.Slot, diagnostics, ExchangeDecision.ReplacedProperty(replace.Slot)) is not var (storage, flag))
        {
            return false;
        }

        var runtime = ConstructionLowering.Runtime();
        var destination = OwnerCall(replace) ?? $"default({runtime}.Call)";
        if(replace is { IsTake: true, Value: DefaultExpression fill } && DefaultSynthesis.StorageZero(fill.Type) is { } zero)
        {
            var call = TemporaryName();
            writer.Append($"{runtime}.ReplaceOwner(ref {storage}, ref {flag}, {runtime}.Begin(out var {call}), {runtime}.ReadOwner({call}, {zero}, false), {destination})");
            return true;
        }

        EmitOwnerValue("ReplaceOwner", replace.Value, replace.Slot.Type, $", {destination}", writer, diagnostics,
            leading: $"ref {storage}, ref {flag}, ");
        return true;
    }

    private static bool TryEmitOwnerSwap(SwapExpression swap, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(OwnerSlot(swap.Left, diagnostics) is not var (left, leftFlag) || OwnerSlot(swap.Right, diagnostics) is not var (right, rightFlag))
        {
            return false;
        }

        writer.Append($"{ConstructionLowering.Runtime()}.SwapOwners(ref {left}, ref {leftFlag}, ref {right}, ref {rightFlag})");
        return true;
    }

    private static (string Storage, string Flag)? ReturnedOwnerSlot(Expression place, DiagnosticBag diagnostics, bool readOnly = false)
    {
        if(!ConstructionLowering.TracksStackOwner(TypeNameEmitter.Closed(place.Type)))
        {
            return null;
        }

        if(ConstructionReferenceCall(place) is { } call)
        {
            var immutable = call.Method!.Modifiers.ReturnsReadonlyRef;
            if(immutable && !readOnly)
            {
                return null;
            }

            var state = TemporaryName();
            var storage = RenderConstructionReferenceResult(call, immutable ? "ReadonlyOwnerReference" : "OwnerReference",
                immutable ? "in " : "ref ", diagnostics, state: state);
            return (storage, $"{state}.ResultReference");
        }

        if(place is MemberAccessExpression { Receiver: var owner } && ConstructionField(place) is { } field
            && (readOnly || !field.Modifiers.IsReadonly) && IsStructField(field)
            && ReturnedOwnerSlot(owner, diagnostics, readOnly) is var (parent, flag))
        {
            return ($"{parent}.{StoredField.Name(field)}", ProjectOwnerState(flag, field));
        }

        return null;
    }

    private static IDisposable? BindReturnedOwner(Expression target, DiagnosticBag diagnostics, out string? flag, string? getterKey = null)
    {
        flag = null;
        if(target is not MemberAccessExpression { IsConditional: false, Receiver: var receiver }
            || ReturnedOwnerSlot(receiver, diagnostics) is not var (storage, state))
        {
            return null;
        }

        if(getterKey is not null)
        {
            storage = $"{ConstructionLowering.Runtime()}.GetterReceiver(ref {storage}, ref {state}, {getterKey})";
        }
        else
        {
            flag = state;
        }

        return new BoundCallScope(new() { [receiver] = storage });
    }

    private static string ProjectOwnerState(string flag, Field field)
    {
        return $"{ConstructionLowering.Runtime()}.State.Field(ref {flag}, {ConstructionLowering.FieldKey(field)})";
    }

    private static bool TryEmitOwnerDispatch(
        InvocationExpression invocation, IFunctionType function, CSharpWriter writer, DiagnosticBag diagnostics, bool returnsConstruction)
    {
        if(returnsConstruction || TaskResult.Of(function.ReturnType) is not null)
        {
            return false;
        }

        var runtime = ConstructionLowering.Runtime();
        var existing = OwnerCall(invocation);
        var call = existing ?? TemporaryName();
        var target = TemporaryName();
        writer.Append($"{runtime}.Target({(existing is null ? $"{runtime}.Begin(out var {call})" : call)}, ");
        EmitExpression(invocation.Receiver, writer, diagnostics);
        writer.Append($", out var {target})(");
        for(var index = 0; index < invocation.Arguments.Count; index++)
        {
            var last = index == invocation.Arguments.Count - 1;
            writer.Append(index == 0 ? "" : ", ");
            writer.Append(last ? $"{runtime}.Dispatch<{TypeNameEmitter.Emit(function.ParameterTypes[index])}>({call}, {target}, " : "");
            EmitDelegateArgument(invocation.Arguments[index], function.ParameterTypes[index], call, index, writer, diagnostics);
            writer.Append(last ? ")" : "");
        }

        writer.Append(")");
        return true;
    }
}