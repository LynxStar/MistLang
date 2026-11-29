using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;

namespace Mist.ProgramAnalysis;

// Inference is an annotation of the finished body, shared by rights, flow and cleanup consumers.
internal sealed partial class LocalOwnership
{
    public static readonly LocalOwnership Empty = new();

    private readonly Dictionary<LocalVariable, ThisTier> inferred = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<LocalVariable, Expression> bindings = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<LocalVariable> resolving = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<LocalVariable> captured;
    private readonly HashSet<LocalVariable> refusedLambdaParameters = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<LocalVariable> owners = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<LocalVariable, (Expression Site, Expression? Initializer)> failures = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<LocalVariable, Expression> unproven = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<LocalVariable> quiet = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<LocalVariable, Expression> narrowed = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<LocalVariable, Expression> named = new(ReferenceEqualityComparer.Instance);
    private readonly LocalDemands? demands;
    private readonly ThisTier self = ThisTier.Owned;
    private readonly LocalVariable? receiver;
    private readonly LocalVariable? selfRoot;
    private readonly bool ownDrop;
    private readonly bool ownsSelf;
    private readonly bool ownClone;

    private LocalOwnership()
    {
        captured = [];
    }

    private LocalOwnership(object root)
    {
        var nodes = BodyWalker.DescendantsAndSelf(root).ToList();
        captured = Captures.Captured(nodes);
        foreach(var lambda in nodes.OfType<LambdaExpression>().Where(lambda => !lambda.IsTargetTyped))
        {
            refusedLambdaParameters.UnionWith(lambda.Parameters.Where(parameter
                => DeclarationTiers.Judge(DeclarationSites.LambdaParameter(parameter, lambda), OwnedSlots.Clones) is not null));
        }

        foreach(var scope in nodes.OfType<WithBlockStatement>().Where(scope => scope.Binding is not null))
        {
            bindings[scope.Binding!] = scope.Value;
        }

        foreach(var declaration in nodes.OfType<LocalDeclarationStatement>().Where(declaration => declaration is { Local: { IsRef: true, IsReadonly: false, Parameter: null }, Initializer: not null }))
        {
            named[declaration.Local] = declaration.Initializer!;
        }

        foreach(var (binding, scrutinee) in Narrowings(nodes))
        {
            narrowed[binding] = scrutinee;
        }

        Own(nodes);
        Refuse(nodes);

        var tiers = new ThisTiers();
        var member = FlowGraphs.Shared.MemberOf(root);
        self = ThisTiers.Source(member, root, tiers);
        receiver = ThisTiers.ExtensionReceiver(member);
        selfRoot = ThisPlaces.Root(member, root);
        ownDrop = member is Method method && OwnershipAnalyzer.IsOwnDrop(method);
        ownsSelf = member is Method { DeclaredThisTier: ThisTier.Owned };
        ownClone = ThisTiers.IsOwnClone(member);
        demands = LocalDemands.Of(root, tiers);
        var candidates = demands.Candidates.ToList();
        var homes = new Dictionary<LocalVariable, Statement>(ReferenceEqualityComparer.Instance);
        foreach(var statement in nodes.OfType<Block>().SelectMany(block => block.Statements))
        {
            foreach(var local in Declared(statement))
            {
                _ = homes.TryAdd(local, statement);
            }
        }

        var required = new Dictionary<LocalVariable, ThisTier>(ReferenceEqualityComparer.Instance);
        var sources = new Dictionary<LocalVariable, IReadOnlyCollection<LocalVariable>>(ReferenceEqualityComparer.Instance);
        var places = new Dictionary<LocalVariable, IReadOnlyList<Place>>(ReferenceEqualityComparer.Instance);
        foreach(var local in candidates)
        {
            required[local] = demands.Required(local);
            places[local] = Places(local).ToList();
            sources[local] = places[local].Select(place => place.Root).ToHashSet();
            inferred[local] = ThisTier.Owned;
            if(demands.PatternOf(local) is null && (demands.IsConsumedSplit(local) || demands.ValuesOf(local).Any(value => Leaves(value, local).Any(Fresh))))
            {
                _ = owners.Add(local);
            }
        }

        Forward(candidates, required);
        var uses = InferenceUses.Of(root, sources, FlowGraphs.Shared.GraphOf(root), selfRoot, places);
        var installed = nodes.OfType<WithBlockStatement>().ToList();

        var settled = false;
        while(!settled)
        {
            Settle(candidates, uses, installed, homes);
            settled = true;
            foreach(var local in candidates.Where(local => !owners.Contains(local) && demands.PatternOf(local) is null && inferred[local] > ThisTier.None && inferred[local] < required[local] && ByClone(local, required[local])))
            {
                _ = owners.Add(local);
                settled = false;
            }
        }

        foreach(var local in candidates)
        {
            if(SourceRefused(local, new HashSet<LocalVariable>(ReferenceEqualityComparer.Instance)))
            {
                _ = quiet.Add(local);
            }
            else if(demands.ValuesOf(local).SelectMany(value => Leaves(value, local)).FirstOrDefault(leaf => Ungranted(leaf, [])) is { } ungranted)
            {
                failures[local] = (demands.ValuesOf(local).First(value => Leaves(value, local).Contains(ungranted)), ungranted);
            }
            else if(uses.Mutation(local) is { } mutation && ThisTiers.IsValue(local.Type) && inferred[local] == ThisTier.ReadonlyRef && !owners.Contains(local)
                && !ReadLive(local, homes.GetValueOrDefault(local)))
            {
                failures[local] = (mutation, null);
            }
            else if(inferred[local] > ThisTier.None && inferred[local] < required[local]
                && demands.UsesOf(local).FirstOrDefault(use => use.Tier > ThisTier.ReadonlyRef) is { Site: { } site })
            {
                if(Destined(local))
                {
                    continue;
                }

                if(member is Method { DeclaredThisTier: { } declared } && declared < ThisTier.Borrowed && StandsForThis(local, []))
                {
                    _ = quiet.Add(local);
                }
                else
                {
                    failures[local] = (site, null);
                }
            }
            else if(inferred[local] == ThisTier.None && Unowned(local) is var (value, leaf))
            {
                failures[local] = (value, null);
                unproven[local] = leaf;
            }
            else if(inferred[local] == ThisTier.None)
            {
                _ = quiet.Add(local);
            }
        }

        foreach(var local in failures.Keys.Concat(quiet))
        {
            inferred[local] = required[local] > ThisTier.ReadonlyRef ? required[local] : ThisTier.ReadonlyRef;
        }
    }

