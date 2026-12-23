using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// The abstracts a class or struct answers with a member that a copy for a closing holding <c>unknown</c> spells
/// <c>dynamic</c>, whether the copy is its own or that of a base it inherits the member from. One C# interface for every
/// closing spells that slot with the nominal closing, which the member then does not answer, while a copy of the abstract
/// spells it as the member does. A slot the emitter forwards explicitly asks for none: the forwarder is written in the
/// nominal closing, which a copy does not declare, and a copied abstract refuses a method that recurses over a growing closing.
/// </summary>
internal static class RespelledAnswers
{
    public static IEnumerable<MemberType> Abstracts(IMistType conformer, HashSet<MemberType> copied)
    {
        if(SlotLift.Definition(conformer) is not ConcreteType { Assembly.Kind: not MistAssemblyKind.Ambient } declared
            || SlotLift.Reached(declared).ToList() is not { Count: > 0 } listed
            || !ConformanceAnalyzer.ReceiverChain(conformer).Any(each => copied.Contains(each.Type) && TypeParameterOccurrences.BearsUnknown(each.Reached)))
        {
            return [];
        }

        var closing = TypeSubstitution.ForReceiver(conformer as ConstructedType);
        var answers = new Answers(conformer, declared, ConformanceAnalyzer.Fillers(conformer).ToList(), AbsorbedAbstracts.Mappings(declared), copied);
        using var closed = TypeNameEmitter.Substituting(closing);

        return [.. AbstractInheritance.Reached(listed.Select(each => closing.Apply(each, interner: null)), interner: null)
            .Where(each => each.Definition.Assembly.Kind is MistAssemblyKind.Self or MistAssemblyKind.Reference
                && (each.Definition.MethodsList.Exists(slot => answers.Mismatches(slot, each.Type, each.Substitution))
                    || each.Definition.PropertiesList.Exists(slot => answers.Mismatches(slot, each.Type, each.Substitution))
                    || each.Definition.IndexersList.Exists(slot => answers.Mismatches(slot, each.Substitution))))
            .Select(each => each.Definition)];
    }

    private static bool IsRespelled(IMistType written, TypeSubstitution closing)
    {
        return !TypeParameterOccurrences.BearsUnknown(written) && DynamicOperands.Respells(closing.Apply(written, interner: null));
    }

    private sealed record Answers(
        IMistType Conformer, ConcreteType Declared, List<ConformanceAnalyzer.Filler> Fillers, IReadOnlyList<MemberMapping> Mappings, HashSet<MemberType> Copied)
    {
        public bool Mismatches(Method slot, IMistType reached, TypeSubstitution closing)
        {
            return !slot.Modifiers.IsStatic
                && (IsRespelled(slot.ReturnType, closing) || slot.ParametersList.Exists(parameter => IsRespelled(parameter.Type, closing)))
                && Unforwarded(slot, reached, closing)?.DeclaringType is { } declaring && Copied.Contains(declaring);
        }

        public bool Mismatches(Property slot, IMistType reached, TypeSubstitution closing)
        {
            return IsRespelled(slot.Type, closing)
                && (Mappings.OfType<PropertyMapping>().FirstOrDefault(mapping => mapping.TargetName == slot.Name && ContextKeys.Same(mapping.Declarer, reached))?.Source
                    ?? ConformanceAnswers.Property(slot, closing, Fillers, mappings: null, interner: null, closing: reached, receiver: Conformer)?.Member)
                    ?.DeclaringType is { } declaring && Copied.Contains(declaring);
        }

        public bool Mismatches(Indexer slot, TypeSubstitution closing)
        {
            return (IsRespelled(slot.Type, closing) || slot.ParametersList.Exists(parameter => IsRespelled(parameter.Type, closing)))
                && ConformanceAnswers.Indexer(slot, closing, Fillers, interner: null)?.DeclaringType is { } declaring && Copied.Contains(declaring);
        }

        private Method? Unforwarded(Method slot, IMistType reached, TypeSubstitution closing)
        {
            if(QualifiedAnswers.Method(Conformer, reached, slot, closing, interner: null) is { ImplementedClosing: { } named } qualified)
            {
                return ReferenceEquals(MethodEmitter.Contract(qualified, named).Slot, slot) ? null : qualified;
            }

            return !Mappings.OfType<MethodMapping>().Any(mapping => ReferenceEquals(mapping.DeclaredSlot, slot) && ContextKeys.Same(mapping.Declarer, reached))
                && ConformanceAnswers.Method(slot, closing, Fillers, mappings: null, interner: null, Conformer) is { } filled
                && !ConstraintSlotBridgeEmitter.Forwards(Declared, slot, new(filled.Member, null, null, filled.Source), closing, Fillers)
                    ? filled.Member
                    : null;
        }
    }
}