using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;

namespace Mist.ProgramAnalysis.Ownership;

/// <summary>
/// What the ownership check publishes for one program (ownership-v3 design, "Reports, and what the emitter
/// reads"): every member's signature, and each body checked once under the signatures the pass ended with. A
/// compile makes it on the first ask and keeps it beside its flow graphs, so the analyzer that reports and
/// whatever reads a Tier or a clone's answer stand on one check. The bodies are the ones the signature pass
/// entered, each under the source root it was entered by: a body with a signature is a body checked, a nested
/// body is found under the root that holds it, and a constructor's chain arguments and block are one body
/// under its block. Purity is seeded over the whole program whatever scope asks first, since a narrower seed
/// leaves most callees to be discovered one at a time. A Tier is held only for a name of an Owned_Value type: the
/// walk gives every name it starts a holder, and a name of an Ordinary_Type has no Tier (Requirement 13.3).
/// </summary>
internal sealed class OwnershipResults
{
    private readonly Dictionary<object, List<(object Member, BodyFindings Found)>> bodies = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<LocalVariable, Holder> tiers = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<CloneExpression, bool> clones = new(ReferenceEqualityComparer.Instance);

    private OwnershipResults(SignaturePass pass, CloneDerivation derivation)
    {
        Signatures = pass.Signatures;

        foreach(var (root, body) in pass.Final)
        {
            var found = BodyCheck.Check(body, Signatures, derivation);

            if(!bodies.TryGetValue(root, out var under))
            {
                bodies.Add(root, under = []);
            }

            under.Add((body.Member, found));

            foreach(var (local, tier) in found.Annotation.Tiers.Where(named => OwnedTypes.IsOwnedValue(named.Key.Type, derivation)))
            {
                tiers[local] = tier;
            }

            foreach(var (clone, runs) in found.Annotation.Clones)
            {
                clones[clone] = runs;
            }
        }
    }

    public Signatures Signatures { get; }

    public static OwnershipResults Of(AnalysisContext context)
    {
        return Of(context.Program, context.Model.TypeInterner, context.Model.Clones);
    }

    public static OwnershipResults Of(AnalysisScope program, TypeInterner interner, CloneDerivation clones, Func<object, Promise>? promises = null)
    {
        return FlowGraphs.Shared.Checked(() => new OwnershipResults(SignaturePass.Solve(program, interner, clones, promises ?? new PurityInference(program, interner).Of), clones));
    }

    public Holder? TierOf(LocalVariable local)
    {
        return tiers.TryGetValue(local, out var tier) ? tier : null;
    }

    public bool? RunsClone(CloneExpression clone)
    {
        return clones.TryGetValue(clone, out var runs) ? runs : null;
    }

    public IReadOnlyList<(object Member, BodyFindings Found)> Under(object root)
    {
        return bodies.TryGetValue(root, out var under) ? under : [];
    }
}