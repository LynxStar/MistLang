using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    [ThreadStatic]
    private static string? constructionCall;

    internal static IDisposable EnterConstructionCall(string? name)
    {
        var previous = constructionCall;
        constructionCall = name;
        return new ConstructionCallScope(previous);
    }

    private sealed class ConstructionCallScope(string? previous) : IDisposable
    {
        public void Dispose()
        {
            constructionCall = previous;
        }
    }

    private static string? ConstructionFlag(Expression place, string storage)
    {
        if(place is LocalReferenceExpression local)
        {
            return ConstructionLowering.FlagOf(local.Local);
        }

        if(place is ThisExpression)
        {
            return constructionReceiver;
        }

        if(place is BackingFieldReferenceExpression { Property: var property })
        {
            return ConstructionLowering.TracksPropertyStorage(property) ? PropertyStorageState(property, storage, constructionReceiver) : null;
        }

        if(ConstructionField(place) is not { } field)
        {
            return null;
        }

        var fieldName = StoredField.Name(field);
        if(!storage.EndsWith("." + fieldName, StringComparison.Ordinal))
        {
            return null;
        }

        var type = TypeNameEmitter.Closed(place.Type);
        var receiver = storage[..^(fieldName.Length + 1)];
        if(ConstructionLowering.Tracks(field, type) || ConstructionLowering.TracksInstance(field, type))
        {
            return $"{receiver}.{ConstructionLowering.FieldName(field)}";
        }

        if(IsStructField(field))
        {
            var owner = place is MemberAccessExpression access ? ConstructionFlag(access.Receiver, receiver) : constructionReceiver;
            if(owner is not null)
            {
                return $"{ConstructionLowering.Runtime()}.State.Field(ref {owner}, {ConstructionLowering.FieldKey(field)})";
            }
        }

        return null;
    }

    private static void EmitConstructionLocalCall(
        InvocationExpression invocation, Method method, string? construction, bool returnsConstruction,
        CSharpWriter writer, DiagnosticBag diagnostics)
    {
        writer.Append($"{LocalFunctionEmitter.ConstructionName(method)}({ConstructionCallArgument(construction, returnsConstruction)}");
        if(StructReceivers.LocalPassing(method, EnclosingType) is not null || HasArguments(invocation.Arguments, invocation.Parameters))
        {
            writer.Append(", ");
        }

        EmitArguments(invocation.Arguments, invocation.Parameters, invocation.ParameterTypes, writer, diagnostics, method, construction);
    }

    private static IDisposable? EnterCall(string? construction, CSharpWriter writer)
    {
        if(construction is null || !ConstructionLowering.WithinQuery)
        {
            return null;
        }

        writer.Append($"{ConstructionLowering.Runtime()}.Within({construction} => ");
        return new QueryCallScope(writer);
    }

    private sealed class QueryCallScope(CSharpWriter writer) : IDisposable
    {
        public void Dispose()
        {
            writer.Append(")");
        }
    }

    private static string BeginCall(string construction)
    {
        return ConstructionLowering.WithinQuery ? construction : $"{ConstructionLowering.Runtime()}.Begin(out var {construction})";
    }

    private static string ConstructionCallArgument(string? construction, bool returnsConstruction)
    {
        if(construction is null)
        {
            return $"default({ConstructionLowering.Runtime()}.Call)";
        }

        return returnsConstruction ? construction : BeginCall(construction);
    }

    private static bool TracksStructField(Field field, IMistType type)
    {
        return IsStructField(field) && ConstructionLowering.Carries(type);
    }

    private static bool IsStructField(Field field)
    {
        return field is { Modifiers.IsStatic: false, DeclaringType: StructType { IsSupplied: false, IsRef: false } };
    }

    private static Field? ConstructionField(Expression place)
    {
        return place switch
        {
            FieldReferenceExpression reference => reference.Field,
            MemberAccessExpression { IsConditional: false, Member: FieldResult result } => result.Field,
            _ => null,
        };
    }

    internal static void EmitConstructedStore(
        Expression value, IMistType type, string flag, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        writer.Append($"{ConstructionLowering.Runtime()}.Store(");
        EmitConstructionValue(value, type, writer, diagnostics);
        writer.Append($", out {flag})");
    }

    private static (string Receiver, string Capture, string Value, string Flag)? CaptureConstructionReceiver(
        Expression place, string storage, string? savedReceiver = null)
    {
        if(ConstructionField(place) is not { } field || IsStructField(field))
        {
            return null;
        }

        var separator = storage.LastIndexOf('.');
        if(separator < 0)
        {
            return null;
        }

        var receiver = storage[..separator];
        if(receiver is "this" or "base" || receiver == savedReceiver
            || (!receiver.Contains('(') && !ConstructionLowering.TracksInstance(field, TypeNameEmitter.Closed(place.Type))))
        {
            return null;
        }

        var capture = TemporaryName();
        var member = capture + storage[separator..];
        return ConstructionFlag(place, member) is { } flag ? (receiver, capture, member, flag) : null;
    }

    private static string? ConstructedLocation(
        Expression place, string storage, DiagnosticBag diagnostics, Expression? savedIndex = null, string? savedRoot = null)
    {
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

    private static void EmitConstructedArray(ArrayLiteralExpression array, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var element = TypeNameEmitter.Emit(array.ElementType);
        var runtime = ConstructionLowering.Runtime();
        writer.Append($"{runtime}.ArrayFrom(new ({element}, {runtime}.State)[] {{ ");
        EmitList.Separated(array.Elements, ", ", writer, value => EmitArgumentHandoff(
            value, array.ElementType, "", () => EmitConstructionValue(value, array.ElementType, writer, diagnostics), writer));
        writer.Append(" })");
    }

    internal static void EmitConstructionValue(Expression value, IMistType type, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(EmitDelegateEntry(value, type, writer, diagnostics, output => EmitConstructionValue(value, value.Type, output, diagnostics))
            || EmitConstructionConversion(value, type, writer, diagnostics))
        {
            return;
        }

        value = LocationOperand(value);
        var replaced = UnitHoisting.ReplacementOf(value);
        if(replaced is { Construction: { } stored })
        {
            writer.Append(stored);
            return;
        }

        var held = LifetimeLowering.LentAt(value) is { } lent ? LifetimeLowering.ConstructionOf(lent.Temp) : null;
        if(replaced is not null || held is not null)
        {
            EmitConstructionRead(value, type, held, writer, diagnostics);
            return;
        }

        if(ConstructionLowering.IsAliasRead(value))
        {
            EmitAliasRead(value, type, writer, diagnostics);
            return;
        }

        EmitConstructionSource(value, type, writer, diagnostics);
    }

    private static void EmitConstructionSource(Expression value, IMistType type, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(value is CoalesceExpression coalesce)
        {
            EmitConstructionCoalesce(coalesce, writer, diagnostics);
            return;
        }

        if(value is MemberAccessExpression { IsConditional: true } conditional
            && TryEmitConditionalConstructionRead(conditional, type, writer, diagnostics))
        {
            return;
        }

        if(TryEmitConstructionAccessorRead(value, type, writer, diagnostics))
        {
            return;
        }

        if(ConstructedArrayElement(value, diagnostics) is { } element)
        {
            writer.Append($"{ConstructionLowering.Runtime()}.Read({element})");
            return;
        }

        if(value is SwitchExpression choice)
        {
            EmitSwitch(choice, writer, diagnostics, construction: true);
            return;
        }

        if(value is ReplaceExpression replace && TryEmitMarkedStore(replace, output => TryEmitConstructedReplacement(replace, output, diagnostics), writer))
        {
            return;
        }

        if(value is AssignmentExpression assignment)
        {
            if(ConstructionLowering.ConstructionSetter(AsyncAccessors.Member(assignment.Target)) is { } setter
                && AsyncPromotion.IsPromoted(setter) && !(blockingAwaits && AsyncPromotion.RequiresSpecialAwait(assignment)))
            {
                EmitAwaitedConstruction(output => EmitDirect(assignment, output, diagnostics), writer);
                return;
            }

            if(TryEmitMarkedStore(assignment, output => TryEmitConstructedAssignment(assignment, assignment.Target, output, diagnostics), writer))
            {
                return;
            }
        }

        if(value is InvocationExpression awaited && TaskResult.Dropped(awaited) is { } task)
        {
            if(awaited.Receiver is MemberAccessExpression { IsConditional: true })
            {
                var present = TemporaryName();
                writer.Append($"({RenderAt(task, RelationalPrecedence, diagnostics)} is {{ }} {present} ? ");
                EmitAwaitedConstruction(output => output.Append(present), writer);
                writer.Append(" : default)");
            }
            else
            {
                EmitAwaitedConstruction(output => EmitExpression(task, output, diagnostics), writer);
            }

            return;
        }

        if(ConstructionReferenceCall(value) is { } reference)
        {
            writer.Append(RenderConstructionReferenceResult(reference, "Result", "", diagnostics));
            return;
        }

        if(value is InvocationExpression { Method: { } method } call && TracksConstructionCall(call, method)
            && ConstructionLowering.TracksReturn(method))
        {
            if(CompletesPromoted(call))
            {
                EmitAwaitedConstruction(output => EmitCall(call, output, diagnostics), writer);
                return;
            }

            if(!AsyncPromotion.EmitsAsync(method))
            {
                EmitCall(call, writer, diagnostics, returnsConstruction: true);
                return;
            }
        }

        if(value is InvocationExpression delegated
            && (EmitLocalReceiverLambdaCall(delegated, writer, diagnostics, returnsConstruction: true)
                || TryEmitConstructionDelegateCall(delegated, writer, diagnostics, returnsConstruction: true)))
        {
            return;
        }

        if(value is MemberAccessExpression { Receiver: var owner } && ConstructionField(value) is { } field
            && TracksStructField(field, TypeNameEmitter.Closed(value.Type)) && ConstructionLowering.Carries(owner.Type))
        {
            var argument = TemporaryName();
            writer.Append($"{ConstructionLowering.Runtime()}.ReadField(");
            EmitConstructionValue(owner, owner.Type, writer, diagnostics);
            writer.Append($", {ConstructionLowering.FieldKey(field)}, {argument} => ");
            using var bound = new BoundCallScope(new() { [owner] = argument });
            EmitEntering(value, type, writer, diagnostics);
            writer.Append(")");
            return;
        }

        if(value is NewExpression creation && ConstructionLowering.TracksStructFields(creation.Type)
            && (TrackedConstructor(creation) || creation.Initializer.Any(ConstructorInitializers.UsesReceiverState)))
        {
            var constructorCall = TemporaryName();
            using var entered = EnterCall(constructorCall, writer);
            writer.Append($"{ConstructionLowering.Runtime()}.Result({BeginCall(constructorCall)}, ");
            EmitNew(creation, writer, diagnostics, constructorCall);
            writer.Append(")");
            return;
        }

        if(value is DefaultExpression && DefaultSynthesis.DeclarationWithDefault(value.Type) is { } declaration
            && ConstructionLowering.TracksStructFields(declaration))
        {
            var state = TemporaryName();
            if(DefaultSynthesis.Expression(value.Type, state) is { } factory)
            {
                var construction = ConstructionLowering.Runtime();
                writer.Append($"{construction}.Result<{TypeNameEmitter.Emit(type)}>({construction}.Begin(out var {state}), ");
                using var bound = new BoundCallScope(new() { [value] = factory });
                EmitEntering(value, type, writer, diagnostics);
                writer.Append(")");
                return;
            }
        }

        EmitConstructionRead(value, type, state: null, writer, diagnostics);
    }

    private static void EmitConstructionRead(Expression value, IMistType type, string? state, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var payload = new CSharpWriter();
        if(LifetimeLowering.Active.EndsAtStatement(value))
        {
            EmitMarked(value, payload, diagnostics);
        }
        else
        {
            EmitEntering(value, type, payload, diagnostics);
        }

        var emitted = payload.ToString();
        var runtime = ConstructionLowering.Runtime();
        var flag = state ?? ConstructionFlag(value, emitted) ?? "true";
        if(state is null && CaptureConstructionReceiver(value, emitted) is { } held)
        {
            writer.Append($"({held.Receiver} is var {held.Capture} ? {runtime}.Read<{TypeNameEmitter.Emit(type)}>({held.Value}, {held.Flag}) : default)");
        }
        else
        {
            writer.Append($"{runtime}.Read<{TypeNameEmitter.Emit(type)}>({emitted}, {flag})");
        }
    }

    private static void EmitAwaitedConstruction(Action<CSharpWriter> task, CSharpWriter writer)
    {
        if(!blockingAwaits)
        {
            writer.Append("await ");
        }

        writer.Append($"{ConstructionLowering.Runtime()}.Await(");
        task(writer);
        writer.Append(blockingAwaits ? ").GetAwaiter().GetResult()" : ")");
    }

    private static bool TracksConstructionCall(InvocationExpression call, Method method)
    {
        if(ConstructionLowering.TracksCall(method))
        {
            return true;
        }

        var target = (call.Receiver as MemberAccessExpression)?.Receiver;
        var receiver = AbstractDispatch.Held(target, ImplicitReceiver);
        return ConstructionLowering.TracksAbstractDispatch(method)
            && AbstractDispatch.AnswerName(method, receiver, target) is null
            && AbstractDispatch.RestatedCallName(method, receiver) is null
            && (ConstructionLowering.TracksReturn(method) || ConstructionLowering.TracksRefReturn(method)
                || ConstructionLowering.TracksParameters(method)
                || HasAbstractReceiver(receiver) || ConstructionDispatch.Owner(call) is not null);
    }

    private static bool HasAbstractReceiver(IMistType? receiver)
    {
        return receiver is not null && Unaliased(OptionalPatternSubject(receiver) ?? TypeNameEmitter.Closed(receiver))
            is AbstractType or ConstructedType { Definition: AbstractType };
    }

    private static bool TryEmitConstructionLift(AsyncExpression lift, bool needsAwait, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(TaskResult.Of(lift.Type) is not { } result || !ConstructionLowering.Carries(result))
        {
            return false;
        }

        var runtime = ConstructionLowering.Runtime();
        writer.Append(needsAwait ? $"{runtime}.ScheduleAsync(async () => " : $"{runtime}.Schedule(() => ");
        var previous = blockingAwaits;
        blockingAwaits = false;
        try
        {
            using var emitting = Emitting(lift.Operand);
            if(!EmitScopedLift(lift, constructs: true, writer, diagnostics))
            {
                EmitConstructionValue(lift.Operand, result, writer, diagnostics);
            }
        }
        finally
        {
            blockingAwaits = previous;
        }

        writer.Append(")");
        return true;
    }

    private static bool EmitConstructionConversion(Expression value, IMistType type, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var operand = value;
        while(operand is ImplicitConversionExpression { Operator: null } conversion)
        {
            operand = conversion.Operand;
        }

        if(UnionMembers.Union(TypeNameEmitter.Closed(type)) is null
            || !ConstructionLowering.CarriesValue(operand)
            || TypeNameEmitter.Emit(operand.Type) == TypeNameEmitter.Emit(type))
        {
            return false;
        }

        var name = TemporaryName();
        var payload = new LocalReferenceExpression(operand.Node, new LocalVariable(name, operand.Type));
        writer.Append($"{ConstructionLowering.Runtime()}.Convert<{TypeNameEmitter.Emit(operand.Type)}, {TypeNameEmitter.Emit(type)}>(");
        EmitConstructionValue(operand, operand.Type, writer, diagnostics);
        writer.Append($", static {name} => ");
        EmitEntering(payload, type, writer, diagnostics);
        writer.Append(")");
        return true;
    }

    private static string RenderConstructionValue(Expression value, IMistType type, DiagnosticBag diagnostics)
    {
        var writer = new CSharpWriter();
        EmitConstructionValue(value, type, writer, diagnostics);
        return writer.ToString();
    }

    private static bool EmitConstructionAssignment(AssignmentExpression assignment, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(!assignment.IsCoalescing && assignment.Target is BackingFieldReferenceExpression backing
            && !ConstructionLowering.TracksPropertyStorage(backing.Property) && !OwnedTypes.IsValueHolder(backing.Type)
            && LocalLifetimes.IsRelevant(TypeNameEmitter.Closed(backing.Type)))
        {
            EmitReplacingAssignment(assignment, null, writer, diagnostics);
            return true;
        }

        if(TryEmitUntrackedPropertyStore(assignment, writer, diagnostics))
        {
            return true;
        }

        if(assignment.IsCoalescing)
        {
            return TryEmitCoalescingSetter(assignment, writer, diagnostics);
        }

        if(!TryEmitConstructedAssignment(assignment, assignment.Target, writer, diagnostics))
        {
            return false;
        }

        writer.Append(".Value");
        return true;
    }

    private static bool TryEmitConstructedAssignment(
        AssignmentExpression assignment, Expression target, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(assignment.IsCoalescing)
        {
            return false;
        }

        if(target is BackingFieldReferenceExpression backing && ConstructionLowering.TracksPropertyStorage(backing.Property))
        {
            EmitPropertyStorageStore(assignment, target, backing.Property, writer, diagnostics,
                replace: LocalLifetimes.IsRelevant(TypeNameEmitter.Closed(target.Type)));
            return true;
        }

        if(DropPropertyStore(target) is var (stored, held))
        {
            if(!ConstructionLowering.TracksPropertyStorage(stored))
            {
                return false;
            }

            EmitPropertyStorageStore(assignment, target, stored, writer, diagnostics, replace: true, flag: held);
            return true;
        }

        if(TryEmitConstructedSetter(assignment, target, writer, diagnostics)
            || TryEmitConstructedPropertyAssignment(assignment, target, writer, diagnostics))
        {
            return true;
        }

        if(target is not (LocalReferenceExpression or FieldReferenceExpression or MemberAccessExpression { Member: FieldResult } or IndexExpression)
            && !ReturnsLocation(target))
        {
            return false;
        }

        var closed = TypeNameEmitter.Closed(target.Type);
        var carries = ConstructionLowering.Carries(closed) || ConstructionLowering.MayHoldAlias(target);
        if(!carries && !MayWriteConstructedContents(target))
        {
            return false;
        }

        if(ConstructedLocation(target, RenderLocation(target, diagnostics), diagnostics) is not { } location)
        {
            return false;
        }

        var runtime = ConstructionLowering.Runtime();
        var input = new CSharpWriter();
        if(carries)
        {
            EmitConstructionValue(assignment.Value, target.Type, input, diagnostics);
        }
        else
        {
            input.Append($"{runtime}.Read<{TypeNameEmitter.Emit(target.Type)}>(");
            EmitEntering(assignment.Value, target.Type, input, diagnostics);
            input.Append(", false)");
        }

        var value = input.ToString();
        var take = Operands.Unwrapped(assignment.Value) is ReplaceExpression { IsTake: true };
        string? capture = null;
        if(!take && !blockingAwaits && ContainsAwait(assignment.Value))
        {
            (capture, location, _) = ReplayConstructionLocation(target, location, diagnostics);
            take = true;
        }

        if(capture is not null)
        {
            writer.Append($"({capture} ? ");
        }

        var arguments = take ? $"{value}, {location}" : $"{location}, {value}";
        var staticField = ConstructionField(target) is { Modifiers.IsStatic: true };
        var releasesClosedStatic = staticField && !ReferenceEquals(closed, target.Type) && ConstructionLowering.Tracks(closed);
        var end = "null";
        if(LifetimeLowering.Active.Replaces(assignment, out var owner) || releasesClosedStatic)
        {
            end = ConstructionRelease(closed, owner is Field || (owner is LocalVariable && LifetimeLowering.Active.Follows(owner)) ? LifetimeLowering.FlagOf(owner) : null);
        }
        else if(staticField && closed is TypeParameter)
        {
            end = $"{runtime}.ReleaseTracked";
        }

        var known = LifetimeLowering.Active.ConstructionBefore(assignment) == ConstructionFact.Constructed ? ", knownConstructed: true" : "";
        writer.Append($"{runtime}.{(take ? "TakeInto" : "Assign")}({arguments}, {end}{known})");

        if(capture is not null)
        {
            writer.Append(" : default)");
        }

        return true;
    }

    internal static bool StoresThroughState(Expression target)
    {
        return ConstructionLowering.Carries(TypeNameEmitter.Closed(target.Type)) || MayWriteConstructedContents(target) || RebindsCapturedStorage(target)
            || (AsyncAccessors.Member(target) is Property property
                && (ConstructionLowering.TracksSetterCall(property) || ConstructionLowering.TracksPropertyStorage(property)));
    }

    private static bool MayWriteConstructedContents(Expression target)
    {
        return target switch
        {
            LocalReferenceExpression local => ConstructionLowering.FlagOf(local.Local) is not null,
            FieldReferenceExpression reference => IsStructField(reference.Field) && constructionReceiver is not null,
            MemberAccessExpression { Receiver: var receiver } when ConstructionField(target) is { } field && IsStructField(field)
                => (receiver is ThisExpression ? constructionReceiver is not null : ConstructionLowering.Carries(TypeNameEmitter.Closed(receiver.Type)))
                    || MayWriteConstructedContents(receiver),
            InvocationExpression => ConstructionReferenceCall(target) is { Method.Modifiers.ReturnsReadonlyRef: false },
            _ when AsyncAccessors.Member(target) is { } member
                && ConstructionLowering.GetterModifiers(member) is { IsRef: true, ReturnsReadonlyRef: false }
                => ConstructionLowering.TracksGetter(member),
            _ => false,
        };
    }

    internal static string ConstructionRelease(IMistType type, string? flag = null)
    {
        type = TypeNameEmitter.Closed(type);
        var old = TemporaryName();
        var state = ConstructionLowering.CarriesFieldState(type) ? TemporaryName() : "_";
        var release = DropInsertion.EndChain(old, type, blocking: true, state);
        return flag is null
            ? $"{StaticUnlessOwing(release)}({old}, {state}) => {{ {release} }}"
            : $"({old}, {state}) => {{ if ({flag}) {{ {release} }} }}";
    }

    private static (string? Capture, string Location, string Storage) ReplayConstructionLocation(
        Expression target, string location, DiagnosticBag diagnostics)
    {
        if(ResumableLocationRoot(target) is not { } root)
        {
            return (null, location, RenderLocation(target, diagnostics));
        }

        var saved = CaptureLocationRoot(root, readOnly: false, diagnostics);
        var name = TemporaryName();
        using var restored = new BoundCallScope(new() { [saved.Operand] = saved.Access(name) });
        var storage = RenderLocation(target, diagnostics);
        var replayed = ConstructedLocation(target, storage, diagnostics, root as IndexExpression, name);
        return ($"{saved.Value} is var {name}", replayed ?? location, storage);
    }

    private static bool TryEmitMarkedStore(Expression store, Func<CSharpWriter, bool> emit, CSharpWriter writer)
    {
        var stored = new CSharpWriter();
        if(!emit(stored))
        {
            return false;
        }

        var marks = LifetimeLowering.MarksAfter(store);
        LifetimeLowering.Open(marks, writer);
        writer.Append(stored.ToString());
        LifetimeLowering.Close(marks, writer);
        return true;
    }
}