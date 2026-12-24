using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel;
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
/// spells it as the member does. C# accepts a slot the emitter forwards explicitly without a copy, so it asks only while
/// converting, since a copied abstract refuses a method that recurses over a growing closing.
/// A slot with a default body asks for none unless a qualified member fills it, since C# keeps the default where nothing matches.
/// What the emitter forwards depends on the accessibility each copy is written with, so a finished plan is asked, and one
/// that lacks an abstract is made again with it.
/// </summary>
internal static class RespelledAnswers
{
    public static IEnumerable<MemberType> Abstracts(IMistType conformer, bool converting = false)
    {
        if(SlotLift.Definition(conformer) is not ConcreteType { Assembly.Kind: not MistAssemblyKind.Ambient } declared
            || SlotLift.Reached(declared).ToList() is not { Count: > 0 } listed
            || !ConformanceAnalyzer.ReceiverChain(conformer).Any(each => UnionSpecialization.Specializes(each.Type) && TypeParameterOccurrences.BearsUnknown(each.Reached)))
        {
            return [];
        }

        var closing = TypeSubstitution.ForReceiver(conformer as ConstructedType);
        var answers = new Answers(conformer, declared, ConformanceAnalyzer.Fillers(conformer).ToList(), AbsorbedAbstracts.Mappings(declared));
        using var closed = TypeNameEmitter.Substituting(closing);

        return [.. AbstractInheritance.Reached(listed.Select(each => closing.Apply(each, interner: null)), interner: null)
            .Where(each => each.Definition.Assembly.Kind is MistAssemblyKind.Self or MistAssemblyKind.Reference
                && (each.Definition.MethodsList.Exists(slot => converting ? answers.Converts(slot, each.Type, each.Substitution) : answers.Mismatches(slot, each.Type, each.Substitution))
                    || each.Definition.PropertiesList.Exists(slot => answers.Mismatches(slot, each.Type, each.Substitution))
                    || each.Definition.IndexersList.Exists(slot => answers.Mismatches(slot, each.Substitution))))
            .Select(each => each.Definition)];
    }

    private static bool IsRespelled(IMistType written, TypeSubstitution closing)
    {
        return !TypeParameterOccurrences.BearsUnknown(written) && DynamicOperands.Respells(closing.Apply(written, interner: null));
    }

    private sealed record Answers(
        IMistType Conformer, ConcreteType Declared, List<ConformanceAnalyzer.Filler> Fillers, IReadOnlyList<MemberMapping> Mappings)
    {
        public bool Mismatches(Method slot, IMistType reached, TypeSubstitution closing)
        {
            return IsAnsweredRespelled(slot, closing) && Answer(slot, reached, closing) is { IsForwarded: false } answer
                && (answer.IsQualified || slot.Body is null) && UnionSpecialization.Specializes(answer.Member.DeclaringType!);
        }

        public bool Converts(Method slot, IMistType reached, TypeSubstitution closing)
        {
            return IsAnsweredRespelled(slot, closing) && !SlotLift.ErasesResult(TaskResult.Of(slot.ReturnType) ?? slot.ReturnType)
                && Answer(slot, reached, closing) is { IsForwarded: true } answer
                && IsRespelled(slot.ReturnType, closing) && !TypeParameterOccurrences.BearsUnknown(answer.Member.ReturnType)
                && UnionSpecialization.Specializes(answer.Member.DeclaringType!) && UnionSpecialization.CopiesOf(slot, answer.Member).Any();
        }

        public bool Mismatches(Property slot, IMistType reached, TypeSubstitution closing)
        {
            return IsRespelled(slot.Type, closing)
                && (Mappings.OfType<PropertyMapping>().FirstOrDefault(mapping => mapping.TargetName == slot.Name && ContextKeys.Same(mapping.Declarer, reached))?.Source
                    ?? ConformanceAnswers.Property(slot, closing, Fillers, mappings: null, interner: null, closing: reached, receiver: Conformer)?.Member)
                    ?.DeclaringType is { } declaring && UnionSpecialization.Specializes(declaring);
        }

        public bool Mismatches(Indexer slot, TypeSubstitution closing)
        {
            return (IsRespelled(slot.Type, closing) || slot.ParametersList.Exists(parameter => IsRespelled(parameter.Type, closing)))
                && ConformanceAnswers.Indexer(slot, closing, Fillers, interner: null)?.DeclaringType is { } declaring && UnionSpecialization.Specializes(declaring);
        }

        private static bool IsAnsweredRespelled(Method slot, TypeSubstitution closing)
        {
            return !slot.Modifiers.IsStatic && (IsRespelled(slot.ReturnType, closing) || slot.ParametersList.Exists(parameter => IsRespelled(parameter.Type, closing)));
        }

        private (Method Member, bool IsQualified, bool IsForwarded)? Answer(Method slot, IMistType reached, TypeSubstitution closing)
        {
            if(QualifiedAnswers.Method(Conformer, reached, slot, closing, interner: null) is { ImplementedClosing: { } named } qualified)
            {
                return (qualified, true, ReferenceEquals(MethodEmitter.Contract(qualified, named).Slot, slot));
            }

            if(Mappings.OfType<MethodMapping>().FirstOrDefault(mapping => ReferenceEquals(mapping.DeclaredSlot, slot) && ContextKeys.Same(mapping.Declarer, reached)) is { } mapped)
            {
                return (mapped.Source, false, true);
            }

            return ConformanceAnswers.Method(slot, closing, Fillers, mappings: null, interner: null, Conformer) is { } filled
                ? (filled.Member, false, ConstraintSlotBridgeEmitter.Forwards(Declared, slot, new(filled.Member, null, null, filled.Source), closing, Fillers)
                    || SlotBridgeEmitter.Forwards(Declared, slot, filled, closing))
                : null;
        }
    }
}