using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

/// <summary>
/// C# lets a generic member implement an interface's only when their constraints are identical, while Mist
/// admits an answer that requires less than its slot promises. Such an answer keeps its own constraints for
/// direct calls, and an EXPLICIT implementation, which inherits the interface's, forwards to it. The same
/// bridge serves an answer whose hidden channels -- default and constructor witnesses, context keys -- are
/// not the slot's, each mapped by its identity in <see cref="MethodEmitter.ForwardingArguments"/>.
/// </summary>
internal static class ConstraintSlotBridgeEmitter
{
    public static void Emit(ConcreteType type, CSharpWriter writer, DiagnosticBag diagnostics, ref bool anyEmitted,
        IReadOnlyCollection<(Method Slot, string Signature)>? explicitDispatchers = null, IReadOnlyList<IMistType>? reimplemented = null, VariadicUseRegistry? uses = null)
    {
        var fillers = ConformanceAnalyzer.Fillers(type).ToList();
        var bridged = (explicitDispatchers ?? []).Select(dispatch => dispatch.Signature).ToHashSet(StringComparer.Ordinal);

        var listed = AbstractInheritance.Reached(SlotLift.Reached(type), interner: null).ToList();
        var relisted = AbstractInheritance.Reached(reimplemented ?? [], interner: null)
            .Where(entry => !listed.Exists(each => ContextKeys.Same(each.Type, entry.Type))).ToList();

        foreach(var (reached, definition, substitution) in listed.Concat(relisted))
        {
            var interfaceName = TypeNameEmitter.Emit(SlotLift.Base(reached, type) ?? reached);
            var forwarded = new Dictionary<Method, Method>();

            foreach(var slot in definition.MethodsList)
            {
                if(slot.Modifiers.IsStatic
                    || SlotBridgeEmitter.Owns(type, reached, slot, substitution)
                    || PackSlotBridgeEmitter.Arguments(slot, substitution) is not null)
                {
                    continue;
                }

                var filler = ConformanceAnswers.Forwarded(EmissionFlow.Graphs.Clones, slot, substitution, fillers);

                if(filler?.Method is not { } source)
                {
                    continue;
                }

                var hidden = HiddenBelow(slot, source, substitution, fillers);
                if(type is ClassType && hidden
                    && QualifiedAnswers.Method(EmissionFlow.Graphs.Clones, type, reached, slot, substitution, interner: null) is { } qualified && !ReferenceEquals(qualified.DeclaringType, type))
                {
                    foreach(var arguments in UnionSpecialization.CopiesOf(slot, qualified))
                    {
                        using var copy = TypeEmitter.Copying(slot, qualified, arguments);
                        SlotBridgeBody.EmitForwarder(type, slot, qualified, interfaceName, substitution, bridged, writer, diagnostics, ref anyEmitted, uses: uses);
                    }

                    continue;
                }

                if(AbsorbedAbstracts.AnswersByMapping(type, reached, slot, substitution, source))
                {
                    if(type is ClassType conformer && hidden
                        && ConformanceAnswers.Mapped(type, reached, slot, substitution, source, interner: null) is { } mapping)
                    {
                        InheritedDefaultBridges.EmitInheritedMapping(conformer, mapping, interfaceName, writer, diagnostics, ref anyEmitted, uses);
                    }

                    continue;
                }

                if(AsyncPromotion.IsPromoted(source) || QualifiedAnswers.Method(EmissionFlow.Graphs.Clones, type, reached, slot, substitution, interner: null) is not null)
                {
                    continue;
                }

                var closing = TupleNameBridgeEmitter.Closing(type, definition, substitution);
                var retupled = TupleNameBridgeEmitter.Differ(slot, source, closing, filler.Substitution);
                var renamed = retupled || MemberAccessibility.Confines(source, type)
                    || (hidden && OverloadNames.Of(slot) is null && OverloadNames.Of(source) is null);
                var same = !Bridges(slot, source, substitution, filler.Substitution);
                var kept = relisted.Exists(entry => ReferenceEquals(entry.Type, reached)) && !(retupled && ReferenceEquals(source.DeclaringType, type));
                if(same && (!renamed || kept) && (SamePassing(slot, source)
                    || QualifiedAnswers.At(EmissionFlow.Graphs.Clones, type, reached, slot) is { Member: Method { DeclaringType: ConcreteType } }))
                {
                    continue;
                }

                foreach(var arguments in UnionSpecialization.CopiesOf(slot, source))
                {
                    using var copy = TypeEmitter.Copying(slot, source, arguments);
                    SlotBridgeBody.EmitForwarder(type, slot, source, interfaceName, renamed ? closing : substitution, bridged, writer, diagnostics, ref anyEmitted, uses: uses,
                        spell: parameter => PassedView(slot, source, parameter, filler.Substitution));
                    forwarded[slot] = source;
                }
            }

            ViewSlots.EmitAnswers(type, definition, interfaceName, substitution, forwarded.GetValueOrDefault, writer, ref anyEmitted);
        }
    }

