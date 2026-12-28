using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using ProgramModelClass = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.ProgramAnalysis.Ownership;

/// <summary>
/// What the ownership check publishes for one program (ownership-v3 design, "Reports, and what the emitter
/// reads"): every member's signature, and each body's check under the signatures the pass ended with. A
/// compile makes it on the first ask and keeps it beside its flow graphs, so the analyzer that reports and
/// whatever reads a Tier or a clone's answer stand on one check. The bodies are the ones the signature pass
/// entered, each under the source root it was entered by: a body with a signature is a body checked, a nested
/// body is found under the root that holds it, and a constructor's chain arguments and block are one body
/// under its block. Purity is seeded over the whole program whatever scope asks first, since a narrower seed
/// leaves most callees to be discovered one at a time. The walk gives every name it starts a holder.
/// <see cref="LocalTiers"/> decides which names retain a Tier for emission. A
/// <c>with</c> scope over an Owned_Value, and its binding, answer whether the scope took the value or holds a Lease
/// (Requirements 20.1 and 20.8).
/// </summary>
internal sealed class OwnershipResults
{
    private readonly Dictionary<object, List<(object Member, BodyFindings Found)>> bodies = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<LocalVariable, Holder> tiers = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<LocalVariable, Expression> patternLenders = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<object, Expression> writablePatternReceivers = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<CloneExpression, bool> clones = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<SwitchExpression, Expression> switchFieldOwners = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<object, bool> taken = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<LocalVariable> bound = new(ReferenceEqualityComparer.Instance);

    private OwnershipResults(SignaturePass pass, CloneDerivation derivation)
    {
        Signatures = pass.Signatures;

        foreach(var (root, found, body) in pass.Final)
        {
            if(!bodies.TryGetValue(root, out var under))
            {
                bodies.Add(root, under = []);
            }

            under.Add((body.Member, found));

            bound.UnionWith(found.Annotation.Tiers.Keys.Where(local => UsesTable.BoundFromLease(local, found.View)));

            foreach(var (local, tier) in found.Annotation.Tiers.Where(named => LocalTiers.Applies(named.Key, named.Value, derivation, bound.Contains)))
            {
                tiers[local] = tier;
                if(UsesTable.PatternLender(local, found.View) is { } lender)
                {
                    patternLenders[local] = lender;
                }
            }

            foreach(var (clone, runs) in found.Annotation.Clones)
            {
                clones[clone] = runs;
            }

            foreach(var (choice, owner) in found.Annotation.SwitchFieldOwners)
            {
                switchFieldOwners[choice] = owner;
            }

            foreach(var node in body.Roots.SelectMany(BodyWalker.ScopeNodes))
            {
                switch(node)
                {
                    case WithBlockStatement scope when found.View.IsOwnedValue(scope.Value.Type):
                        taken[scope] = UsesTable.TakesValue(scope, found.View);

                        if(scope.Binding is { } binding)
                        {
                            taken[binding] = taken[scope];
                        }

                        break;

                    case PropertySubpattern or ListPattern or ListPatternElement when UsesTable.WritablePatternReceiver(node, found.View) is { } receiver:
                        writablePatternReceivers[node] = receiver;
                        break;
                }
            }
        }

        Locals = new LocalTiers(TierOf, Takes, derivation, bound.Contains);
    }

    public Signatures Signatures { get; }

    public LocalTiers Locals { get; }

    public static OwnershipResults Of(AnalysisContext context)
    {
        return Of(context.Graphs, context.Program, context.Model.TypeInterner, context.Model.Clones);
    }

    public static OwnershipResults Of(FlowGraphs flowGraphs, ProgramModelClass model)
    {
        var bodies = SourceBodies.Of(model).ToList();
        var types = SourceTypes.Of(model).ToArray();
        var program = new AnalysisScope(types, bodies, [.. SourceTypes.ExtensionsOf(model)], [])
        {
            DerivedCloneDispatch = new(() => CloneDispatch.OfBodies(flowGraphs,
                bodies, body => body.ScopedNodes(), model.ConstructorConstraintClosures.MemberClosings, types.OfType<ConcreteType>())),
        };
        return Of(flowGraphs, program, model.TypeInterner, model.Clones);
    }

    public static OwnershipResults Of(FlowGraphs flowGraphs, AnalysisScope program, TypeInterner interner, CloneDerivation clones, Func<object, Promise>? promises = null)
    {
        return flowGraphs.Checked(() =>
        {
            var declared = flowGraphs.WithOwnership(OwnershipReading.Declared);
            var purity = promises ?? new PurityInference(declared, program, interner, declared.Constructors).Of;
            return new OwnershipResults(SignaturePass.Solve(declared, program, interner, clones, purity), clones);
        });
    }

    public Holder? TierOf(LocalVariable local)
    {
        return tiers.TryGetValue(local, out var tier) ? tier : null;
    }

    public Expression? PatternLenderOf(LocalVariable local)
    {
        return patternLenders.GetValueOrDefault(local);
    }

    public Expression? WritablePatternReceiverOf(object access)
    {
        return writablePatternReceivers.GetValueOrDefault(access);
    }

    public bool? RunsClone(CloneExpression clone)
    {
        return clones.TryGetValue(clone, out var runs) ? runs : null;
    }

    public Expression? SwitchFieldOwner(SwitchExpression choice)
    {
        return switchFieldOwners.GetValueOrDefault(choice);
    }

    public bool? Takes(object scope)
    {
        return taken.TryGetValue(scope, out var takes) ? takes : null;
    }

    public IReadOnlyList<(object Member, BodyFindings Found)> Under(object root)
    {
        return bodies.TryGetValue(root, out var under) ? under : [];
    }
}