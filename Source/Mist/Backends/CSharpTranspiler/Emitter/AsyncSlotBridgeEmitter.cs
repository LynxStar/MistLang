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
            .Select(mapping => MethodEmitter.EmitSignature(mapping.Target, diagnostics,
                $"{TypeNameEmitter.Emit(mapping.Declarer)}.{IdentifierSpelling.Of(mapping.Target.ConstraintOverloadName ?? mapping.Target.Name)}"))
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
                    || SlotLift.Erased(slot.ReturnType) is not null || PackSlotBridgeEmitter.Arguments(slot, substitution) is not null)
                {
                    continue;
                }

                var sourceName = source.ConstraintOverloadName ?? source.Name;
                var slotName = slot.ConstraintOverloadName ?? slot.Name;
                var synchronous = !slot.Modifiers.IsAsync && AsyncPromotion.IsPromoted(source);
                if((!synchronous && sourceName == slotName) || (slot.EnclosingConditions.Count > 0 && UnionSpecialization.Current() is not null
                    && !OverloadResolution.AdmitsConstraintOverload(slot, TypeSubstitution.ForReceiver(TypeNameEmitter.Closed(reached) as ConstructedType), new())))
                {
                    continue;
                }

                string signature;

                using(TypeNameEmitter.Substituting(substitution))
                {
                    signature = MethodEmitter.EmitSignature(slot, diagnostics, $"{interfaceName}.{IdentifierSpelling.Of(slotName)}");
                }

                if(!bridged.Add(signature))
                {
                    continue;
                }

                var typeParameters = MethodEmitter.ForwardingTypeArguments(slot, source);
                var arguments = MethodEmitter.ForwardingArguments(slot, source, SlotSignatures.Closing(slot, source, substitution));

                TypeEmitter.SeparateMember(writer, ref anyEmitted);
                var completion = synchronous ? ".GetAwaiter().GetResult()" : "";
                var reference = slot.Modifiers.IsRef ? "ref " : "";
                writer.WriteLine($"{signature} => {reference}this.{IdentifierSpelling.Of(sourceName)}{typeParameters}({arguments}){completion};");
            }
        }
    }
}