    public IEnumerable<(LocalVariable Local, Expression Site, Expression? Initializer)> Failures => failures.Select(pair => (pair.Key, pair.Value.Site, pair.Value.Initializer));

    public Expression? Unproven(LocalVariable local)
    {
        return unproven.GetValueOrDefault(local);
    }

    public static LocalOwnership For(object root)
    {
        return FlowGraphs.Shared.OwnershipOf(root, static value => new LocalOwnership(value));
    }

    public static bool IsCandidate(LocalVariable local, CloneDerivation clones)
    {
        return local is { InfersOwnership: true, Ownership: OwnershipKind.Unrestricted, IsRef: false, Parameter: null } && OwnedTypes.IsOwnedValue(local.Type, clones);
    }

    public static bool IsCandidate(LocalVariable local)
    {
        return IsCandidate(local, OwnedSlots.Clones);
    }

    public static ThisTier Choose(ThisTier source, bool forwards, bool later, bool overlapping, bool mutatingOverlap = false, bool copied = false)
    {
        if(source == ThisTier.None)
        {
            return ThisTier.None;
        }

        var cap = forwards && later ? mutatingOverlap ? ThisTier.ReadonlyRef : overlapping ? ThisTier.Frozen : ThisTier.Borrowed : ThisTier.Owned;
        var chosen = source < cap ? source : cap;
        return copied && chosen == ThisTier.Borrowed ? ThisTier.Frozen : chosen;
    }

