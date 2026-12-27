using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    private static bool TryEmitConstructionAccessorRead(Expression value, IMistType type, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(AsyncAccessors.Member(value) is not { } member || ConstructionLowering.Getter(member) is not { } getter)
        {
            return false;
        }

        if(AsyncPromotion.IsPromoted(getter) && ConstructionLowering.TracksGetter(member)
            && !(blockingAwaits && AsyncPromotion.RequiresSpecialAwait(value)))
        {
            EmitAwaitedConstruction(output => EmitDirect(value, output, diagnostics), writer);
            return true;
        }

        if(!ConstructionLowering.UsesGetterResult(member))
        {
            return false;
        }

        if(WithBoxedAccessorReceiver(value, member, writer, diagnostics,
            state => EmitBoxedGetterResult(value, member, type, state, writer, diagnostics)))
        {
            return true;
        }

        EmitGetterResult(value, member, type, writer, diagnostics);
        return true;
    }

    private static IMistType? TrackedBoxTarget(Expression value, IMistType? slot)
    {
        if(slot is null || !ConstructionLowering.Tracks(TypeNameEmitter.Closed(value.Type))
            || TaggedOptional.VoidArm(slot) is not null || EnteringBase(value.Type, slot) is not null)
        {
            return null;
        }

        var target = OptionalUnion.InnerType(slot) ?? slot;
        return PurityJudge.DefinitionOf(TypeNameEmitter.Closed(target)) is AbstractType { Assembly.HasMistSource: true } ? target : null;
    }

    private static string RenderTrackedBox(Expression value, IMistType target, DiagnosticBag diagnostics)
    {
        var temporary = TemporaryName();
        var writer = new CSharpWriter();
        writer.Append("(");
        EmitConstructionValue(value, value.Type, writer, diagnostics);
        writer.Append($" is var {temporary} ? {ConstructionLowering.Runtime()}.RecordBox(({TypeNameEmitter.EmitUnannotated(target)}){temporary}.Value, {temporary}.Constructed) : default!)");
        return writer.ToString();
    }

    private static bool WithBoxedAccessorReceiver(
        Expression access, object member, CSharpWriter writer, DiagnosticBag diagnostics, Action<string> emit)
    {
        if(!ConstructionLowering.UsesBoxedAccessorReceiver(member))
        {
            return false;
        }

        if(access is PropertyReferenceExpression && EnclosingType is AbstractType)
        {
            emit(BoxedReceiverState("this"));
            return true;
        }

        if(access is MemberAccessExpression { IsConditional: true }
            || AsyncAccessorReceiver.ExplicitReceiver(access) is not { } receiver
            || PurityJudge.DefinitionOf(TypeNameEmitter.Closed(receiver.Type)) is not AbstractType)
        {
            return false;
        }

        var captured = TemporaryName();
        writer.Append($"({RenderAt(receiver, RelationalPrecedence, diagnostics)} is var {captured} ? ");
        using var bound = new BoundCallScope(new() { [receiver] = captured });
        emit(BoxedReceiverState(captured));
        writer.Append(" : default)");
        return true;
    }

    private static string BoxedReceiverState(string receiver)
    {
        return $"{ConstructionLowering.Runtime()}.BoxedReceiver({receiver})";
    }

    private static void EmitBoxedGetterResult(
        Expression value, object member, IMistType type, string state, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(value is IndexExpression { Slice: null } index
            && (index.FromEnd?.ParameterType ?? index.ParameterType) is { } parameter)
        {
            EmitIndexerResult(index, parameter, member, type, state,
                RenderAccessorIndexArgument(index, parameter, diagnostics), writer, diagnostics);
            return;
        }

        EmitNativeGetterResult(value, member, type, writer, diagnostics, state);
    }

    internal static IDisposable EnterAccessorConstruction(string call, string? receiver, bool readOnly = false)
    {
        var scope = new AccessorConstructionScope(EnterConstructionCall(call), EnterConstructionReceiver(receiver), constructionReturnsReadonlyReference);
        constructionReturnsReadonlyReference = readOnly;
        return scope;
    }

    private sealed class AccessorConstructionScope(IDisposable call, IDisposable receiver, bool readOnly) : IDisposable
    {
        public void Dispose()
        {
            receiver.Dispose();
            call.Dispose();
            constructionReturnsReadonlyReference = readOnly;
        }
    }

    private static void EmitGetterResult(Expression value, object member, IMistType type, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(member is Property { Modifiers.IsStatic: false, DeclaringType: StructType owner } && ConstructionLowering.TracksStructFields(owner))
        {
            if(value is MemberAccessExpression { IsConditional: false, Receiver: var receiver })
            {
                if(IsPlainRead(receiver) || receiver is ThisExpression)
                {
                    var flag = ConstructionFlag(receiver, RenderLocation(receiver, diagnostics));
                    EmitNativeGetterResult(value, member, type, writer, diagnostics, ShareAccessorReceiver(flag));
                    return;
                }

                if(TryEmitWithAccessorLocation(receiver, following: null, writer, diagnostics,
                    (location, _) => EmitNativeGetterResult(value, member, type, writer, diagnostics, ShareAccessorReceiver($"{location}.Constructed"))))
                {
                    return;
                }

                using var bound = BindReturnedOwner(value, diagnostics, out _, ConstructionLowering.GetterKey(member));
                if(bound is not null)
                {
                    EmitNativeGetterResult(value, member, type, writer, diagnostics);
                    return;
                }

                EmitWithAccessorValue(receiver, writer, diagnostics,
                    state => EmitNativeGetterResult(value, member, type, writer, diagnostics, state));
                return;
            }
            else if(value is PropertyReferenceExpression)
            {
                EmitNativeGetterResult(value, member, type, writer, diagnostics, ShareAccessorReceiver(constructionReceiver));
                return;
            }
        }

        if(value is IndexExpression { Slice: null } index
            && (index.FromEnd?.ParameterType ?? index.ParameterType) is { } parameter
            && member is Indexer { DeclaringType: StructType structure } && ConstructionLowering.TracksStructFields(structure))
        {
            var receiver = index.Receiver;
            var plainReceiver = IsPlainRead(receiver) || receiver is ThisExpression;
            if((!plainReceiver || (index.FromEnd is not null && receiver is MemberAccessExpression))
                && TryEmitWithAccessorLocation(receiver, (index.Index, indexArgument()), writer, diagnostics, emitAtLocation))
            {
                return;
            }

            if(plainReceiver)
            {
                if(ShareAccessorReceiver(ConstructionFlag(receiver, RenderLocation(receiver, diagnostics))) is { } state)
                {
                    EmitIndexerResult(index, parameter, member, type, state, indexArgument(), writer, diagnostics);
                    return;
                }
            }
            else if(NotALocation(receiver) is not null)
            {
                var argument = indexArgument();
                EmitWithAccessorValue(receiver, writer, diagnostics,
                    state => EmitIndexerResult(index, parameter, member, type, state, argument, writer, diagnostics));
                return;
            }

            string indexArgument()
            {
                return RenderAccessorIndexArgument(index, parameter, diagnostics);
            }

            void emitAtLocation(string location, string? argument)
            {
                EmitIndexerResult(index, parameter, member, type,
                    ShareAccessorReceiver($"{location}.Constructed")!, argument!, writer, diagnostics);
            }
        }

        EmitNativeGetterResult(value, member, type, writer, diagnostics);
    }

    private static void EmitWithAccessorValue(
        Expression receiver, CSharpWriter writer, DiagnosticBag diagnostics, Action<string> emit)
    {
        var saved = TemporaryName();
        writer.Append("(");
        EmitConstructionValue(receiver, receiver.Type, writer, diagnostics);
        writer.Append($" is var {saved} ? ");
        using var bound = new BoundCallScope(new() { [receiver] = $"{saved}.Value" });
        emit($"{saved}.Constructed");
        writer.Append(" : default)");
    }

    private static bool TryEmitWithAccessorLocation(
        Expression receiver, (Expression Expression, string Value)? following, CSharpWriter writer,
        DiagnosticBag diagnostics, Action<string, string?> emit)
    {
        if(AccessorLocation(receiver, diagnostics) is not { } location)
        {
            return false;
        }

        var argument = following?.Value;
        if(following is { } next && !blockingAwaits && ContainsAwait(next.Expression))
        {
            var (capture, replayed, _) = ReplayConstructionLocation(receiver, location, diagnostics);
            if(capture is null)
            {
                return false;
            }

            var savedArgument = TemporaryName();
            writer.Append($"({capture} ? ({argument} is var {savedArgument} ? ");
            argument = savedArgument;
            location = replayed;
            emitAtLocation();
            writer.Append(" : default) : default)");
        }
        else
        {
            emitAtLocation();
        }

        return true;

        void emitAtLocation()
        {
            var saved = TemporaryName();
            writer.Append($"({location} is var {saved} ? ");
            using var bound = new BoundCallScope(new() { [receiver] = $"{saved}.Value" });
            emit(saved, argument);
            writer.Append(" : default)");
        }
    }

    private static string? AccessorLocation(Expression receiver, DiagnosticBag diagnostics)
    {
        return NotALocation(receiver) is null
            && ReadonlyStorage.Of(receiver, member: null, EmissionFlow.Graphs.Clones) is null
            ? ConstructedLocation(receiver, RenderLocation(receiver, diagnostics), diagnostics) : null;
    }

    private static void EmitIndexerResult(
        IndexExpression index, IMistType parameter, object member, IMistType type, string state, string argument,
        CSharpWriter writer, DiagnosticBag diagnostics)
    {
        argument = ResolveAccessorIndex(index, argument, diagnostics);
        var key = ConstructionLowering.GetterKey(member);
        var entered = $"{ConstructionLowering.Runtime()}.IndexReceiver<{TypeNameEmitter.Emit(parameter)}>({argument}, {key}, {state})";
        using var bound = new BoundCallScope(new() { [index.Index] = entered });
        EmitNativeGetterResult(index, member, type, writer, diagnostics);
    }

    private static string RenderAccessorIndexArgument(IndexExpression index, IMistType parameter, DiagnosticBag diagnostics)
    {
        var argument = new CSharpWriter();
        var distance = CountedIndexDistance(index);
        EmitIndexArgument(index, argument, diagnostics,
            () => EmitEntering(distance ?? index.Index, index.FromEnd is null ? parameter : null, argument, diagnostics));
        return argument.ToString();
    }

    private static string ResolveAccessorIndex(IndexExpression index, string argument, DiagnosticBag diagnostics)
    {
        if(index.FromEnd is not { } counted || UnitHoisting.HoldsPosition(index))
        {
            return argument;
        }

        var count = RenderCount(index, counted.Count, diagnostics);
        if(CountedIndexDistance(index) is not null)
        {
            var distance = TemporaryName();
            return $"(({argument}) is var {distance} ? {count} - {distance} : default)";
        }

        return $"(({TypeNameEmitter.Emit(index.Index.Type)})({argument})).GetOffset({count})";
    }

    private static Expression? CountedIndexDistance(IndexExpression index)
    {
        return index.FromEnd is not null && !UnitHoisting.HoldsPosition(index) ? WrittenDistance(index) : null;
    }

    private static Expression? WrittenDistance(IndexExpression index)
    {
        return index.Index is UnaryExpression { OperatorKind: UnaryOperatorKind.FromEnd } fromEnd ? fromEnd.Operand : null;
    }

    private static bool TryEmitConstructedPropertyAssignment(
        AssignmentExpression assignment, Expression target, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(AsyncAccessors.Member(target) is not Property property)
        {
            return false;
        }

        if(!ConstructionLowering.TracksPropertyStorage(property)
            || property.Setter is not (null or { IsAuto: true }))
        {
            return false;
        }

        if(ConstructionLowering.TracksStructProperty(property)
            && property.Setter is { IsAuto: true, IsInit: false }
            && target is MemberAccessExpression { IsConditional: false, Receiver: var receiver }
            && !IsPlainRead(receiver) && receiver is not ThisExpression
            && TryEmitWithAccessorLocation(receiver,
                (assignment.Value, RenderConstructionValue(assignment.Value, target.Type, diagnostics)), writer, diagnostics,
                (location, value) => writer.Append($"({location}.Value.{ConstructionLowering.PropertyStore(property)} = "
                    + $"{ConstructionLowering.Runtime()}.StoreProperty({value}, ref {location}.Constructed, {ConstructionLowering.SetterKey(property)}))")))
        {
            return true;
        }

        if(ReplacementLifetimes.ReplacesInConstructors(EmissionFlow.Graphs, property))
        {
            EmitPropertyStorageStore(assignment, target, property, writer, diagnostics);
            return true;
        }

        if(AbsorbedStorage.Written(target) is not null)
        {
            EmitPropertyStorageStore(assignment, target, property, writer, diagnostics, replace: TrackedPropertyEmitter.Replaces(property));
            return true;
        }

        var structure = ConstructionLowering.TracksStructProperty(property);
        using var bound = BindReturnedOwner(target, diagnostics, out var returned);
        var access = RenderLocation(target, diagnostics);
        var name = IdentifierSpelling.Of(property.Name);
        if(access != name && !access.EndsWith("." + name, StringComparison.Ordinal))
        {
            return false;
        }

        var runtime = ConstructionLowering.Runtime();
        var qualifier = access[..^name.Length];
        if(target is MemberAccessExpression { IsConditional: true, Member: PropertyResult result, BoundReceiverType: { } owner })
        {
            if(property.Setter is null || !qualifier.EndsWith("?.", StringComparison.Ordinal))
            {
                return false;
            }

            var slot = TypeSubstitution.ForMember(owner as ConstructedType, result, interner: null).Apply(property.Type, interner: null);
            var assigned = TemporaryName();
            writer.Append($"(({qualifier}{ConstructionLowering.PropertyStore(property)} = ");
            EmitConstructionValue(assignment.Value, slot, writer, diagnostics);
            writer.Append($") is {{ }} {assigned} ? {runtime}.Read<{TypeNameEmitter.Emit(assignment.Type)}>({assigned}.Value, {assigned}.Constructed) : default)");
            return true;
        }

        var receiverState = structure ? returned ?? AccessorReceiverState(target, diagnostics) : null;
        if(property.Setter is null)
        {
            if(structure && receiverState is null)
            {
                return false;
            }

            var state = structure
                ? $"{runtime}.State.Field(ref {receiverState}, {ConstructionLowering.PropertyKey(property)})"
                : qualifier + ConstructionLowering.PropertyState(property);
            writer.Append($"{runtime}.Read(({access} = {runtime}.Store(");
            EmitConstructionValue(assignment.Value, target.Type, writer, diagnostics);
            writer.Append($", out {state})), {state})");
            return true;
        }

        writer.Append($"({qualifier}{ConstructionLowering.PropertyStore(property)} = ");
        if(receiverState is not null)
        {
            writer.Append($"{runtime}.StoreProperty(");
        }

        EmitConstructionValue(assignment.Value, target.Type, writer, diagnostics);
        if(receiverState is not null)
        {
            writer.Append($", ref {receiverState}, {ConstructionLowering.SetterKey(property)})");
        }

        writer.Append(")");
        return true;
    }

    private static string? AbsorbedPropertyLocation(Expression place, DiagnosticBag diagnostics)
    {
        return AbsorbedStorage.Written(place) is { } storage && AsyncAccessors.Member(place) is Property property
            && ConstructionLowering.TracksStructProperty(property) && AccessorReceiverState(place, diagnostics) is { } receiver
            ? $"{ConstructionLowering.Runtime()}.Locate(ref {storage}, ref {ConstructionLowering.Runtime()}.State.Field(ref {receiver}, {ConstructionLowering.PropertyKey(property)}))"
            : null;
    }

    private static void EmitPropertyStorageStore(
        AssignmentExpression assignment, Expression target, Property property, CSharpWriter writer, DiagnosticBag diagnostics, bool? replace = null, string? flag = null)
    {
        var runtime = ConstructionLowering.Runtime();
        var slot = target is BackingFieldReferenceExpression ? RenderLocation(target, diagnostics) : ConstructorSlot(target, property, diagnostics);
        var receiver = ConstructionLowering.TracksStructProperty(property) ? AccessorReceiverState(target, diagnostics) : null;
        var state = PropertyStorageState(property, slot, receiver);

        var value = RenderConstructionValue(assignment.Value, target.Type, diagnostics);
        var replaces = replace ?? LifetimeLowering.Active.Replaces(assignment, out _);
        var carries = ConstructionLowering.Carries(TypeNameEmitter.Closed(target.Type));
        if(carries && state is not null)
        {
            var location = $"{runtime}.Locate(ref {slot}, ref {state})";
            var end = replaces ? ConstructionRelease(target.Type, flag) : "null";
            var suspends = !blockingAwaits && ContainsAwait(assignment.Value);
            writer.Append(suspends ? $"{runtime}.TakeInto({value}, {location}, {end})" : $"{runtime}.Assign({location}, {value}, {end})");
            return;
        }

        var installed = $"{runtime}.Store({value}, out {state ?? "_"})";
        var take = !blockingAwaits && ContainsAwait(assignment.Value);
        var store = replaces ? ReplacementStore(slot, installed, target.Type, flag, take) : $"{slot} = {installed}";
        writer.Append($"{runtime}.Read({store}, {state ?? "true"})");
    }

    private static string? PropertyStorageState(Property property, string slot, string? receiver)
    {
        if(ConstructionLowering.TracksStructProperty(property))
        {
            return receiver is null ? null : $"{ConstructionLowering.Runtime()}.State.Field(ref {receiver}, {ConstructionLowering.PropertyKey(property)})";
        }

        return slot[..^BackingStorage.Slot(property).Length] + ConstructionLowering.PropertyState(property);
    }

    private static string? AccessorReceiverState(Expression target, DiagnosticBag diagnostics)
    {
        return target switch
        {
            PropertyReferenceExpression or BackingFieldReferenceExpression => constructionReceiver,
            _ when AsyncAccessorReceiver.ExplicitReceiver(target) is { } receiver && (IsPlainRead(receiver) || receiver is ThisExpression)
                => ConstructionFlag(receiver, RenderLocation(receiver, diagnostics)),
            _ => null,
        };
    }

    private static string? ShareAccessorReceiver(string? flag)
    {
        return flag is null ? null : $"{ConstructionLowering.Runtime()}.State.Share(ref {flag})";
    }

    private static void EmitNativeGetterResult(
        Expression value, object member, IMistType type, CSharpWriter writer, DiagnosticBag diagnostics, string? receiver = null)
    {
        var runtime = ConstructionLowering.Runtime();
        var key = ConstructionLowering.GetterKey(member);
        var before = receiver is null ? "" : $"{key}, {receiver}";
        writer.Append($"{runtime}.GetterResult<{TypeNameEmitter.Emit(type)}>({runtime}.BeforeGetter({before}), ");
        EmitEntering(value, type, writer, diagnostics);
        writer.Append($", {key})");
    }
}