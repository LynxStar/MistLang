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
    public static void Emit(ConcreteType type, CSharpWriter writer, DiagnosticBag diagnostics, ref bool anyEmitted)
    {
        var fillers = ConformanceAnalyzer.Fillers(type).ToList();
        var bridged = AbsorbedAbstracts.Mappings(type).OfType<MethodMapping>()
            .Select(mapping => MethodEmitter.Forwarder(mapping,
                $"{TypeNameEmitter.Emit(mapping.Declarer)}.{OverloadNames.Spelled(mapping.Target)}", diagnostics))
            .Select(form => form.Signature)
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

                var source = ConformanceAnswers.Method(slot, substitution, fillers, null, null)?.Member;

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
                    || QualifiedAnswers.Method(type, reached, slot, substitution, interner: null) is not null)
                {
                    continue;
                }

                foreach(var arguments in UnionSpecialization.CopiesOf(slot, source))
                {
                    using var copy = TypeEmitter.Copying(slot, source, arguments);
                    SlotBridgeBody.EmitForwarder(type, slot, source, interfaceName, substitution, bridged, writer, diagnostics, ref anyEmitted);
                }
            }
        }
    }

    private static bool AnswersWithAsyncDrop(ConcreteType type, Method slot, TypeSubstitution substitution)
    {
        return AsyncPromotion.Interner is { } interner && SlotFillers.MatchesSynthesizedDrop(slot, substitution, interner)
            && SlotFillers.HasSynthesizedDrop(type) && DropInsertion.TaskOfDrop(type) is not null;
    }

    internal static bool IsWithheld(Method slot, IMistType closing)
    {
        return slot.EnclosingConditions.Count > 0 && UnionSpecialization.Current() is not null
            && !OverloadResolution.AdmitsConstraintOverload(slot, TypeSubstitution.ForReceiver(TypeNameEmitter.Closed(closing) as ConstructedType), new());
    }
}