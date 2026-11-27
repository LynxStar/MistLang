using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;

namespace Mist.ProgramAnalysis;

// Inference is an annotation of the finished body, shared by rights, flow and cleanup consumers.
internal sealed class LocalOwnership
{
    public static readonly LocalOwnership Empty = new();

    private readonly Dictionary<LocalVariable, ThisTier> inferred = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<LocalVariable, LocalDeclarationStatement> declarations;
    private readonly Dictionary<LocalVariable, Expression> bindings = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<LocalVariable> resolving = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<LocalVariable> captured;
    private readonly HashSet<LocalVariable> passedByRef = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<LocalVariable> refusedLambdaParameters = new(ReferenceEqualityComparer.Instance);

    private LocalOwnership()
    {
        declarations = [];
        captured = [];
    }

    private LocalOwnership(object root)
    {
        var nodes = BodyWalker.DescendantsAndSelf(root).ToList();
        declarations = nodes.OfType<LocalDeclarationStatement>().ToDictionary(declaration => declaration.Local);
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

        var candidates = declarations.Values.Where(declaration => declaration.Local.InfersOwnership).ToList();
        var demands = candidates.ToDictionary(declaration => declaration.Local, _ => ThisTier.None);
        var tiers = new ThisTiers();

        void demand(Expression expression, ThisTier required)
        {
            foreach(var local in OwnershipAnalyzer.Selected(expression).OfType<LocalReferenceExpression>().Select(reference => reference.Local))
            {
                if(demands.TryGetValue(local, out var known) && required > known)
                {
                    demands[local] = required;
                }
            }
        }

        void arguments(object call)
        {
            foreach(var (value, parameter) in CallArguments.Of(call, OwnedSlots.Clones) ?? [])
            {
                if(TierAnalyzer.BareRef(parameter.Modifier) && OwnershipAnalyzer.Unwrapped(value) is LocalReferenceExpression { Local: var passed })
                {
                    _ = passedByRef.Add(passed);
                }

                var required = parameter.Modifier.Ownership == OwnershipKind.Owned
                    || (!parameter.Modifier.IsRef && parameter.Modifier.Ownership == OwnershipKind.Unrestricted && Exclusive(value))
                    ? ThisTier.Owned : ThisTiers.LendTier(parameter);
                demand(value, required);
            }
        }

        foreach(var node in nodes)
        {
            if(CallArguments.IsOperatorCall(node))
            {
                arguments(node);
            }

            switch(node)
            {
                case InvocationExpression call:
                    if(ThisTiers.ReceiverOf(call) is { } receiver && call.Method is { } method)
                    {
                        demand(receiver, method.Name == "Drop" && Exclusive(receiver) ? ThisTier.Owned : tiers.Required(method));
                    }

                    arguments(call);
                    break;
                case NewExpression or ObjectInitializerAssignment:
                    arguments(node);
                    break;
                case ReturnStatement { Value: { } value, IsRef: false }:
                    demand(value, ThisTier.Owned);
                    break;
                case LocalDeclarationStatement { Initializer: { } value } declaration:
                    demand(value, DeclarationTiers.Honoured(declaration.Local, OwnedSlots.Clones) switch
                    {
                        OwnershipKind.Owned => ThisTier.Owned,
                        OwnershipKind.Borrowed => ThisTier.Borrowed,
                        OwnershipKind.Frozen => ThisTier.Frozen,
                        _ => ThisTier.None,
                    });
                    break;
                case AssignmentExpression assignment when ThisTiers.OwnedSlot(assignment.Target) is not null:
                    demand(assignment.Value, ThisTier.Owned);
                    break;
                case CompoundAssignmentExpression compound when ThisTiers.OwnedSlot(compound.Target) is not null:
                    demand(compound, ThisTier.Owned);
                    break;
                case SwapExpression or ReplaceExpression:
                    foreach(var (_, value) in Exchanges.Stores(node).Where(store => ThisTiers.OwnedSlot(store.Target) is not null))
                    {
                        demand(value, ThisTier.Owned);
                    }

                    break;
            }
        }

        var uses = InferenceUses.Of(root, candidates, FlowGraphs.Shared.GraphOf(root));
        var installed = nodes.OfType<WithBlockStatement>().ToList();
        var assigned = nodes.OfType<AssignmentExpression>().Select(assignment => (assignment.Target, assignment.Value))
            .Concat(nodes.OfType<CompoundAssignmentExpression>().Select(compound => (compound.Target, Value: (Expression)compound)))
            .Concat(nodes.SelectMany(Exchanges.Stores))
            .Where(write => write.Target is LocalReferenceExpression)
            .GroupBy(write => ((LocalReferenceExpression)write.Target).Local)
            .ToDictionary(group => group.Key, group => group.Select(write => write.Value).ToList());
        foreach(var declaration in candidates)
        {
            inferred[declaration.Local] = ThisTier.Owned;
        }

        bool changed;
        do
        {
            changed = false;
            foreach(var declaration in candidates)
            {
                if(declaration.Initializer is not { } value)
                {
                    continue;
                }

                var required = demands[declaration.Local];
                var forwarded = Sources(value).Concat(assigned.TryGetValue(declaration.Local, out var writes)
                    ? writes.SelectMany(Sources) : []);
                foreach(var source in forwarded)
                {
                    if((required > ThisTier.None || !source.IsRoot) && demands.TryGetValue(source.Root, out var known))
                    {
                        var needed = required == ThisTier.Owned && !OnNewSlot(source) ? ThisTier.Owned : ThisTier.Borrowed;
                        if(known < needed)
                        {
                            demands[source.Root] = needed;
                            changed = true;
                        }
                    }
                }
            }
        } while(changed);

        do
        {
            changed = false;
            foreach(var declaration in candidates)
            {
                var local = declaration.Local;
                if(declaration.Initializer is not { } value)
                {
                    continue;
                }

                var required = demands[local];
                var source = SourceOf(value);
                if(assigned.TryGetValue(local, out var writes))
                {
                    source = writes.Aggregate(source, (available, written) => (ThisTier)Math.Min((int)available, (int)SourceOf(written)));
                }

                var places = Sources(value).ToList();
                var pinned = places.Any(place => place.Root.IsContextBound) || installed.Any(scope => BodyWalker.DescendantsAndSelf(scope.Body).Contains(declaration)
                    && Sources(scope.Value).Any(place => places.Contains(place)));
                var later = uses.Later.Contains(local) || pinned;
                var chosen = Choose(source, required, places.Count != 0, later, uses.Overlapping.Contains(local), Exclusive(value), uses.MutatingOverlap.Contains(local));
                var inferredTier = places.Exists(OnNewSlot) ? (ThisTier)Math.Min((int)chosen, (int)ThisTier.Borrowed)
                    : places.Exists(place => !place.IsRoot) ? source : chosen;
                if(Shared(local))
                {
                    inferredTier = ThisTier.None;
                }

                if(inferredTier != inferred[local])
                {
                    inferred[local] = inferredTier;
                    changed = true;
                }


            }
        } while(changed);
    }

