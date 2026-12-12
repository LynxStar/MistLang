using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

/// <summary>
/// The check a test makes of a slot whose domain is a readonly stampable type: the predicate of each refinement
/// the slot argument was written with, over the object's slot, as a test against that refinement type checks it
/// (runtime-dependent-values Requirements 6 and 9). The flow records no facts for such a type, so the
/// refinement is the types written and nothing more, and one admitting the slot's whole domain checks nothing.
/// </summary>
internal static partial class BodyEmitter
{
    internal static string? StampedCondition(string read, TypeParameter slot, IMistType argument)
    {
        var conditions = SlotReads.StampedRefinements(argument, slot)
            .SelectMany(Predicates)
            .Select(predicate => RenderPatternCondition(predicate, read, EmissionDiagnostics.Ambient))
            .ToList();

        return conditions.Count == 0 ? null : string.Join(" && ", conditions);
    }

    private static IEnumerable<ProgramModel.Model.Patterns.Pattern> Predicates(IMistType type)
    {
        return type switch
        {
            TypeAlias { AliasedType: { } aliased } => Predicates(aliased),
            RefinedType refined => refined.Predicate is { } predicate ? [.. Predicates(refined.BaseType), predicate] : Predicates(refined.BaseType),
            _ => [],
        };
    }
}