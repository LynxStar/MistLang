using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

/// <summary>
/// The value a value-routed slot carries at run time, as C#: a literal is itself, a dependent parameter is
/// its own read, and a capture is its initializer written where the node that owns it consumes it. A
/// method's inferred parameter is the one capture consumed away from its owner, so it is read back
/// through the argument that carries it, and that argument is bound once when reading it twice would run
/// it twice; a capture no argument carries is read from the local its owner kept it in. An extension
/// block's own parameter is read through the receiver that closed it, as its
/// length or its hidden field. The hidden argument comes first in the C# call, so the receiver and every
/// argument written before the carrier are bound with it, in source order, or they would run after it; a
/// receiver passed by location keeps its storage. A method group has no argument yet, so its lambda reads each slot from
/// the delegate's parameter that carries it, or from the receiver bound when the group was formed. A value-routed type's
/// deferred initializers run with the type as the enclosing one, so a static call they make finds its owner's closing.
/// </summary>
internal static partial class BodyEmitter
{
    [ThreadStatic]
    private static IMistType? patternSubject;

    [ThreadStatic]
    private static IMistType? matchedSubject;

    [ThreadStatic]
    private static IMistType? heldSubject;

    [ThreadStatic]
    private static bool copiedOptionalSubject;

    internal static IDisposable Subject(IMistType? type, bool copiedOptional = false)
    {
        return new PatternSubject(type, type, copiedOptional);
    }

    internal static IDisposable Subject(IMistType? type, IMistType? matched)
    {
        return new PatternSubject(type, matched, copiedOptional: false);
    }

    private static IDisposable EntrySubject(IMistType constituent, UnionType union)
    {
        return UnionStorage.AsksObject(union, constituent) ? Subject(UnknownType.Instance) : new PatternSubject(patternSubject, constituent, copiedOptional: false,
            UnionCarrierEmitter.AnswersForEveryEntry(union, constituent) ? union : null);
    }

    private sealed class PatternSubject : IDisposable
    {
        private readonly IMistType? previous;
        private readonly IMistType? previousMatched;
        private readonly IMistType? previousHeld;
        private readonly bool previousCopiedOptional;

        public PatternSubject(IMistType? type, IMistType? matched, bool copiedOptional, IMistType? held = null)
        {
            previous = patternSubject;
            previousMatched = matchedSubject;
            previousHeld = heldSubject;
            previousCopiedOptional = copiedOptionalSubject;
            patternSubject = type;
            matchedSubject = matched;
            heldSubject = held ?? matched ?? type;
            copiedOptionalSubject = copiedOptional;
        }

        public void Dispose()
        {
            patternSubject = previous;
            matchedSubject = previousMatched;
            heldSubject = previousHeld;
            copiedOptionalSubject = previousCopiedOptional;
        }
    }

    internal static IDisposable? Within(MemberType type)
    {
        return SlotRoutes.Carried(type).Count > 0 ? new Enclosing(type) : null;
    }

    private sealed class Enclosing : IDisposable
    {
        private readonly IMistType? previous;

        public Enclosing(MemberType type)
        {
            previous = EnclosingType;
            EnclosingType = type;
        }

        public void Dispose()
        {
            EnclosingType = previous;
        }
    }

    internal static string? SlotValue(IMistType argument, DiagnosticBag? diagnostics)
    {
        if(StoredValue(argument) is { } stored)
        {
            return stored;
        }

        return TypeNameEmitter.Closed(argument) switch
        {
            LiftedType lifted => DependentCarrierNames.Literal(lifted.Value),
            TypeParameter parameter => DependentCarrierNames.ValueRead(parameter),
            CapturedValue captured => QueriedValues.Captured(
                captured.Capture, Keyword(captured.Capture), Evaluation(captured.Capture, AssignmentPrecedence, diagnostics ?? new DiagnosticBag())),
            _ => null,
        };
    }

    private static string? ProjectedValue(IMistType declaring, LookupResult? member, DiagnosticBag diagnostics)
    {
        return ProjectedValue(declaring, (member as PropertyResult)?.Property.ProjectedParameter, diagnostics);
    }

