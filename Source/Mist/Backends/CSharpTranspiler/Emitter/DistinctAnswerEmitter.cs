using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

/// <summary>
/// A member of an abstract whose slot stays in the C# type is otherwise implemented by C# matching a member of the
/// same name and parameters. Where the abstract's member or the member that answers it takes a distinct name
/// (<see cref="OverloadNames"/>), that match no longer holds, or holds for the wrong member, so the slot is implemented
/// explicitly and forwards to its answer under the answer's own name. A value-routed abstract's members are
/// <see cref="AbstractDispatch"/>'s, a mapped one is <see cref="ConformanceEmitter"/>'s, and the slots another bridge
/// implements explicitly already spell both names.
/// </summary>
internal static class DistinctAnswerEmitter
{
    public static void Emit(ConcreteType type, CSharpWriter writer, DiagnosticBag diagnostics, ref bool anyEmitted)
    {
        var fillers = ConformanceAnalyzer.Fillers(type).ToList();
        var mapped = type.ConformancesList.SelectMany(conformance => conformance.Mappings.OfType<MethodMapping>()).Select(mapping => mapping.Target.SourceDeclaration ?? mapping.Target).ToList();
        var written = new HashSet<string>(StringComparer.Ordinal);

        foreach(var (reached, definition, substitution) in AbstractInheritance.Reached(SlotLift.Reached(type), interner: null))
        {
            if(AbstractClosingEmitter.Slots(definition).Count > 0 || definition.TypeParametersList.Exists(parameter => parameter.IsDependent))
            {
                continue;
            }

            var interfaceName = TypeNameEmitter.Emit(SlotLift.Base(reached, type) ?? reached);

            foreach(var slot in definition.MethodsList)
            {
                if(slot.Modifiers.IsStatic || mapped.Exists(target => ReferenceEquals(target, slot))
                    || QualifiedAnswers.Method(type, reached, slot, substitution, interner: null) is not null
                    || SlotBridgeEmitter.Owns(type, reached, slot, substitution) || PackSlotBridgeEmitter.Arguments(slot, substitution) is not null
                    || ConformanceAnswers.Method(slot, substitution, fillers, mappings: null, interner: null, type) is not { Member: { } source } answer
                    || ReferenceEquals(source.SourceDeclaration ?? source, slot)
                    || (OverloadNames.Of(slot) is null && OverloadNames.Of(source) is null)
                    || AsyncPromotion.IsPromoted(source) || ConstraintSlotBridgeEmitter.Bridges(slot, source, substitution, answer.Source)
                    || (TupleNameBridgeEmitter.Differ(slot, source, TupleNameBridgeEmitter.Closing(type, definition, substitution), answer.Source)
                        && ConformanceAnswers.Mapped(type, reached, slot, substitution, source, interner: null) is null))
                {
                    continue;
                }

                string signature;

                using(TypeNameEmitter.Substituting(substitution))
                {
                    signature = MethodEmitter.EmitSignature(slot, diagnostics, $"{interfaceName}.{OverloadNames.Spelled(slot)}");
                }

                if(!written.Add(signature))
                {
                    continue;
                }

                var renaming = SlotSignatures.Closing(slot, source, substitution);
                var call = $"this.{OverloadNames.Spelled(source)}{MethodEmitter.ForwardingTypeArguments(slot, source)}({MethodEmitter.ForwardingArguments(slot, source, renaming)})";

                using var closed = TypeNameEmitter.Substituting(substitution);
                TypeEmitter.SeparateMember(writer, ref anyEmitted);
                writer.WriteLine($"{signature} => {GenericReadonlyLoan.ForwardedResult(slot, source, call)};");
            }
        }
    }
}