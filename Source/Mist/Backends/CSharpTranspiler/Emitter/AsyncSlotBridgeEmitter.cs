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

internal static class AsyncSlotBridgeEmitter
{
    public static void Emit(ConcreteType type, CSharpWriter writer, DiagnosticBag diagnostics, ref bool anyEmitted, VariadicUseRegistry? uses = null)
    {
        var fillers = ConformanceAnalyzer.Fillers(type).ToList();
        var bridged = AbsorbedAbstracts.Mappings(type).OfType<MethodMapping>()
            .SelectMany(mapping => TypeEmitter.RestatedWidths(mapping.Target, uses, type).Select(width =>
            {
                using var specialized = width?.Enter();
                var name = TypeEmitter.AtWidths(mapping.Target, OverloadNames.Spelled(mapping.Target));
                return MethodEmitter.Forwarder(mapping, $"{TypeNameEmitter.Emit(mapping.Declarer)}.{name}", diagnostics).Signature;
            }))
            .ToHashSet(StringComparer.Ordinal);

        foreach(var (reached, definition, substitution) in AbstractInheritance.Reached(SlotLift.Reached(type), interner: null))
        {
            var interfaceName = TypeNameEmitter.Emit(SlotLift.Base(reached, type) ?? reached);

            foreach(var slot in definition.MethodsList)
            {
                if(slot.Modifiers.IsStatic)
                {
                    continue;
                }

                var source = ConformanceAnswers.Method(EmissionFlow.Graphs.Clones, slot, substitution, fillers, null, null)?.Member;

                if(source is null && AnswersWithAsyncDrop(type, slot, substitution))
                {
                    if(bridged.Add($"void {interfaceName}.Drop()"))
                    {
                        TypeEmitter.SeparateMember(writer, ref anyEmitted);
                        writer.WriteLine($"void {interfaceName}.Drop() => this.Drop().GetAwaiter().GetResult();");
                    }

                    continue;
                }

                if(source is null || AsyncLentLocations.RefusesSlot(slot, source, diagnostics)
                    || SlotBridgeEmitter.Owns(type, reached, slot, substitution) || PackSlotBridgeEmitter.Arguments(slot, substitution) is not null)
                {
                    continue;
                }

                if(slot.Modifiers.IsAsync || !AsyncPromotion.IsPromoted(source) || IsWithheld(slot, reached)
                    || AbsorbedAbstracts.AnswersExplicitly(type, reached, slot, substitution, source))
                {
                    continue;
                }

                foreach(var arguments in UnionSpecialization.CopiesOf(slot, source))
                {
                    using var copy = TypeEmitter.Copying(slot, source, arguments);
                    SlotBridgeBody.EmitForwarder(type, slot, source, interfaceName, substitution, bridged, writer, diagnostics, ref anyEmitted, uses: uses);
                }
            }
        }
    }

    private static bool AnswersWithAsyncDrop(ConcreteType type, Method slot, TypeSubstitution substitution)
    {
        return AsyncPromotion.Interner is { } interner && SlotFillers.MatchesSynthesizedDrop(slot, substitution, interner)
            && SlotFillers.HasSynthesizedDrop(EmissionFlow.Graphs.Clones, type) && DropInsertion.TaskOfDrop(type) is not null;
    }

    internal static bool IsWithheld(Method slot, IMistType closing)
    {
        return slot.EnclosingConditions.Count > 0 && UnionSpecialization.Current() is not null
            && !OverloadResolution.AdmitsConstraintOverload(slot, TypeSubstitution.ForReceiver(TypeNameEmitter.Closed(closing) as ConstructedType), new(), clones: EmissionFlow.Graphs.Clones);
    }
}