    private static string? PassedView(Method slot, Method answer, Parameter parameter, TypeSubstitution inherited)
    {
        var target = answer.ParametersList[slot.ParametersList.IndexOf(parameter)];
        if(parameter.Modifier.IsRef || target.Modifier.IsRef || !IsNominalOnly(parameter.Type, target.Type, inherited))
        {
            return null;
        }

        using var closing = TypeNameEmitter.Substituting(inherited);
        var name = IdentifierSpelling.Of(parameter.Name);
        return DynamicOperands.Spells(target.Type) ? $"(object){name}"
            : BodyEmitter.Unaliased(TypeNameEmitter.Closed(target.Type)) is var taken && (taken is ITupleType || Indexability.ArrayElement(taken) is not null)
                ? $"({TypeNameEmitter.Emit(target.Type)}){name}" : null;
    }

    private static bool HiddenBelow(Method slot, Method source, TypeSubstitution substitution, List<ConformanceAnalyzer.Filler> fillers)
    {
        return fillers.TakeWhile(nearer => !ReferenceEquals(nearer.Method, source)).Any(nearer => nearer.Method is { } method && method.Name == source.Name
                && InheritedConditions.SetApart(method, source)
                && SlotSignatures.Answers(EmissionFlow.Graphs.Clones, slot, method, substitution, nearer.Substitution, interner: null));
    }

    /// <summary>Whether a forwarder answers the slot, other than one <see cref="ReplacesDefault"/> writes only because the abstract has no copy.</summary>
    public static bool Forwards(ConcreteType type, Method slot, ConformanceAnalyzer.Filler answer, TypeSubstitution substitution, List<ConformanceAnalyzer.Filler> fillers)
    {
        return answer.Method is { } source
            && ((AsyncPromotion.IsPromoted(source) && !slot.Modifiers.IsAsync)
                || PackSlotBridgeEmitter.Arguments(slot, substitution) is not null
                || BridgesCopied(slot, source, substitution, answer.Substitution) || !SamePassing(slot, source)
                || HiddenBelow(slot, source, substitution, fillers)
                || MemberAccessibility.Confines(source, type)
                || (slot.DeclaringType is AbstractType definition
                    && TupleNameBridgeEmitter.Differ(slot, source, TupleNameBridgeEmitter.Closing(type, definition, substitution), answer.Substitution)));
    }

    public static bool Diverges(Method slot, Method source, TypeSubstitution substitution, TypeSubstitution inherited)
    {
        return Bridges(slot, source, substitution, inherited) || !SamePassing(slot, source);
    }

    public static bool Bridges(Method slot, Method source, TypeSubstitution substitution, TypeSubstitution inherited)
    {
        return BridgesCopied(slot, source, substitution, inherited) || ReplacesDefault(slot, source, inherited);
    }

    private static bool BridgesCopied(Method slot, Method source, TypeSubstitution substitution, TypeSubstitution inherited)
    {
        var renaming = SlotSignatures.Closing(slot, source, substitution);
        return !SameConstraints(slot, source, renaming, inherited) || !SameChannels(slot, source, renaming)
            || NeedsNominalBridge(slot, source, renaming, inherited);
    }

    public static bool ReplacesDefault(Method slot, Method source, TypeSubstitution inherited)
    {
        return slot.Body is not null && slot.DeclaringType is { } contract && !UnionSpecialization.Specializes(contract) && TakesOnlyViews(slot, source, inherited);
    }

    private static bool TakesOnlyViews(Method slot, Method answer, TypeSubstitution inherited)
    {
        var respelled = slot.ParametersList.Zip(answer.ParametersList).Where(pair => IsNominalOnly(pair.First.Type, pair.Second.Type, inherited)).ToList();
        using var closing = TypeNameEmitter.Substituting(inherited);

        return respelled.Count > 0 && respelled.TrueForAll(pair => !pair.Second.Modifier.IsRef && DynamicOperands.Spells(pair.Second.Type))
            && !IsNominalOnly(slot.ReturnType, answer.ReturnType, inherited);
    }

    internal static bool NeedsNominalBridge(Method slot, Method answer, TypeSubstitution substitution, TypeSubstitution inherited)
    {
        if(AbstractDispatch.Dispatched(slot))
        {
            return false;
        }

        return slot.ParametersList.Zip(answer.ParametersList).Any(pair => !pair.Second.Modifier.IsRef && differs(pair.First.Type, pair.Second.Type))
            || (!answer.Modifiers.IsRef && differs(slot.ReturnType, answer.ReturnType));

        bool differs(IMistType declared, IMistType supplied)
        {
            return IsProjectedNominally(slot.DeclaringType, declared, supplied, inherited) || IsRespelled(slot, declared, supplied, substitution, inherited);
        }
    }