    private static string? ProjectedValue(IMistType declaring, TypeParameter? parameter, DiagnosticBag diagnostics)
    {
        return parameter is not null
            && SlotRoutes.IsValueRouted(parameter)
            && Unaliased(TypeNameEmitter.Closed(declaring)) is ConstructedType closing
            && SlotRoutes.Argument(closing, parameter) is { } argument
                ? SlotValue(argument, diagnostics)
                    ?? EmissionDiagnostics.Fallback("slot value", $"{TypeDisplay.Mist(closing)}.{parameter.Name}", "default")
                : null;
    }

    internal static List<string> BaseSlotValues(IMistType? closing, DiagnosticBag? diagnostics)
    {
        return SlotValues(closing, diagnostics, nominal: closing is not null && !UnionSpecialization.Opens(closing) ? SlotRoutes.Closing(closing) : null);
    }

    internal static List<string> SlotValues(IMistType? closing, DiagnosticBag? diagnostics, string? receiver = null, string? unnamed = null, ConstructedType? nominal = null)
    {
        var values = new List<string>();

        if(SlotRoutes.Closing(closing) is not { } constructed)
        {
            values.AddRange(ClosingWitnesses.Stored(closing).Select(SlotReach.Read));
            return values;
        }

        foreach(var slot in SlotRoutes.ValueRouted(constructed.Definition))
        {
            var argument = SlotRoutes.Argument(constructed, slot);
            values.Add(argument switch
            {
                null => EmissionDiagnostics.Fallback("slot value", slot.Name, "default"),
                _ when receiver is not null && TypeNameEmitter.Closed(argument) is TypeParameter carried && SlotRoutes.IsValueRouted(carried) && carried.DeclaringType is not AbstractType
                    => $"{receiver}.{SlotRoutes.Hidden(carried)}",
                UnknownType or UnknownValueType when unnamed is not null => unnamed,
                _ => SlotValue(argument, diagnostics) ?? EmissionDiagnostics.Fallback("slot value", $"{TypeDisplay.Mist(constructed)}.{slot.Name}", "default"),
            });
        }

        foreach(var parameter in ClosingWitnesses.Stored(constructed.Definition))
        {
            var argument = WitnessArgument(constructed, parameter);
            values.Add(receiver is not null && TypeNameEmitter.Closed(argument) is TypeParameter carried && ClosingWitnesses.IsWitnessed(carried)
                ? ClosingWitnesses.Passed($"{receiver}.{ClosingWitnesses.Name(carried)}", carried, parameter)
                : Witness(argument, diagnostics, slot: parameter, nominal: nominal is null ? null : WitnessArgument(nominal, parameter)));
        }

        return values;
    }

    private static List<string> CreationSlotValues(IMistType written, DiagnosticBag diagnostics)
    {
        using var leaving = SlotReach.OfPassed(written);
        return SlotValues(Unaliased(TypeNameEmitter.Closed(written)), diagnostics);
    }

    internal static IMistType WitnessArgument(ConstructedType closing, TypeParameter parameter)
    {
        return SlotRoutes.Argument(closing, parameter) ?? parameter;
    }

    private static TypeParameter? RoutedTypeValue(IMistType type)
    {
        return SlotRoutes.ValueRouted(type) is [var routed, ..] ? routed : null;
    }

    internal static IMistType Unaliased(IMistType type)
    {
        return type switch
        {
            TypeAlias { AliasedType: { } aliased } => Unaliased(aliased),
            RefinedType refined => Unaliased(refined.BaseType),
            _ => type,
        };
    }

    internal static (IReadOnlyList<IMistType> Arguments, IReadOnlyList<TypeParameter> Parameters, Method Method)? CallTypeArguments(
        InvocationExpression invocation)
    {
        if(invocation.Method is not { } method)
        {
            return null;
        }

        var written = invocation.Receiver switch
        {
            MemberAccessExpression access => access.TypeArguments,
            MethodReferenceExpression reference => reference.TypeArguments,
            _ => [],
        };

        return CallTypeArguments(method, written);
    }

    internal static (IReadOnlyList<IMistType> Arguments, IReadOnlyList<TypeParameter> Parameters, Method Method) CallTypeArguments(
        Method method, IReadOnlyList<IMistType> written)
    {
        var (arguments, parameters) = ExtensionBlockEmitter.CallTypeArguments(method, written);

        return (arguments, parameters ?? method.TypeParametersList, method);
    }

