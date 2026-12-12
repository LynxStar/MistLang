using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static class AsyncSlotBridgeEmitter
{
    public static void Emit(ConcreteType type, CSharpWriter writer, DiagnosticBag diagnostics, ref bool anyEmitted)
    {
        var fillers = ConformanceAnalyzer.Fillers(type).ToList();
        var bridged = type.ConformancesList.SelectMany(conformance => conformance.Mappings.OfType<MethodMapping>())
            .SelectMany(mapping => MethodEmitter.Forwarders(mapping.Target, mapping.Source,
                $"{TypeNameEmitter.Emit(mapping.Declarer)}.{IdentifierSpelling.Of(mapping.Target.Name)}", diagnostics))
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

                var source = fillers.FirstOrDefault(filler => filler.Method is { } method && method.Name == slot.Name
                    && SlotSignatures.Answers(slot, method, substitution, filler.Substitution, interner: null))?.Method;

                if(source is null || AsyncLentLocations.RefusesSlot(slot, source, diagnostics)
                    || slot.Modifiers.IsAsync || !AsyncPromotion.IsPromoted(source)
                    || SlotLift.Erased(slot.ReturnType) is not null || PackSlotBridgeEmitter.Arguments(slot, substitution) is not null)
                {
                    continue;
                }

                SlotBridgeBody.EmitForwarders(type, slot, source, interfaceName, substitution, bridged, writer, diagnostics, ref anyEmitted);
            }
        }
    }
}