    public bool Failed(LocalVariable local)
    {
        return failures.ContainsKey(local) || quiet.Contains(local);
    }

    public ThisTier Of(LocalVariable local)
    {
        if(inferred.TryGetValue(local, out var found))
        {
            return found;
        }

        if(IsReceiver(local))
        {
            return self;
        }

        if(refusedLambdaParameters.Contains(local) || roleOwners.Contains(local) || refusedSources.Contains(local))
        {
            return ThisTier.Owned;
        }

        if(IsClauseLease(local))
        {
            return ThisTier.Borrowed;
        }

        if(bindings.TryGetValue(local, out var installed) && resolving.Add(local))
        {
            var provided = OwnedSlots.IsOwnedValue(local.Type) && !IsView(installed) ? ThisTier.Owned : SourceOf(installed);
            _ = resolving.Remove(local);
            return provided;
        }

        if(local is { Parameter: null, Ownership: OwnershipKind.Unrestricted, IsRef: false })
        {
            if(OwnershipAnalyzer.Substructural(local.Type) is SubstructuralDiscipline.Linear or SubstructuralDiscipline.Affine)
            {
                return ThisTier.Owned;
            }
        }

        return ThisTiers.Declared(local);
    }

    /// <summary>
    /// A member's context-clause binding of an owned value is a borrowed lease of the value its caller's <c>with</c> scope
    /// installed and still owns (ownership-v3 13.4): the member may change it but never move, drop or replace it. A linear
    /// or affine one is held as owned, and the flow refuses every use that would consume it (MIST0479).
    /// </summary>
    public static bool IsClauseLease(LocalVariable local)
    {
        return local.IsClauseBound && OwnedSlots.IsOwnedValue(local.Type)
            && OwnershipAnalyzer.Substructural(local.Type) is not (SubstructuralDiscipline.Linear or SubstructuralDiscipline.Affine);
    }

    public bool Applies(CloneExpression clone)
    {
        if(!clone.IsPending)
        {
            return true;
        }

        if(CallsItself(clone))
        {
            return false;
        }

        return (clone.PendingInto is not { } into || Of(into) == ThisTier.Owned)
            && (Constructs(clone) || (clone.PendingFrom is { } from ? Of(from) : clone.PendingSelf && !ownsSelf && ThisTiers.UncopiedStruct(clone) is null ? ThisTier.None : SourceOf(clone.Source)) < ThisTier.Owned);
    }

    /// <summary>
    /// Whether a pending clone is left out, answered by the inference of the body that holds it, which every consumer reaches
    /// through the compile's per-root cache, so the answer does not depend on which consumer asks first. A clone no inference
    /// decides is made.
    /// </summary>
    public static bool IsElided(CloneExpression clone)
    {
        return clone.IsPending && FlowGraphs.Shared.DecidingRootOf(clone) is { } root && For(root) is var locals && locals.Decides(clone) && !locals.Applies(clone);
    }

    public static Expression Taken(TupleDeconstructionStatement deconstruction)
    {
        return deconstruction.LeaseSplit is { } split && split.Elements.OfType<CloneExpression>().All(clone => !IsElided(clone)) ? split : deconstruction.Initializer;
    }

    private bool Decides(CloneExpression clone)
    {
        return (clone.PendingInto is null || inferred.ContainsKey(clone.PendingInto))
            && (clone.PendingFrom is null || inferred.ContainsKey(clone.PendingFrom) || clone.PendingFrom.IsContextBound || LeasesField(clone.PendingFrom));
    }