    private static IEnumerable<(TypeParameter Slot, IMistType? Argument)> RoutedCallSlots(
        IReadOnlyList<IMistType> arguments, IReadOnlyList<TypeParameter> parameters)
    {
        for(var i = 0; i < parameters.Count; i++)
        {
            if(SlotRoutes.IsValueRouted(parameters[i]))
            {
                yield return (parameters[i], i < arguments.Count ? TypeNameEmitter.Closed(arguments[i]) : null);
            }
        }
    }

    internal static List<string> CallSlotArguments(InvocationExpression invocation, DiagnosticBag diagnostics)
    {
        var hidden = new List<string>();

        if(CallTypeArguments(invocation) is not var (typeArguments, parameters, method))
        {
            return hidden;
        }

        hidden.AddRange(OwnerSlotArguments(
            method, invocation.Receiver is MemberAccessExpression access ? access.Receiver : null, diagnostics, selected: invocation.DefaultClosing));

        foreach(var (slot, argument) in RoutedCallSlots(typeArguments, parameters))
        {
            hidden.Add(argument switch
            {
                CapturedValue captured when !invocation.Captures.Contains(captured.Capture) => ReadThroughReceiver(invocation, slot)
                    ?? ReadThroughArgument(invocation, captured)
                    ?? KeptLocal(captured.Capture)
                    ?? EmissionDiagnostics.Fallback("inferred slot value", $"{method.Name}.{slot.Name}", "default"),
                UnknownType or UnknownValueType => ReadThroughReceiver(invocation, slot)
                    ?? EmissionDiagnostics.Fallback("inferred slot value", $"{method.Name}.{slot.Name}", "default"),
                not null when SlotValue(argument, diagnostics) is { } value => value,
                _ => EmissionDiagnostics.Fallback("slot value", $"{method.Name}.{slot.Name}", "default"),
            });
        }

        var witnessed = WitnessedCallSlots(typeArguments, parameters).ToList();
        var opened = witnessed.Exists(slot => TypeParameterOccurrences.BearsUnknown(slot.Argument)) ? UnknownLocationRelays.Of(invocation)?.Opened : null;
        foreach(var (slot, argument) in witnessed.Where(each => opened?.Contains(each.Parameter) != true))
        {
            hidden.Add(Witness(argument, diagnostics, captured => invocation.Captures.Contains(captured.Capture)
                ? null
                : ReadThroughArgument(invocation, captured) ?? KeptLocal(captured.Capture), slot));
        }

        return hidden;
    }

    private static IEnumerable<(TypeParameter Parameter, IMistType Argument)> WitnessedCallSlots(
        IReadOnlyList<IMistType> arguments, IReadOnlyList<TypeParameter> parameters)
    {
        for(var i = 0; i < parameters.Count && i < arguments.Count; i++)
        {
            if(!parameters[i].IsDependent && ClosingWitnesses.IsWitnessed(parameters[i]))
            {
                yield return (parameters[i], arguments[i]);
            }
        }
    }

    private static IEnumerable<CapturedValue> WitnessCaptures(IMistType argument)
    {
        var layout = new WitnessLayout();
        layout.Walk(argument);
        return layout.Parts.Concat(layout.Lengths).Select(part => part.Argument).OfType<CapturedValue>();
    }

    internal static bool CarriesSlots(FunctionReferenceExpression reference)
    {
        var (typeArguments, parameters, method) = CallTypeArguments(reference.Method, reference.TypeArguments);

        return RoutedCallSlots(typeArguments, parameters).Any()
            || WitnessedCallSlots(typeArguments, parameters).Any()
            || (AbstractDispatch.HiddenSlots(method).Count > 0 && (AbstractDispatch.RouteName(method, reference.Receiver) is not null
                || AbstractDispatch.Answer(method, AbstractDispatch.Held(reference.Receiver, ImplicitReceiver), reference.Receiver) is null))
            || AbsorbingStaticHolder(method, reference.Receiver) is not null
            || (method is { Modifiers.IsStatic: true, DeclaringType: MemberType owner } && SlotRoutes.Carried(owner).Count > 0);
    }

