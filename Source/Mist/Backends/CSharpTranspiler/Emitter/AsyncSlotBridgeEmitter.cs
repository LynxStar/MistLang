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
        var bridged = type.ConformancesList.SelectMany(conformance => conformance.Mappings.OfType<MethodMapping>())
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

                if(source is null || AsyncLentLocations.RefusesSlot(slot, source, diagnostics)
                    || SlotBridgeEmitter.Owns(type, reached, slot, substitution) || PackSlotBridgeEmitter.Arguments(slot, substitution) is not null)
                {
                    continue;
                }

                if(slot.Modifiers.IsAsync || !AsyncPromotion.IsPromoted(source) || IsWithheld(slot, reached))
                {
                    continue;
                }

                SlotBridgeBody.EmitForwarder(type, slot, source, interfaceName, substitution, bridged, writer, diagnostics, ref anyEmitted);
            }
        }
    }

    internal static bool IsWithheld(Method slot, IMistType closing)
    {
        return slot.EnclosingConditions.Count > 0 && UnionSpecialization.Current() is not null
            && !OverloadResolution.AdmitsConstraintOverload(slot, TypeSubstitution.ForReceiver(TypeNameEmitter.Closed(closing) as ConstructedType), new());
    }
}