    public Expression Effective(Expression expression)
    {
        return OwnershipAnalyzer.Unwrapped(expression) is CloneExpression clone && !Applies(clone) ? Effective(clone.Source) : expression;
    }

    public IEnumerable<Expression> Selected(Expression expression)
    {
        return OwnershipAnalyzer.Selected(expression).SelectMany(leaf => Effective(leaf) is var effective && !ReferenceEquals(effective, leaf)
            ? OwnershipAnalyzer.Selected(effective) : [leaf]);
    }

    public ThisTier Provided(Expression expression)
    {
        return Least(expression, leaf => leaf switch
        {
            LocalReferenceExpression { Local: var alias } when named.TryGetValue(alias, out var referent) && resolving.Add(alias) => Through(alias, referent),
            LocalReferenceExpression reference => Of(reference.Local),
            FieldReferenceExpression field => OwnedSlots.IsOwned(field.Field, field.Field.DeclaringType) ? ThisTier.Owned : ThisTier.None,
            _ => ThisTier.Owned,
        });
    }

    // A ref local is the storage its declaration names, so it grants that storage's tier, never a shared reference's.
    private ThisTier Through(LocalVariable alias, Expression referent)
    {
        var tier = Lends(referent);
        _ = resolving.Remove(alias);
        return tier;
    }

    public ThisTier Lends(Expression expression)
    {
        return Held(expression, lending: true);
    }

    public ThisTier Source(Expression expression)
    {
        return SourceOf(expression);
    }

    private ThisTier SourceOf(Expression expression)
    {
        return Held(expression, lending: false);
    }

    private ThisTier Held(Expression expression, bool lending)
    {
        return Least(expression, leaf => leaf switch
        {
            CloneExpression { IsPending: true } clone => Applies(clone) ? ThisTier.Owned : Held(clone.Source, lending),
            _ when ClrBoundary.RefusedResult(leaf, OwnedSlots.Clones) => ThisTier.Owned,
            ThisExpression => self,
            FieldReferenceExpression { Field: var field } when lending && OwnedSlots.IsOwned(field, field.DeclaringType)
                && (OwnedSlots.IsOwnedValue(leaf.Type) || Origins.IsUnchangeable(leaf.Type)) => ThisTier.Owned,
            FieldReferenceExpression or MemberAccessExpression { Receiver: ThisExpression, Member: FieldResult } when ownDrop && OwnedSlots.IsOwned(leaf) => ThisTier.Owned,
            FieldReferenceExpression when !lending && Leased(leaf) => Capped(self),
            MemberAccessExpression { Receiver: var holder } when !lending && Leased(leaf) => Capped(Held(holder, lending)),
            LocalReferenceExpression or FieldReferenceExpression => Provided(leaf),
            MemberAccessExpression { Member: FieldResult } when !lending && Place.Of(leaf) is not null => Holder(((MemberAccessExpression)leaf).Receiver, lending),
            MemberAccessExpression { Member: FieldResult { Field: var field }, Receiver: var receiver } when lending && OwnedSlots.IsOwned(field, receiver.Type)
                && OwnedSlots.IsOwnedValue(leaf.Type) => Held(receiver, lending),
            MemberAccessExpression { Member: FieldResult } => lending && Unchangeable(leaf.Type) ? ThisTier.Owned : ThisTier.None,
            _ when TaskSources.Fresh(leaf) || TaskSources.Consumed(leaf) => ThisTier.Owned,
            MemberAccessExpression { Member: PropertyResult } or PropertyReferenceExpression or ExtensionPropertyAccessExpression or IndexExpression
                => Unchangeable(leaf.Type) ? ThisTier.Owned : ThisTier.None,
            InvocationExpression call when(call.Signature is not { } signature || !DeclarationTiers.GivesOwned(signature))
                && !Exclusive(call) && !CloneCalls.YieldsOwned(call) && !(call.Method is { } slot && CloneCalls.IsSlot(slot)) && !Unchangeable(call.Type) => ThisTier.None,
            NewExpression creation when Retains(creation) => ThisTier.None,
            _ => ThisTier.Owned,
        });
    }