    internal static List<string> GroupSlotArguments(
        FunctionReferenceExpression reference, IReadOnlyList<string> arguments, string? receiver, IReadOnlyList<string>? absorbingArguments = null)
    {
        var (typeArguments, parameters, method) = CallTypeArguments(reference.Method, reference.TypeArguments);
        var hidden = OwnerSlotArguments(method, reference.Receiver, diagnostics: null, receiver, absorbingArguments, reference.DefaultClosing);

        foreach(var (slot, argument) in RoutedCallSlots(typeArguments, parameters))
        {
            hidden.Add(argument switch
            {
                CapturedValue captured => ReadThroughBoundReceiver(method, slot, receiver)
                    ?? ReadThroughDelegateArgument(method, slot, arguments)
                    ?? evaluated?.GetValueOrDefault(captured.Capture)
                    ?? KeptLocal(captured.Capture)
                    ?? SlotValue(argument, diagnostics: null)
                    ?? EmissionDiagnostics.Fallback("inferred slot value", $"{method.Name}.{slot.Name}", "default"),
                UnknownType or UnknownValueType => ReadThroughBoundReceiver(method, slot, receiver)
                    ?? ReadThroughDelegateArgument(method, slot, arguments)
                    ?? EmissionDiagnostics.Fallback("inferred slot value", $"{method.Name}.{slot.Name}", "default"),
                not null when SlotValue(argument, diagnostics: null) is { } value => value,
                _ => EmissionDiagnostics.Fallback("slot value", $"{method.Name}.{slot.Name}", "default"),
            });
        }

        foreach(var (slot, argument) in WitnessedCallSlots(typeArguments, parameters))
        {
            hidden.Add(Witness(argument, diagnostics: null, captured => evaluated?.GetValueOrDefault(captured.Capture) ?? KeptLocal(captured.Capture), slot));
        }

        return hidden;
    }

    private static List<string> OwnerSlotArguments(
        Method method, Expression? receiver, DiagnosticBag? diagnostics, string? bound = null, IReadOnlyList<string>? absorbingArguments = null,
        IMistType? selected = null)
    {
        var hidden = AbstractDispatch.Values(method, receiver, ImplicitReceiver, diagnostics, bound, selected);

        if(method is not { Modifiers.IsStatic: true, DeclaringType: MemberType declaring })
        {
            return hidden;
        }

        var absorbing = AbsorbingStaticHolder(method, receiver);
        if(absorbing is not null && ReferenceEquals(CopiedStaticOwner(declaring, receiver), absorbing))
        {
            receiver = null;
        }

        var owner = absorbing ?? declaring;
        if(SlotRoutes.Carried(owner).Count == 0)
        {
            return hidden;
        }

        if(absorbingArguments is not null)
        {
            hidden.AddRange(absorbingArguments);
            return hidden;
        }

        hidden.AddRange(StaticOwnerValues(owner, receiver, diagnostics));
        var factories = StaticHolders.AbsorbingFactories(absorbing);
        if(factories.Count > 0)
        {
            var closing = receiver is TypeReferenceExpression reference ? WrittenClosing(owner, reference) : OpenStaticOwner(owner);
            hidden.AddRange(ConstructorWitnesses.Arguments(factories, closing));
        }

        return hidden;
    }

    internal static IMistType OpenStaticOwner(MemberType owner)
    {
        return SlotRoutes.ClosingFrom(EnclosingType ?? FieldReceiver.Emitting, owner) ?? new ConstructedType(owner, owner.TypeParametersList);
    }

    internal static IEnumerable<string> StaticOwnerValues(MemberType owner, Expression? receiver, DiagnosticBag? diagnostics)
    {
        var closing = receiver switch
        {
            TypeReferenceExpression reference => WrittenClosing(owner, reference) as ConstructedType,
            null => SlotRoutes.ClosingFrom(EnclosingType ?? (owner is ClassType ? FieldReceiver.Emitting : null), owner),
            _ => null,
        };

        using var leaving = receiver is TypeReferenceExpression { ReferencedType: { } written } ? SlotReach.OfPassed(written) : null;
        return closing is null || HoldsContestedSlots(owner, receiver) ? HiddenReads(owner) : SlotValues(closing, diagnostics, unnamed: "default", nominal: NominalClosing(owner, receiver));
    }

    private static bool HoldsContestedSlots(MemberType owner, Expression? receiver)
    {
        return receiver is null && IsWritten(owner) && SlotRoutes.Carried(owner).Any(SlotReach.IsContested);
    }

    private static bool IsWritten(MemberType owner)
    {
        return ReferenceEquals(owner, EnclosingType ?? FieldReceiver.Emitting);
    }

