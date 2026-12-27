using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    private static (HashSet<LocalVariable> Materialized, LocalVariable[] Referenced) RequiredArmBindings(SwitchArm arm, LifetimePlan plan)
    {
        var reads = ReadArmBindings(arm.Guard is { } guard ? [guard, arm.Result] : [arm.Result]);
        var obligations = plan.Bound(arm).Select(lifetime => lifetime.Site.Binding).ToHashSet();
        var declared = DeclaredArmBindings(BodyWalker.DescendantsAndSelf(arm.Pattern)).ToArray();
        var materialized = declared.Where(binding => reads.Contains(binding) || obligations.Contains(binding) || HasBindingEffects(binding, plan))
            .ToHashSet();
        return (materialized, declared.Where(reads.Contains).ToArray());
    }

    private static bool HasBindingEffects(LocalVariable binding, LifetimePlan plan)
    {
        return binding.IsRef || binding.Ownership != OwnershipKind.Unrestricted || plan.Tiers.Of(binding) is not null ||
            OwnedTypes.DisciplineOf(binding.Type) != SubstructuralDiscipline.None || TaskResult.Awaits(binding.Type) ||
            OwnedTypes.IsOwnedType(binding.Type, EmissionFlow.Graphs.Clones);
    }

    private static LocalVariable[]? ArmBindings(IEnumerable<Expression> uses, IEnumerable<object> patterns)
    {
        var reads = ReadArmBindings(uses);
        return CarryArmBindings(DeclaredArmBindings(patterns).Where(reads.Contains));
    }

    private static LocalVariable[]? CarryArmBindings(IEnumerable<LocalVariable> candidates)
    {
        var bindings = candidates.ToArray();
        if(bindings.Any(binding => binding.IsRef || RefStructs.Is(binding.Type) || AnonymousReach.Mentions(binding.Type)))
        {
            return null;
        }

        return bindings;
    }

    private static HashSet<LocalVariable> ReadArmBindings(IEnumerable<Expression> uses)
    {
        return uses.SelectMany(BodyWalker.DescendantsAndSelf).OfType<LocalReferenceExpression>()
            .Select(reference => reference.Local).ToHashSet();
    }

    private static IEnumerable<LocalVariable> DeclaredArmBindings(IEnumerable<object> patterns)
    {
        return patterns.OfType<Pattern>().Select(pattern => pattern.Binding).OfType<LocalVariable>().Distinct();
    }
}