    private ThisTier Holder(Expression receiver, bool lending)
    {
        var held = Held(receiver, lending);
        return lending && held > ThisTier.None ? ThisTier.Owned : held;
    }

    public static bool Retains(NewExpression creation)
    {
        return OwnedSlots.IsOwnedValue(creation.Type) ? ThisEscapes.Retains(creation) : !ThisTiers.IsValue(creation.Type) && ThisEscapes.Of(creation);
    }

    public static bool Fresh(Expression leaf)
    {
        return leaf switch
        {
            _ when TaskSources.Fresh(leaf) || TaskSources.Consumed(leaf) => true,
            NewExpression creation => !Retains(creation),
            CloneExpression clone => !clone.IsPending,
            DefaultExpression or ReplaceExpression or TupleLiteralExpression => true,
            CastExpression or ImplicitConversionExpression when CallArguments.Of(leaf, OwnedSlots.Clones) is [{ Converted: true }] => true,
            InvocationExpression call => CloneCalls.YieldsOwned(call) || (call.Signature is { } signature && DeclarationTiers.GivesOwned(signature))
                || ClrBoundary.RefusedResult(call, OwnedSlots.Clones),
            _ => ClrBoundary.RefusedResult(leaf, OwnedSlots.Clones),
        };
    }

    public static bool SelectsThis(Expression value, LocalVariable? receiver = null)
    {
        return OwnershipAnalyzer.Selected(value).SelectMany(leaf => leaf is CloneExpression { IsPending: true } clone ? OwnershipAnalyzer.Selected(clone.Source) : [leaf])
            .Any(leaf => ThisTiers.IsSelf(OwnershipAnalyzer.Unwrapped(leaf), receiver));
    }

    private static ThisTier Least(Expression expression, Func<Expression, ThisTier> tier)
    {
        var leaves = OwnershipAnalyzer.Selected(expression).ToList();
        return leaves.Count == 0 ? ThisTier.None : leaves.Min(tier);
    }

    public bool IsReceiver(LocalVariable local)
    {
        return receiver is not null && ReferenceEquals(local, receiver);
    }

    public bool IsCaptured(LocalVariable local)
    {
        return captured.Contains(local);
    }

    public bool IsLoan(LocalVariable local)
    {
        return inferred.TryGetValue(local, out var tier) && tier < ThisTier.Owned;
    }

    public bool IsView(Expression expression)
    {
        var leaves = Selected(expression).ToList();
        return leaves.Count != 0 && leaves.All(leaf => LifetimeOwners.IsView(leaf)
            || (leaf is LocalReferenceExpression reference && IsLoan(reference.Local)) || HeldElsewhere(leaf));
    }

    public bool OwnsBinding(LocalVariable local)
    {
        return bindings.ContainsKey(local) && Of(local) == ThisTier.Owned;
    }

    private bool HeldElsewhere(Expression leaf)
    {
        if(!OwnedSlots.IsOwnedValue(leaf.Type))
        {
            return false;
        }

        if(ThisTiers.IsSelf(leaf, receiver))
        {
            return self < ThisTier.Owned;
        }

        if(leaf is LocalReferenceExpression { Local: var local })
        {
            return local.IsContextBound || local.IsRef || local.Ownership is OwnershipKind.Frozen or OwnershipKind.Borrowed
                || local.Parameter is { Modifier: { IsRef: true } or { Ownership: OwnershipKind.Frozen or OwnershipKind.Borrowed } };
        }

        return !ownDrop && leaf is FieldReferenceExpression or MemberAccessExpression { Member: FieldResult } && OwnedSlots.IsOwned(leaf)
            && (Place.Of(leaf) is not { } place || !(Place.Tracked(place) || (IsCandidate(place.Root) && Of(place.Root) == ThisTier.Owned)));
    }

