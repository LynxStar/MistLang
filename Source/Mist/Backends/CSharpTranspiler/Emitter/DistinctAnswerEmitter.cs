using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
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
    public static void Emit(ConcreteType type, CSharpWriter writer, DiagnosticBag diagnostics, ref bool anyEmitted, IReadOnlyList<IMistType>? reimplemented = null)
    {
        var fillers = ConformanceAnalyzer.Fillers(type).ToList();
        var mappings = AbsorbedAbstracts.Mappings(type);
        var written = new HashSet<string>(StringComparer.Ordinal);

        var listed = AbstractInheritance.Reached(SlotLift.Reached(type), interner: null).ToList();
        var relisted = AbstractInheritance.Reached(reimplemented ?? [], interner: null)
            .Where(entry => !listed.Exists(each => ContextKeys.Same(each.Type, entry.Type))).ToList();

        foreach(var (reached, definition, substitution) in listed.Concat(relisted))
        {
            var inherited = relisted.Exists(entry => ReferenceEquals(entry.Type, reached));

            if(AbstractClosingEmitter.Slots(definition).Count > 0 || definition.TypeParametersList.Exists(parameter => parameter.IsDependent))
            {
                continue;
            }

            var interfaceName = TypeNameEmitter.Emit(SlotLift.Base(reached, type) ?? reached);

            foreach(var slot in definition.MethodsList)
            {
                if(slot.Modifiers.IsStatic || UnionSpecialization.Specializes(slot)
                    || QualifiedAnswers.Method(EmissionFlow.Graphs.Clones, type, reached, slot, substitution, interner: null) is not null
                    || SlotBridgeEmitter.Owns(type, reached, slot, substitution) || PackSlotBridgeEmitter.Arguments(slot, substitution) is not null
                    || ConformanceAnswers.Method(EmissionFlow.Graphs.Clones, slot, substitution, fillers, mappings: null, interner: null, type) is not { Member: { } source } answer
                    || ReferenceEquals(source.SourceDeclaration ?? source, slot)
                    || (inherited && !ReferenceEquals(source.DeclaringType, type))
                    || (OverloadNames.Of(slot) is null && OverloadNames.Of(source) is null)
                    || AsyncPromotion.IsPromoted(source) || ConstraintSlotBridgeEmitter.Bridges(slot, source, substitution, answer.Source))
                {
                    continue;
                }

                var mapping = ConformanceAnswers.Mapped(type, reached, slot, substitution, source, interner: null);

                if(mapping is null
                    ? TupleNameBridgeEmitter.Differ(slot, source, TupleNameBridgeEmitter.Closing(type, definition, substitution), answer.Source)
                    : type is ClassType || mappings.Contains(mapping))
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