    internal static StructType? AbsorbingStaticHolder(Method method, Expression? receiver)
    {
        if(method is { Modifiers.IsStatic: true, DeclaringType: { } declaring } && CopiedStaticOwner(declaring, receiver) is { } copy)
        {
            return StaticHolders.AbsorbingHolder(method, copy);
        }

        return StaticHolders.AbsorbingHolder(method, StaticThrough(receiver));
    }

    internal static bool AbsorbsPlainStatic(Method method, Expression? receiver)
    {
        return method is { Modifiers.IsStatic: true, DeclaringType: StructType declaring } && ClosingWitnesses.ConstructsPlain(declaring)
            && StaticThrough(receiver) is StructType absorbing && !ReferenceEquals(absorbing, declaring) && UnsafeReach.DerivesFrom(absorbing, declaring);
    }

    private static MemberType? StaticThrough(Expression? receiver)
    {
        var through = receiver switch
        {
            TypeReferenceExpression reference => Unaliased(TypeNameEmitter.Closed(reference.ReferencedType)),
            null => EnclosingType ?? FieldReceiver.Emitting,
            _ => null,
        };

        return (through is ConstructedType constructed ? constructed.Definition : through) as MemberType;
    }

    internal static IEnumerable<string> HiddenReads(MemberType owner)
    {
        var own = IsWritten(owner);
        return SlotRoutes.Carried(owner).Select(slot => slot.IsDependent
            ? DependentCarrierNames.ValueRead(own && SlotReach.IsContested(slot) ? slot.Settled : slot) ?? EmissionDiagnostics.Fallback("slot value", $"{owner.Name}.{slot.Name}", "default")
            : SlotReach.Read(slot));
    }

    private static string? ReadThroughReceiver(InvocationExpression invocation, TypeParameter slot)
    {
        return ReceiverRead(invocation, slot) is var (receiver, member) ? $"{RenderAt(receiver, PostfixPrecedence, new DiagnosticBag())}.{member}" : null;
    }

    private static string? ReadThroughArgument(InvocationExpression invocation, CapturedValue captured)
    {
        if(CarryingArgument(invocation, captured) is not var (argument, closing, slot))
        {
            return null;
        }

        var receiver = RenderAt(argument, PostfixPrecedence, new DiagnosticBag());

        if(AbstractClosingEmitter.Closing(closing) is not null && AbstractClosingEmitter.Closing(ProgramAnalysis.Rules.SlotReads.Receiving(argument.Type)) is { } held)
        {
            return AbstractClosingEmitter.Read(held, slot, receiver, diagnostics: null);
        }

        var member = LengthErasure.IsLengthIndexed(closing) ? "Length" : SlotRoutes.Hidden(slot);
        return $"{receiver}.{member}";
    }

    private static (Expression Argument, ConstructedType Closing, TypeParameter Slot)? CarryingArgument(
        InvocationExpression invocation, CapturedValue captured)
    {
        for(var i = 0; i < invocation.Arguments.Count; i++)
        {
            var closed = invocation.ParameterTypes is { } types && i < types.Count ? types[i] : invocation.Arguments[i].Type;

            if(Unaliased(TypeNameEmitter.Closed(closed)) is not ConstructedType closing || closing.Definition is not IHasTypeParameters generic)
            {
                continue;
            }

            foreach(var slot in generic.TypeParametersList)
            {
                if(slot.Ordinal < closing.TypeArguments.Count
                    && ReferenceEquals(closing.TypeArguments[slot.Ordinal], captured)
                    && (LengthErasure.IsLengthIndexed(closing) || SlotRoutes.IsValueRouted(slot)))
                {
                    return (invocation.Arguments[i], closing, slot);
                }
            }
        }

        return null;
    }

    private static string? ReadThroughBoundReceiver(Method method, TypeParameter slot, string? receiver)
    {
        return receiver is not null && ReceiverMember(method, slot) is { } member ? $"{receiver}.{member}" : null;
    }

    private static string? ReadThroughDelegateArgument(Method method, TypeParameter slot, IReadOnlyList<string> arguments)
    {
        return CarryingParameter(method, slot) is var (ordinal, closing, carried) && ordinal < arguments.Count
            ? $"{arguments[ordinal]}.{CarriedMember(closing, carried)}"
            : null;
    }

    internal static string? OperandRead(Method method, TypeParameter slot)
    {
        return CarryingParameter(method, slot) is var (ordinal, closing, carried)
            ? $"{IdentifierSpelling.Of(method.ParametersList[ordinal].Name)}.{CarriedMember(closing, carried)}"
            : null;
    }