    public static IEnumerable<LocalVariable> Declared(Statement statement)
    {
        return statement switch
        {
            LocalDeclarationStatement declaration => [declaration.Local],
            TupleDeconstructionStatement deconstruction => deconstruction.Targets,
            _ => [],
        };
    }

    public static IEnumerable<Place> Sources(Expression expression)
    {
        return Holding(OwnershipAnalyzer.Selected(expression).Select(Place.Of));
    }

    public static IEnumerable<Place> Sources(Expression expression, LocalVariable? self, Func<LocalVariable, Expression?>? referent = null)
    {
        return Holding(OwnershipAnalyzer.Selected(expression).Select(leaf => Place.Of(leaf, self, referent)));
    }

    private static IEnumerable<Place> Holding(IEnumerable<Place?> places)
    {
        return places.OfType<Place>()
            .Where(place => place.IsRoot || !ThisTiers.IsValue(place.Type) || OwnedSlots.IsOwnedValue(place.Type) || OwnershipAnalyzer.Substructural(place.Type) != SubstructuralDiscipline.None)
            .Distinct();
    }

    private static IEnumerable<Expression> Leaves(Expression value, LocalVariable local)
    {
        return OwnershipAnalyzer.Selected(value).SelectMany(leaf => leaf is CloneExpression { PendingInto: var into } clone && ReferenceEquals(into, local)
            ? OwnershipAnalyzer.Selected(clone.Source) : [leaf]);
    }

    private IEnumerable<Place> Places(LocalVariable local)
    {
        return demands!.ValuesOf(local).SelectMany(value => Leaves(value, local)).SelectMany(leaf => Leased(leaf) ? Sources(leaf, selfRoot)
                : OwnershipAnalyzer.Unwrapped(leaf) is LocalReferenceExpression { Local: { IsRef: true, Parameter: null, Referent: not null } } ? Sources(leaf, null, alias => alias.Referent) : Sources(leaf))
            .Where(place => !IsReceiver(place.Root)).Distinct();
    }

    private void Forward(IReadOnlyList<LocalVariable> candidates, Dictionary<LocalVariable, ThisTier> required)
    {
        bool changed;
        do
        {
            changed = false;
            foreach(var local in candidates)
            {
                foreach(var value in demands!.ValuesOf(local))
                {
                    foreach(var leaf in OwnershipAnalyzer.Selected(value))
                    {
                        var cloned = leaf is CloneExpression { PendingInto: var into } && ReferenceEquals(into, local);
                        foreach(var source in Sources(cloned ? ((CloneExpression)leaf).Source : leaf))
                        {
                            if(ReferenceEquals(source.Root, local) || !required.TryGetValue(source.Root, out var known))
                            {
                                continue;
                            }

                            var needed = required[local] == ThisTier.Owned
                                ? cloned ? ThisTier.None : source.IsRoot ? ThisTier.Owned : ThisTier.Borrowed
                                : source.IsRoot ? required[local] : ThisTier.Borrowed;
                            needed = demands.Leased(local, needed);
                            if(known < needed)
                            {
                                required[source.Root] = needed;
                                changed = true;
                            }
                        }
                    }
                }
            }
        } while(changed);
    }

    private void Settle(IReadOnlyList<LocalVariable> candidates, InferenceUses uses, IReadOnlyList<WithBlockStatement> installed, IReadOnlyDictionary<LocalVariable, Statement> homes)
    {
        bool changed;
        do
        {
            changed = false;
            foreach(var local in candidates)
            {
                var tier = owners.Contains(local) ? ThisTier.Owned : Infer(local, uses, installed, homes);
                if(tier != inferred[local])
                {
                    inferred[local] = tier;
                    changed = true;
                }
            }
        } while(changed);
    }

