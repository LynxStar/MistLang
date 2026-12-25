using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    [ThreadStatic]
    private static bool constructionReturnsReadonlyReference;

    private static IDisposable? BindConstructionReceiver(InvocationExpression invocation, DiagnosticBag diagnostics, out string? state)
    {
        state = null;
        if(invocation is not { Method: { } method, Receiver: MemberAccessExpression { IsConditional: false, Receiver: var receiver } }
            || !ConstructionLowering.TracksReceiver(method) || !TracksConstructionCall(invocation, method)
            || (!blockingAwaits && invocation.Arguments.Any(ContainsAwait))
            || !IsDirectLocation(receiver) || IsReadonlyReceiverElement(receiver)
            || ReadonlyStorage.Of(receiver, member: null, FlowGraphs.Shared.Clones) is not null)
        {
            return null;
        }

        if(ReturnedOwnerSlot(receiver, diagnostics) is var (value, flag))
        {
            state = flag;
            return new BoundCallScope(new() { [receiver] = value });
        }

        if(ConstructedLocation(receiver, RenderLocation(receiver, diagnostics), diagnostics) is not { } location)
        {
            return null;
        }

        state = TemporaryName();
        return new BoundCallScope(new() { [receiver] = $"{ConstructionLowering.Runtime()}.ReceiverLocation({location}, out var {state})" });
    }

    private static string? ConstructedLocation(
        Expression place, string storage, DiagnosticBag diagnostics, Expression? savedIndex = null, string? savedRoot = null)
    {
        // Location<T> cannot contain a ref struct. Its fields pair directly with the separate owner state.
        if(ConstructionLowering.IsStackOwner(place.Type))
        {
            return null;
        }

        if(place is MemberAccessExpression { Receiver: var parent } && ConstructionField(place) is { Modifiers.IsReadonly: false } projected
            && IsStructField(projected) && ReturnedOwnerSlot(parent, diagnostics) is var (value, state))
        {
            return $"{ConstructionLowering.Runtime()}.Locate(ref {value}.{StoredField.Name(projected)}, ref {ProjectOwnerState(state, projected)})";
        }

        if(ConstructionReferenceCall(place) is { Method.Modifiers.ReturnsReadonlyRef: false } call)
        {
            return RenderConstructionReferenceResult(call, "ResultLocation", "ref ", diagnostics);
        }

        if(ConstructedGetterLocation(place, diagnostics) is { } getter)
        {
            return getter;
        }

        if(AbsorbedPropertyLocation(place, diagnostics) is { } absorbed)
        {
            return absorbed;
        }

        if(ReferenceEquals(place, savedIndex))
        {
            return $"{ConstructionLowering.Runtime()}.Element({savedRoot}.Array, {savedRoot}.Index)";
        }

        if(place is MemberAccessExpression { Receiver: var owner } && owner is not ThisExpression
            && ConstructionField(place) is { Modifiers.IsReadonly: false } field && IsStructField(field)
            && ConstructedLocation(owner, RenderLocation(owner, diagnostics), diagnostics, savedIndex, savedRoot) is { } enclosing)
        {
            var ownerType = TypeNameEmitter.Emit(owner.Type);
            var fieldType = TypeNameEmitter.Emit(place.Type);
            var member = StoredField.Name(field);
            return $"{ConstructionLowering.Runtime()}.Project<{ownerType}, {fieldType}>({enclosing}, {ConstructionLowering.FieldKey(field)}, static (ref {ownerType} value) => ref value.{member})";
        }

        if(ConstructedArrayElement(place, diagnostics) is { } element)
        {
            return element;
        }

        if(ConstructionFlag(place, storage) is not { } flag)
        {
            return null;
        }

        var runtime = ConstructionLowering.Runtime();
        return CaptureConstructionReceiver(place, storage, savedRoot) is { } held
            ? $"({held.Receiver} is var {held.Capture} ? {runtime}.Locate(ref {held.Value}, ref {held.Flag}) : default)"
            : $"{runtime}.Locate(ref {storage}, ref {flag})";
    }

    private static string? ConstructedArrayElement(Expression place, DiagnosticBag diagnostics)
    {
        if(place is not IndexExpression { Indexer: null, Slice: null } index
            || Indexability.ArrayElement(Unaliased(TypeNameEmitter.Closed(index.Receiver.Type))) is not { } element
            || !ConstructionLowering.Carries(element))
        {
            return null;
        }

        return $"{ConstructionLowering.Runtime()}.Element({Render(index.Receiver, diagnostics)}, {Render(index.Index, diagnostics)})";
    }

    private static Func<string, string>? AliasTransfer(Expression value, bool readOnly, DiagnosticBag diagnostics)
    {
        var runtime = ConstructionLowering.Runtime();
        if(ReturnedOwnerSlot(LocationOperand(value), diagnostics, readOnly) is var (storage, state))
        {
            var operation = readOnly ? "ReturnReadonlyReference" : "ReturnReference";
            var passing = readOnly ? "in" : "ref";
            return call => $"{runtime}.{operation}({call}, {passing} {storage}, ref {state})";
        }

        return ConstructedAliasLocation(value, readOnly, diagnostics) is { } location
            ? call => $"{runtime}.ReturnLocation({call}, {location})" : null;
    }

    private static string? ConstructedAliasLocation(Expression value, bool readOnly, DiagnosticBag diagnostics)
    {
        var source = LocationOperand(value);
        if(ConstructionLowering.IsStackOwner(source.Type))
        {
            return null;
        }

        if(readOnly)
        {
            using var throughBase = LocatingThroughBase(source);
            return ConstructedReadonlyLocation(source, diagnostics);
        }

        if(source is MemberAccessExpression
            && ConstructionField(source) is { Modifiers: { IsStatic: false, IsReadonly: false } }
            && (ConstructionLowering.Carries(TypeNameEmitter.Closed(source.Type)) || MayWriteConstructedContents(source)))
        {
            return ConstructedLocation(source, RenderLocation(source, diagnostics), diagnostics);
        }

        return ConstructedArrayElement(source, diagnostics) ?? ConstructedGetterLocation(source, diagnostics);
    }

    private static string? ConstructedGetterLocation(Expression source, DiagnosticBag diagnostics, bool readOnly = false)
    {
        var member = AsyncAccessors.Member(source);
        if(member is null || ConstructionLowering.GetterModifiers(member) is not { IsRef: true } modifiers
            || (modifiers.ReturnsReadonlyRef && !readOnly)
            || !ConstructionLowering.TracksGetter(member) || source is MemberAccessExpression { IsConditional: true })
        {
            return null;
        }

        var output = new CSharpWriter();
        var receiver = AsyncAccessorReceiver.ExplicitReceiver(source);
        if(receiver is not null && !IsPlainRead(receiver) && receiver is not ThisExpression
            && TryEmitWithAccessorLocation(receiver, following: null, output, diagnostics,
                (location, _) => emit(ShareAccessorReceiver($"{location}.Constructed"))))
        {
            return output.ToString();
        }

        emit(ShareAccessorReceiver(AccessorReceiverState(source, diagnostics)));
        return output.ToString();

        void emit(string? state)
        {
            var runtime = ConstructionLowering.Runtime();
            var key = ConstructionLowering.GetterKey(member);
            var before = state is null ? "" : $"{key}, {state}";
            var method = readOnly ? "ReadonlyGetterLocation" : "GetterLocation";
            var passing = readOnly ? "in" : "ref";
            output.Append($"{runtime}.{method}({runtime}.BeforeGetter({before}), {passing} {RenderLocation(source, diagnostics)}, {key})");
        }
    }

    private static InvocationExpression? ConstructionReferenceCall(Expression value)
    {
        var source = LocationOperand(value);
        return source is InvocationExpression { Method: { } method } call
            && UnitHoisting.ReplacementOf(call) is null
            && ConstructionLowering.TracksRefReturn(method) && TracksConstructionCall(call, method)
            ? call : null;
    }

    private static void EmitConstructionReferenceCall(
        InvocationExpression call, string state, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        using var throughBase = LocatingThroughBase(call);
        EmitCallWithBindings(call, () => EmitCall(call, writer, diagnostics, referenceConstruction: state), writer, diagnostics);
    }

    private static string RenderConstructionReferenceResult(
        InvocationExpression call, string operation, string passing, DiagnosticBag diagnostics, string? trailing = null, string? state = null)
    {
        state ??= TemporaryName();
        var writer = new CSharpWriter();
        var runtime = ConstructionLowering.Runtime();
        writer.Append($"{runtime}.{operation}({runtime}.Begin(out var {state}), {passing}");
        EmitConstructionReferenceCall(call, state, writer, diagnostics);
        writer.Append(trailing ?? "");
        writer.Append(")");
        return writer.ToString();
    }

    private static string? RenderConstructionReferenceArgument(
        Expression argument, string caller, int index, bool stateInCall, bool readOnly, DiagnosticBag diagnostics)
    {
        var source = LocationOperand(argument);
        if(readOnly)
        {
            return RenderReadonlyConstructionArgument(source, caller, index, diagnostics);
        }

        var runtime = ConstructionLowering.Runtime();
        if(ReturnedOwnerSlot(source, diagnostics) is var (value, state))
        {
            return $"{runtime}.ReferenceArgument(ref {value}, ref {state}, {caller}, {index})";
        }

        if(stateInCall && UsesStackConstructionState(source))
        {
            var storage = RenderLocation(source, diagnostics);
            if(ConstructionFlag(source, storage) is { } flag)
            {
                return $"{runtime}.ReferenceArgument(ref {storage}, ref {flag}, {caller}, {index})";
            }
        }

        var location = ConstructionReferenceCall(source) is { Method.Modifiers.ReturnsReadonlyRef: false } call
            ? RenderConstructionReferenceResult(call, "ResultLocation", "ref ", diagnostics)
            : ConstructedAliasLocation(source, readOnly: false, diagnostics);
        if(location is null && stateInCall && (ConstructionLowering.Carries(TypeNameEmitter.Closed(source.Type)) || MayWriteConstructedContents(source)))
        {
            location = ConstructedLocation(source, RenderLocation(source, diagnostics), diagnostics);
        }

        return location is null ? null : $"{runtime}.ReferenceArgument({location}, {caller}, {index})";
    }

    private static string? RenderReadonlyConstructionArgument(Expression source, string caller, int index, DiagnosticBag diagnostics)
    {
        using var throughBase = LocatingThroughBase(source);
        var runtime = ConstructionLowering.Runtime();
        if(ConstructionReferenceCall(source) is { } call)
        {
            return RenderConstructionReferenceResult(call, "ReadonlyReferenceArgument", "in ", diagnostics, $", {caller}, {index}");
        }

        if(ReturnedOwnerSlot(source, diagnostics, readOnly: true) is var (value, state))
        {
            return $"{runtime}.ReadonlyReferenceArgument(in {value}, ref {state}, {caller}, {index})";
        }

        if(source is FieldReferenceExpression || UsesStackConstructionState(source))
        {
            var storage = RenderLocation(source, diagnostics);
            if(ConstructionFlag(source, storage) is { } flag)
            {
                return $"{runtime}.ReadonlyReferenceArgument(in {storage}, ref {flag}, {caller}, {index})";
            }
        }

        return !ConstructionLowering.IsStackOwner(source.Type) && ConstructedReadonlyLocation(source, diagnostics) is { } location
            ? $"{runtime}.ReadonlyReferenceArgument({location}, {caller}, {index})"
            : null;
    }

    private static string? ConstructedReadonlyLocation(Expression source, DiagnosticBag diagnostics)
    {
        if(ConstructionLowering.IsStackOwner(source.Type))
        {
            return null;
        }

        var runtime = ConstructionLowering.Runtime();
        if(ConstructionReferenceCall(source) is { } call)
        {
            return RenderConstructionReferenceResult(call, "ReadonlyResultLocation", "in ", diagnostics);
        }

        if(ConstructedGetterLocation(source, diagnostics, readOnly: true) is { } getter)
        {
            return getter;
        }

        if(ConstructedArrayElement(source, diagnostics) is { } element)
        {
            return $"{runtime}.AsReadonly({element})";
        }

        if(source is MemberAccessExpression { Receiver: var owner } && owner is not ThisExpression
            && ConstructionField(source) is { } field && IsStructField(field)
            && ConstructedReadonlyLocation(owner, diagnostics) is { } enclosing)
        {
            var ownerType = TypeNameEmitter.Emit(owner.Type);
            var fieldType = TypeNameEmitter.Emit(source.Type);
            var member = StoredField.Name(field);
            return $"{runtime}.ProjectReadonly<{ownerType}, {fieldType}>({enclosing}, {ConstructionLowering.FieldKey(field)}, static (in {ownerType} value) => ref value.{member})";
        }

        var storage = RenderLocation(source, diagnostics);
        if(CaptureConstructionReceiver(source, storage) is { } held)
        {
            return $"({held.Receiver} is var {held.Capture} ? {runtime}.LocateReadonly(in {held.Value}, ref {held.Flag}) : default)";
        }

        return ConstructionFlag(source, storage) is { } flag ? $"{runtime}.LocateReadonly(in {storage}, ref {flag})" : null;
    }

    private static bool UsesStackConstructionState(Expression source)
    {
        return source switch
        {
            LocalReferenceExpression or ThisExpression or BackingFieldReferenceExpression => true,
            FieldReferenceExpression field => IsStructField(field.Field),
            MemberAccessExpression { Receiver: var owner } when ConstructionField(source) is { } field && IsStructField(field)
                => UsesStackConstructionState(owner),
            _ => false,
        };
    }

    private static void EmitReturnedLocation(Expression value, IMistType? slot, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(constructionCall is { } call && TryEmitConstructionReferenceReturn(value, call, writer, diagnostics))
        {
            return;
        }

        if(ReturnedLoanCall(value) is not null || ForwardedBorrow(value) is not null)
        {
            EmitLocation(value, writer, diagnostics, readOnly: true);
        }
        else if(!CapturedReceivers.CarriesReceiverStorage(value.Type, throughReturn: true)
            || !EmitTrackedReceiverLocation(value, writer, diagnostics, readOnly: false))
        {
            EmitEntering(value, slot, writer, diagnostics);
        }
    }

    private static bool TryEmitConstructionReferenceReturn(
        Expression value, string destination, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var source = LocationOperand(value);
        if(ReturnedLoanCall(source) is not null || ForwardedBorrow(source) is not null)
        {
            return false;
        }

        var readOnly = carrierScope?.ReturnsReadonlyReference ?? constructionReturnsReadonlyReference;
        var runtime = ConstructionLowering.Runtime();
        var passing = readOnly ? "in" : "ref";
        var operation = readOnly ? "ReturnReadonlyReference" : "ReturnReference";
        if(ConstructionReferenceCall(source) is { } call)
        {
            var state = TemporaryName();
            var forward = readOnly ? "ForwardReadonlyReference" : "ForwardReference";
            writer.Append($"{runtime}.{forward}({destination}, {runtime}.Begin(out var {state}), {passing} ");
            EmitConstructionReferenceCall(call, state, writer, diagnostics);
            writer.Append(")");
            return true;
        }

        var storage = RenderLocation(source, diagnostics);
        var flag = ConstructionFlag(source, storage);
        var needsPair = flag is null || (source is MemberAccessExpression { Receiver: var owner } && !IsPlainRead(owner) && owner is not ThisExpression);
        if(needsPair && AliasTransfer(source, readOnly, diagnostics) is { } transfer)
        {
            writer.Append(transfer(destination));
            return true;
        }

        if(flag is null)
        {
            return false;
        }

        if(CaptureConstructionReceiver(source, storage) is { } held)
        {
            var unsafeType = TypeNames.Of("System.Runtime.CompilerServices.Unsafe");
            writer.Append($"({held.Receiver} is var {held.Capture} ? ref {runtime}.{operation}({destination}, {passing} {held.Value}, ref {held.Flag})"
                + $" : ref {unsafeType}.NullRef<{TypeNameEmitter.Emit(source.Type)}>())");
        }
        else
        {
            writer.Append($"{runtime}.{operation}({destination}, {passing} {storage}, ref {flag})");
        }

        return true;
    }
}