    private static string CarriedMember(ConstructedType closing, TypeParameter carried)
    {
        return LengthErasure.IsLengthIndexed(closing) ? "Length" : SlotRoutes.Hidden(carried);
    }

    private static (int Ordinal, ConstructedType Closing, TypeParameter Carried)? CarryingParameter(Method method, TypeParameter slot)
    {
        for(var i = 0; i < method.ParametersList.Count; i++)
        {
            var type = Unaliased(TypeNameEmitter.Closed(method.ParametersList[i].Type));

            if(ClosingWitnesses.IsLent(slot) && SlotRoutes.Enclosed(type) is { } lent && ClosingWitnesses.Stored(lent).Contains(slot) && ReferenceEquals(SlotRoutes.Argument(type, slot), slot))
            {
                return (i, lent, slot);
            }

            if(type is MemberType nested && SlotRoutes.ValueRouted(nested).FirstOrDefault(carried => ReferenceEquals(SlotRoutes.Argument(nested, carried), slot)) is { } own)
            {
                return (i, new ConstructedType(nested, nested.TypeParametersList), own);
            }

            if(type is not ConstructedType closing || closing.Definition is not IHasTypeParameters generic)
            {
                continue;
            }

            for(var k = 0; k < closing.TypeArguments.Count && k < generic.TypeParametersList.Count; k++)
            {
                if(ReferenceEquals(closing.TypeArguments[k], slot)
                    && (LengthErasure.IsLengthIndexed(closing) || SlotRoutes.IsValueRouted(generic.TypeParametersList[k]) || ClosingWitnesses.IsWitnessed(generic.TypeParametersList[k])))
                {
                    return (i, closing, generic.TypeParametersList[k]);
                }
            }

            if(SlotRoutes.ValueRouted(closing).FirstOrDefault(carried => ReferenceEquals(SlotRoutes.Argument(closing, carried), slot)) is { } enclosing)
            {
                return (i, closing, enclosing);
            }
        }

        return null;
    }

    private static (Expression Receiver, string Member)? ReceiverRead(InvocationExpression invocation, TypeParameter slot)
    {
        return invocation is { Receiver: MemberAccessExpression { Receiver: var receiver and not TypeReferenceExpression }, Method: { } method }
            && ReceiverMember(method, slot) is { } member
                ? (receiver, member)
                : null;
    }

    private static string? ReceiverMember(Method method, TypeParameter slot)
    {
        if(method is not { Modifiers.IsStatic: false, ClosedBlock: { } block } || SlotRoutes.ReceiverSlot(block, slot) is not var (open, carried))
        {
            return null;
        }

        return LengthErasure.IsLengthIndexed(open) ? "Length"
            : SlotRoutes.IsValueRouted(carried) ? SlotRoutes.Hidden(carried)
            : null;
    }

    private static Expression? Carrier(InvocationExpression invocation, TypeParameter slot, IMistType? argument)
    {
        return argument switch
        {
            CapturedValue captured when invocation.Captures.Contains(captured.Capture) => (captured.Capture.Initializer as MemberAccessExpression)?.Receiver,
            CapturedValue captured => ReceiverRead(invocation, slot)?.Receiver ?? CarryingArgument(invocation, captured)?.Argument ?? Owning(invocation, captured.Capture),
            UnknownType or UnknownValueType => ReceiverRead(invocation, slot)?.Receiver,
            _ => null,
        };
    }

    private static Expression? Owning(InvocationExpression invocation, SlotCapture capture)
    {
        var parts = invocation.Receiver is MemberAccessExpression { Receiver: var receiver and not TypeReferenceExpression }
            ? invocation.Arguments.Prepend(receiver)
            : invocation.Arguments;

        return KeptLocal(capture) is null
            ? null
            : parts.FirstOrDefault(part => BodyWalker.DescendantsAndSelf(part).Any(node => SlotCapture.Of(node).Contains(capture)));
    }

    internal static bool IsPlainRead(Expression expression)
    {
        return expression switch
        {
            ImplicitConversionExpression conversion => IsPlainRead(conversion.Operand),
            MemberAccessExpression { Member: FieldResult } access => IsPlainRead(access.Receiver),
            _ => InstanceSlotReads.IsPlainRead(expression),
        };
    }
}