    /// <summary>An abstract no copy can be made of, being declared outside the program, spells its slot with the nominal closing.</summary>
    internal static bool IsProjectedNominally(MemberType? contract, IMistType declared, IMistType supplied, TypeSubstitution inherited)
    {
        return contract is not null && (contract.Assembly.Kind == MistAssemblyKind.Ambient || ClrProjection.Projects(contract)) && IsNominalOnly(declared, supplied, inherited);
    }

    private static bool IsNominalOnly(IMistType declared, IMistType supplied, TypeSubstitution inherited)
    {
        if(declared is AssociatedType or TypeSlot || TypeParameterOccurrences.BearsUnknown(declared))
        {
            return false;
        }

        using var closing = TypeNameEmitter.Substituting(inherited);
        var closed = TypeNameEmitter.Closed(supplied);
        return TypeParameterOccurrences.BearsUnknown(closed) && DynamicOperands.Respells(closed);
    }

    private static bool IsRespelled(Method slot, IMistType declared, IMistType supplied, TypeSubstitution substitution, TypeSubstitution inherited)
    {
        if(TypeParameterOccurrences.BearsUnknown(declared) || !TypeParameterOccurrences.BearsUnknown(supplied))
        {
            return false;
        }

        using var closing = TypeNameEmitter.Substituting(inherited);
        var promised = substitution.Apply(declared, interner: null);
        var copied = slot.DeclaringType is { } contract && UnionSpecialization.Specializes(contract);
        return TypeNameEmitter.Emit(supplied) == "dynamic"
            && (copied ? TypeNameEmitter.Emit(promised) : TypeNameEmitter.EmitNominal(promised)) != "dynamic";
    }

    private static bool SamePassing(Method slot, Method answer)
    {
        return GenericReadonlyLoan.ReturnsLoan(slot) == GenericReadonlyLoan.ReturnsLoan(answer)
            && slot.ParametersList.Zip(answer.ParametersList).All(pair =>
            ArgumentKeywords.Prefix(pair.First, slot) == ArgumentKeywords.Prefix(pair.Second, answer)
            && GenericReadonlyLoan.Applies(pair.First, slot) == GenericReadonlyLoan.Applies(pair.Second, answer)
            && AsyncLentLocations.TakesCell(slot, pair.First) == AsyncLentLocations.TakesCell(answer, pair.Second));
    }

    private static bool SameConstraints(Method slot, Method answer, TypeSubstitution renaming, TypeSubstitution inherited)
    {
        for(var i = 0; i < slot.TypeParametersList.Count && i < answer.TypeParametersList.Count; i++)
        {
            List<string> promised;
            List<string> required;

            using(TypeNameEmitter.Substituting(renaming))
            {
                promised = ConstraintEmitter.Parts(slot.TypeParametersList[i], liftSlots: true);
            }

            using(TypeNameEmitter.Substituting(inherited))
            {
                required = ConstraintEmitter.Parts(answer.TypeParametersList[i], liftSlots: true);
            }

            if(!promised.ToHashSet(StringComparer.Ordinal).SetEquals(required))
            {
                return false;
            }
        }

        return true;
    }

    private static bool SameChannels(Method slot, Method answer, TypeSubstitution renaming)
    {
        for(var i = 0; i < slot.TypeParametersList.Count && i < answer.TypeParametersList.Count; i++)
        {
            var (promised, required) = (slot.TypeParametersList[i], answer.TypeParametersList[i]);

            if(DefaultConstraintWitness.Constrains(promised) != DefaultConstraintWitness.Constrains(required)
                || !Signatures(promised, renaming).SequenceEqual(Signatures(required, TypeSubstitution.Empty), StringComparer.Ordinal))
            {
                return false;
            }
        }

        var promisedKeys = ContextKeyWitnesses.Keys(slot).Select(key => renaming.Apply(key, interner: null)).ToList();
        var requiredKeys = ContextKeyWitnesses.Keys(answer);

        return promisedKeys.Count == requiredKeys.Count
            && promisedKeys.Zip(requiredKeys).All(pair => ContextKeys.Same(pair.First, pair.Second));
    }

    private static IEnumerable<string> Signatures(TypeParameter parameter, TypeSubstitution substitution)
    {
        return parameter.ConstraintsList.OfType<ConstructorConstraint>()
            .Select(constructor => string.Join(",", constructor.ParameterTypes.Select(type => TypeNameEmitter.Emit(substitution.Apply(type, interner: null)))));
    }
}