    private ThisTier Infer(LocalVariable local, InferenceUses uses, IReadOnlyList<WithBlockStatement> installed, IReadOnlyDictionary<LocalVariable, Statement> homes)
    {
        var values = demands!.ValuesOf(local);
        if(values.Count == 0)
        {
            return ThisTier.Owned;
        }

        var source = values.Select(value => Least(value, leaf => leaf is CloneExpression { PendingInto: var into } clone && ReferenceEquals(into, local)
            ? SourceOf(clone.Source) : Held(leaf, lending: false))).Min();
        var places = Places(local).ToList();
        var home = homes.GetValueOrDefault(local);
        var scoped = installed.Where(scope => home is not null && BodyWalker.DescendantsAndSelf(scope.Body).Contains(home)).SelectMany(scope => Sources(scope.Value)).ToList();
        var pinned = places.Any(place => place.Root.IsContextBound) || scoped.Exists(places.Contains);
        var holds = scoped.Exists(installedField => places.Exists(place => place.IsAncestorOf(installedField)));
        var later = uses.Later.Contains(local) || pinned || holds;
        var overlapping = uses.Overlapping.Contains(local) || holds;
        var chosen = Choose(source, places.Count != 0, later, overlapping, uses.MutatingOverlap.Contains(local));
        var copy = Choose(source, places.Count != 0, later, overlapping, uses.MutatingOverlap.Contains(local), copied: true);
        var capped = uses.ReadAfterHandOff.Contains(local) || places.Exists(place => !place.IsRoot);
        chosen = capped && chosen > ThisTier.Borrowed ? ThisTier.Borrowed : chosen;
        copy = capped && copy > ThisTier.Borrowed ? ThisTier.Borrowed : copy;
        return Patterned(local, chosen) ?? (ThisTiers.IsValueHolder(local.Type) ? StructLease(local, chosen, copy, values, home, uses.MutatingOverlap.Contains(local)) : chosen);
    }

    private bool ByClone(LocalVariable local, ThisTier required)
    {
        if(required < ThisTier.Owned)
        {
            return false;
        }

        var leased = false;
        foreach(var leaf in demands!.ValuesOf(local).SelectMany(OwnershipAnalyzer.Selected))
        {
            if(leaf is CloneExpression { PendingInto: var into } clone && ReferenceEquals(into, local))
            {
                if(CallsItself(clone))
                {
                    return false;
                }

                leased |= SourceOf(clone.Source) is > ThisTier.None and < ThisTier.Owned;
            }
            else if(Held(leaf, lending: false) < ThisTier.Owned)
            {
                return false;
            }
        }

        return leased;
    }

    private bool CallsItself(CloneExpression clone)
    {
        return ownClone && !clone.CopiesOwnedFields && (SelectsThis(clone.Source, receiver) || OwnershipAnalyzer.Selected(clone.Source).Select(OwnershipAnalyzer.Unwrapped)
            .Any(leaf => leaf is LocalReferenceExpression { Local: var local } && IsCandidate(local) && StandsForThis(local, [])));
    }

    private bool StandsForThis(LocalVariable local, HashSet<LocalVariable> visiting)
    {
        return visiting.Add(local) && demands!.ValuesOf(local).SelectMany(value => Leaves(value, local)).Select(OwnershipAnalyzer.Unwrapped).Any(leaf
            => ThisTiers.IsSelf(leaf, receiver) || (leaf is LocalReferenceExpression { Local: var source } && IsCandidate(source) && StandsForThis(source, visiting)));
    }

    private (Expression Value, Expression Leaf)? Unowned(LocalVariable local)
    {
        foreach(var value in demands!.ValuesOf(local))
        {
            foreach(var leaf in Leaves(value, local))
            {
                if(SourceOf(leaf) == ThisTier.None && !RefusedAtSource(leaf))
                {
                    return (value, leaf);
                }
            }
        }

        return null;
    }

