using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Rules;

/// <summary>
/// CLR dispatch requires one most-specific declaration among the slot and its restatements.
/// A bodiless winner or incomparable tie leaves the slot to the conformer.
/// </summary>
internal static class NativeDefaults
{
    public static bool Answer(Method slot, AbstractType owner, IReadOnlyList<AbstractType> reached)
    {
        var candidates = new List<(AbstractType Declaring, bool HasBody)> { (owner, slot.HasNativeBody) };

        foreach(var restating in reached)
        {
            foreach(var (restated, isAbstract) in restating.NativeSlotOverridesList)
            {
                if(ReferenceEquals(restated, slot))
                {
                    candidates.Add((restating, !isAbstract));
                }
            }
        }

        return Supplied(candidates);
    }

    public static bool Sets(SlotMember slot, IMistType closing, IEnumerable<(AbstractType Abstract, TypeSubstitution Substitution)> reached)
    {
        return slot.Member switch
        {
            Property { DeclaringType: AbstractType owner } => Sets(slot.Member, slot.Setter, owner, closing, reached,
                restating => restating.NativeSetterOverridesList.Select(each => (each.Closing, (object)each.Slot, each.IsAbstract))),
            Indexer { DeclaringType: AbstractType owner } => Sets(slot.Member, slot.Setter, owner, closing, reached,
                restating => restating.NativeIndexerSetterOverridesList.Select(each => (each.Closing, (object)each.Slot, each.IsAbstract))),
            _ => false,
        };
    }

    private static bool Sets(
        object slot, PropertyAccessor? accessor, AbstractType owner, IMistType closing,
        IEnumerable<(AbstractType Abstract, TypeSubstitution Substitution)> reached,
        Func<AbstractType, IEnumerable<(IMistType Closing, object Slot, bool IsAbstract)>> restatements)
    {
        var candidates = new List<(AbstractType Declaring, bool HasBody)> { (owner, accessor is { HasNativeBody: true }) };

        foreach(var (restating, substitution) in reached)
        {
            foreach(var (restated, setter, isAbstract) in restatements(restating))
            {
                if(ReferenceEquals(setter, slot) && ContextKeys.Same(substitution.Apply(restated, interner: null), closing))
                {
                    candidates.Add((restating, !isAbstract));
                }
            }
        }

        return Supplied(candidates);
    }

    private static bool Supplied(List<(AbstractType Declaring, bool HasBody)> candidates)
    {
        var specific = candidates.FindAll(candidate => !candidates.Exists(
            other => !ReferenceEquals(other.Declaring, candidate.Declaring) && Derives(other.Declaring, candidate.Declaring)));

        return specific is [{ HasBody: true }];
    }

    private static bool Derives(AbstractType derived, AbstractType ancestor)
    {
        return AbstractInheritance.Reached(derived.BaseAbstractTypes, interner: null)
            .Any(reached => ReferenceEquals(reached.Definition, ancestor));
    }
}