    public static LocalOwnership For(object root)
    {
        return FlowGraphs.Shared.OwnershipOf(root, static value => new LocalOwnership(value));
    }

    public static ThisTier Choose(ThisTier source, ThisTier required, bool forwards, bool later, bool overlapping, bool exclusive, bool mutatingOverlap = false)
    {
        if(source == ThisTier.None)
        {
            return ThisTier.None;
        }

        if(required == ThisTier.Owned)
        {
            return source;
        }

        if(!exclusive && required == ThisTier.None)
        {
            return ThisTier.None;
        }

        var cap = ThisTier.Owned;
        if(forwards && later)
        {
            cap = mutatingOverlap ? ThisTier.ReadonlyRef : overlapping ? ThisTier.Frozen : ThisTier.Borrowed;
        }

        return source < cap ? source : cap;
    }

    public ThisTier Of(LocalVariable local)
    {
        if(inferred.TryGetValue(local, out var found))
        {
            return found;
        }

        if(refusedLambdaParameters.Contains(local))
        {
            return ThisTier.Owned;
        }

        if(bindings.TryGetValue(local, out var installed) && resolving.Add(local))
        {
            var provided = SourceOf(installed);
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

    public ThisTier Provided(Expression expression)
    {
        return Least(expression, leaf => leaf switch
        {
            LocalReferenceExpression reference => Of(reference.Local),
            FieldReferenceExpression field => OwnedSlots.IsV2(field.Field) ? ThisTier.Owned : ThisTier.None,
            _ => ThisTier.Owned,
        });
    }

    /// <summary>
    /// The access a <c>borrowed</c> or <c>frozen</c> binding or argument can take from a source, which only an
    /// exclusive holder gives (ownership-v2 Requirement 9.6): an owned or lent binding, an owned member of a
    /// holder that is not shared (owned-fields Requirement 2), a construction keeping <c>this</c> private, or a
    /// call returning owned. What an owned member of a lent holder gives is not narrowed here.
    /// </summary>
    public ThisTier Lends(Expression expression)
    {
        return Held(expression, lending: true);
    }

    private ThisTier SourceOf(Expression expression)
    {
        return Held(expression, lending: false);
    }

    private ThisTier Held(Expression expression, bool lending)
    {
        return Least(expression, leaf => leaf switch
        {
            FieldReferenceExpression { Field: var field } when lending && OwnedSlots.IsOwned(field, field.DeclaringType)
                && (OwnedSlots.IsOwnedValue(leaf.Type) || Origins.IsUnchangeable(leaf.Type)) => ThisTier.Owned,
            LocalReferenceExpression or FieldReferenceExpression => Provided(leaf),
            MemberAccessExpression { Member: FieldResult { Field: var field }, Receiver: var receiver } when OwnedSlots.IsV2(field)
                => lending && OwnedSlots.IsOwnedValue(leaf.Type) ? Held(receiver, lending) : Holder(receiver, lending),
            MemberAccessExpression { Member: FieldResult } when !lending && Place.Of(leaf) is { } slot && OnNewSlot(slot) => Holder(((MemberAccessExpression)leaf).Receiver, lending),
            MemberAccessExpression { Member: FieldResult { Field: var field }, Receiver: var receiver } when lending && OwnedSlots.IsOwned(field, receiver.Type)
                && OwnedSlots.IsOwnedValue(leaf.Type) => Held(receiver, lending),
            MemberAccessExpression { Member: FieldResult } => lending && Unchangeable(leaf.Type) ? ThisTier.Owned : ThisTier.None,
            MemberAccessExpression { Member: PropertyResult } or PropertyReferenceExpression or ExtensionPropertyAccessExpression or IndexExpression
                => Unchangeable(leaf.Type) ? ThisTier.Owned : ThisTier.None,
            InvocationExpression call when(call.Signature is not { } signature || !DeclarationTiers.GivesOwned(signature))
                && !Exclusive(call) && !CloneCalls.YieldsOwned(call) && !Unchangeable(call.Type) => ThisTier.None,
            NewExpression creation when IsLeaky(creation) => ThisTier.None,
            _ => ThisTier.Owned,
        });
    }

    private ThisTier Holder(Expression receiver, bool lending)
    {
        var held = Held(receiver, lending);
        return lending && held > ThisTier.None ? ThisTier.Owned : held;
    }

    public static bool IsLeaky(NewExpression creation)
    {
        return !ThisTiers.IsValue(creation.Type) && ThisEscapes.Of(creation);
    }

    private static ThisTier Least(Expression expression, Func<Expression, ThisTier> tier)
    {
        var leaves = OwnershipAnalyzer.Selected(expression).ToList();
        return leaves.Count == 0 ? ThisTier.None : leaves.Min(tier);
    }

    public bool IsCaptured(LocalVariable local)
    {
        return captured.Contains(local);
    }

    private bool Shared(LocalVariable local)
    {
        return ((captured.Contains(local) && (!ThisTiers.IsValue(local.Type) || OwnedSlots.IsOwnedValue(local.Type))) || passedByRef.Contains(local)) && !Unchangeable(local.Type)
            && OwnershipAnalyzer.Substructural(local.Type) is not (SubstructuralDiscipline.Linear or SubstructuralDiscipline.Affine);
    }

    public bool IsLoan(LocalVariable local)
    {
        return inferred.TryGetValue(local, out var tier) && tier < ThisTier.Owned
            && (tier > ThisTier.None || OwnershipAnalyzer.Substructural(local.Type) != SubstructuralDiscipline.Relevant)
            && declarations[local].Initializer is { } value && Sources(value).Any();
    }

    public bool IsView(Expression expression)
    {
        var leaves = OwnershipAnalyzer.Selected(expression).ToList();
        return leaves.Count != 0 && leaves.All(leaf => LifetimeOwners.IsView(leaf)
            || (leaf is LocalReferenceExpression reference && IsLoan(reference.Local)));
    }

    public static IEnumerable<Place> Sources(Expression expression)
    {
        return OwnershipAnalyzer.Selected(expression).Select(Place.Of).OfType<Place>()
            .Where(place => place.IsRoot || !ThisTiers.IsValue(place.Type) || OwnedSlots.IsOwnedValue(place.Type) || OwnershipAnalyzer.Substructural(place.Type) != SubstructuralDiscipline.None)
            .Distinct();
    }

    private static bool Unchangeable(IMistType type)
    {
        return Origins.IsUnchangeable(type) && !OwnedSlots.IsOwnedValue(type);
    }

    private static bool OnNewSlot(Place place)
    {
        return place.Path.Any(field => !OwnedSlots.IsV2(field));
    }

    private static bool Exclusive(Expression expression)
    {
        return OwnershipAnalyzer.Substructural(expression.Type) is SubstructuralDiscipline.Linear or SubstructuralDiscipline.Affine;
    }
}