    private bool RefusedAtSource(Expression leaf)
    {
        return leaf switch
        {
            _ when !OwnedTypes.IsOwnedType(leaf.Type, OwnedSlots.Clones) => true,
            LocalReferenceExpression { Local: var bound } when narrowed.TryGetValue(bound, out var scrutinee)
                => HandOuts.Unproven(scrutinee.Type, bound.Type, OwnedSlots.Clones, interner: null),
            MemberAccessExpression { Member: PropertyResult } or PropertyReferenceExpression or ExtensionPropertyAccessExpression or IndexExpression => true,
            InvocationExpression { Method: null } or ErrorExpression or UnresolvedExpression or AssignmentExpression { IsCoalescing: true } => true,
            InvocationExpression call when FlowGraphs.Shared.RefusesClosing(call.Node) => true,
            InvocationExpression awaited when TaskSources.AwaitsRefused(awaited) => true,
            InvocationExpression { Signature: { } refused } when DeclarationTiers.RefusesRefReturn(refused) => true,
            LocalReferenceExpression { Local: var local } => DeclarationTiers.RefusesParameter(local, OwnedSlots.Clones) || quiet.Contains(local) || refusedSources.Contains(local),
            FieldReferenceExpression { Field: var field } => Undeclarable(field),
            MemberAccessExpression { Member: FieldResult { Field: var field } } => Undeclarable(field),
            _ => false,
        };
    }

    public bool IsPatternVariable(LocalVariable local)
    {
        return narrowed.ContainsKey(local);
    }

    public static IEnumerable<(LocalVariable Binding, Expression Scrutinee)> Narrowings(IEnumerable<object> nodes)
    {
        return PatternBindings.Sites(nodes).Where(site => site is { Nested: false, Pattern: TypeTestPattern }).Select(site => (site.Binding, site.Scrutinee));
    }

    private static bool Undeclarable(Field field)
    {
        return field.Modifiers.IsStatic || field.DeclaringType is not { } declaring || !OwnedTypes.IsOwnedType(declaring, OwnedSlots.Clones);
    }

    private bool Ungranted(Expression leaf, HashSet<LocalVariable> visiting)
    {
        if(!OwnedSlots.IsOwnedValue(leaf.Type) || !OwnedSlots.IsOwned(leaf) || Leased(leaf))
        {
            return false;
        }

        switch(leaf)
        {
            case FieldReferenceExpression:
                return !ownDrop;
            case MemberAccessExpression { Receiver: var receiver, Member: FieldResult }:
                if(ThisTiers.IsSelf(OwnershipAnalyzer.Unwrapped(receiver), this.receiver))
                {
                    return !ownDrop;
                }

                if(Place.Of(leaf) is not { } place)
                {
                    return true;
                }

                return !Place.Tracked(place) && !(IsCandidate(place.Root) && Anchored(place.Root, visiting));
            default:
                return false;
        }
    }

    private bool Anchored(LocalVariable local, HashSet<LocalVariable> visiting)
    {
        if(!visiting.Add(local))
        {
            return true;
        }

        var anchored = demands!.ValuesOf(local).SelectMany(value => Leaves(value, local)).All(leaf => OwnershipAnalyzer.Unwrapped(leaf) switch
        {
            var root when ThisTiers.IsSelf(root, receiver) => false,
            LocalReferenceExpression { Local: var source } when IsCandidate(source) => Anchored(source, visiting),
            var other => !Ungranted(other, visiting),
        });
        _ = visiting.Remove(local);
        return anchored;
    }

    private static bool Unchangeable(IMistType type)
    {
        return Origins.IsUnchangeable(type) && !OwnedSlots.IsOwnedValue(type);
    }

    private static bool Exclusive(Expression expression)
    {
        return OwnershipAnalyzer.Substructural(expression.Type) is SubstructuralDiscipline.Linear or SubstructuralDiscipline.Affine;
    }
}