using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;

namespace Mist.ProgramAnalysis;

/// <summary>
/// The candidates of one body and what their own uses and writes ask of them, read without any local's tier, so that
/// <see cref="ThisTiers"/> can read a local's demand on <c>this</c> before <see cref="LocalOwnership"/> exists.
/// </summary>
internal sealed class LocalDemands
{
    private readonly Dictionary<LocalVariable, List<(ThisTier Tier, Expression Site)>> uses = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<LocalVariable, List<Expression>> values = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<LocalVariable> consumed = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<LocalVariable, Expression> referents = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<LocalVariable, PatternSite> patterns = new(ReferenceEqualityComparer.Instance);
    private readonly LeaseViews views;

    private LocalDemands(IReadOnlyList<object> nodes, ThisTiers tiers)
    {
        views = new LeaseViews(nodes);

        foreach(var node in nodes)
        {
            switch(node)
            {
                case LocalDeclarationStatement { Local: { IsRef: true, IsReadonly: false, Parameter: null } alias, Initializer: { } referent }:
                    referents[alias] = OwnershipAnalyzer.Unwrapped(referent);
                    break;

                case LocalDeclarationStatement { Local: var local } when LocalOwnership.IsCandidate(local):
                    Add(local);
                    if(node is LocalDeclarationStatement { Initializer: { } initializer })
                    {
                        values[local].Add(initializer);
                    }

                    break;

                case TupleDeconstructionStatement deconstruction:
                    var literal = OwnershipAnalyzer.Unwrapped(deconstruction.Initializer) as TupleLiteralExpression;
                    for(var i = 0; i < deconstruction.Targets.Count; i++)
                    {
                        if(LocalOwnership.IsCandidate(deconstruction.Targets[i]))
                        {
                            Add(deconstruction.Targets[i]);
                            if(literal is not null && literal.Elements.Count == deconstruction.Targets.Count)
                            {
                                values[deconstruction.Targets[i]].Add(literal.Elements[i]);
                            }
                            else
                            {
                                _ = consumed.Add(deconstruction.Targets[i]);
                            }
                        }
                    }

                    break;
            }
        }

        foreach(var site in PatternBindings.Sites(nodes).Where(Leases))
        {
            Add(site.Binding);
            values[site.Binding].Add(site.Scrutinee);
            patterns[site.Binding] = site;
        }

        foreach(var node in nodes)
        {
            Collect(node, tiers);
        }
    }

    /// <summary>
    /// A pattern variable that lends its scrutinee (ownership-v3 Requirement 10.1) is a candidate valued at what it tests, so its
    /// tier is a demand on the root it leases. A moving, nested or payload binding, and one whose scrutinee only a temporary
    /// holds, owns or is refused instead, and a pending clone in the scrutinee is read through, since no tier is settled yet.
    /// </summary>
    private bool Leases(PatternSite site)
    {
        return site is { Moves: false, Nested: false, Payload: false, Binding.IsFailed: false } && LocalOwnership.IsCandidate(site.Binding)
            && Temporaries.Of(site.Scrutinee, alias => referents.GetValueOrDefault(alias), static _ => true) is { Whole: false, Refused: false } scrutiny
            && scrutiny.Held.Count != 0;
    }

    public PatternSite? PatternOf(LocalVariable local)
    {
        return patterns.GetValueOrDefault(local);
    }

    public IReadOnlyCollection<LocalVariable> Candidates => values.Keys;

    public static LocalDemands Of(object root, ThisTiers tiers)
    {
        return new LocalDemands(BodyWalker.DescendantsAndSelf(root).ToList(), tiers);
    }

    public IReadOnlyList<Expression> ValuesOf(LocalVariable local)
    {
        return values.TryGetValue(local, out var found) ? found : [];
    }

    public bool IsConsumedSplit(LocalVariable local)
    {
        return consumed.Contains(local);
    }

    public IReadOnlyList<(ThisTier Tier, Expression Site)> UsesOf(LocalVariable local)
    {
        return uses.TryGetValue(local, out var found) ? found : [];
    }

    public ThisTier Required(LocalVariable local)
    {
        return UsesOf(local).Select(use => use.Tier).DefaultIfEmpty(ThisTier.None).Max();
    }

    /// <summary>
    /// What a local's own uses ask of it, raised by what every local copied from it asks: a copy of a lease is a lease of the
    /// same lender, so <c>var a = t; a.Gear = 8;</c> asks <c>t</c> for borrowed. An owned demand a pending clone into the copy
    /// answers asks nothing of the source.
    /// </summary>
    public ThisTier Reached(LocalVariable local)
    {
        return Reached(local, new HashSet<LocalVariable>(ReferenceEqualityComparer.Instance));
    }

    private ThisTier Reached(LocalVariable local, HashSet<LocalVariable> visiting)
    {
        var reached = Required(local);
        if(!visiting.Add(local))
        {
            return reached;
        }

        foreach(var (copy, known) in values)
        {
            foreach(var leaf in known.SelectMany(OwnershipAnalyzer.Selected))
            {
                var cloned = leaf is CloneExpression { PendingInto: var into } && ReferenceEquals(into, copy);
                if(OwnershipAnalyzer.Unwrapped(Referent(cloned ? ((CloneExpression)leaf).Source : leaf)) is LocalReferenceExpression { Local: var source }
                    && ReferenceEquals(source, local) && Leased(copy, Reached(copy, visiting)) is var asked && !(cloned && asked == ThisTier.Owned) && asked > reached)
                {
                    reached = asked;
                }
            }
        }

        _ = visiting.Remove(local);
        return reached;
    }

    public ThisTier Leased(LocalVariable local, ThisTier asked)
    {
        return patterns.ContainsKey(local) && asked > ThisTier.Borrowed ? ThisTier.Borrowed : asked;
    }

    private void Add(LocalVariable local)
    {
        _ = values.TryAdd(local, []);
        _ = uses.TryAdd(local, []);
    }

    private void Collect(object node, ThisTiers tiers)
    {
        if(CallArguments.IsOperatorCall(node))
        {
            Arguments(node);
        }

        switch(node)
        {
            case InvocationExpression call:
                if(ThisTiers.ReceiverOf(call) is { } receiver && call.Method is { } method)
                {
                    Demand(receiver, method.Name == "Drop" && method.ParametersList.Count == 0 && Exclusive(receiver) ? ThisTier.Owned : tiers.Required(method), call);
                    if(ThisTiers.IsValue(Requirement.Unrefined(receiver.Type)) && tiers.ChangesOrdinary(method))
                    {
                        Changed(receiver, call);
                    }
                }

                Arguments(call);
                break;
            case NewExpression or ObjectInitializerAssignment:
                Arguments(node);
                if(node is ObjectInitializerAssignment { Add: null, Value: var entry } initialized && Owning(initialized.Member))
                {
                    Demand(entry, ThisTier.Owned, entry);
                }

                break;
            case ReturnStatement { Value: { } value, IsRef: false }:
                Demand(value, ThisTier.Owned, value);
                break;
            case LocalDeclarationStatement { Initializer: { } value } declaration:
                Demand(value, Declared(declaration.Local), value);
                if(declaration.Local is { IsRef: true, IsReadonly: false })
                {
                    Path(OwnershipAnalyzer.Unwrapped(value), ThisTier.Borrowed, value, writes: true);
                }

                break;
            case TupleDeconstructionStatement { LeaseSplit: null } deconstruction when OwnershipAnalyzer.Unwrapped(deconstruction.Initializer) is not TupleLiteralExpression:
                Demand(deconstruction.Initializer, ThisTier.Owned, deconstruction.Initializer);
                break;
            case AssignmentExpression assignment:
                foreach(var (target, value) in Deconstructions.Pairs(assignment))
                {
                    Write(target, value);
                }

                break;
            case CompoundAssignmentExpression compound:
                Write(compound.Target, compound);
                break;
            case IsPatternExpression or SwitchExpression:
                foreach(var site in PatternBindings.Sites([node]).Where(PatternBindings.Takes))
                {
                    if(Tested(site.Scrutinee) is LocalReferenceExpression scrutinee)
                    {
                        Demand(scrutinee, ThisTier.Owned, scrutinee);
                    }
                }

                break;
            case MemberAccessExpression or IndexExpression when tiers.GetterHolder(node) is { } read:
                Changed(read, (Expression)node);
                break;
            case SwapExpression or ReplaceExpression:
                foreach(var written in Exchanges.Written(node))
                {
                    Demand(written, ThisTier.Owned, written);
                    Path(OwnershipAnalyzer.Unwrapped(written), ThisTier.Borrowed, written, writes: true);
                }

                foreach(var (target, value) in Exchanges.Stores(node))
                {
                    if(target is LocalReferenceExpression { Local: var local } && values.TryGetValue(local, out var known))
                    {
                        known.Add(node is SwapExpression swap ? swap : value);
                    }
                    else if(ThisTiers.OwnedSlot(target) is not null)
                    {
                        Demand(value, ThisTier.Owned, value);
                    }
                }

                break;
        }
    }

    private void Write(Expression target, Expression value)
    {
        target = Referent(target);

        if(target is LocalReferenceExpression { Local: var local })
        {
            if(values.TryGetValue(local, out var known))
            {
                known.Add(value);
            }
            else if(local is { IsRef: false })
            {
                Demand(value, Declared(local), value);
            }

            return;
        }

        if(ThisTiers.OwnedSlot(target) is not null)
        {
            Demand(value, ThisTier.Owned, value);
            Path(target, ThisTier.Borrowed, target, writes: true);
        }

        if(target switch
        {
            MemberAccessExpression { Member: PropertyResult { Property: { Modifiers.IsStatic: false, Setter: not null } }, Receiver: var holder } => holder,
            IndexExpression { Indexer.Setter: not null, Receiver: var holder } => holder,
            _ => null,
        } is { } set && ThisTiers.IsValue(Requirement.Unrefined(set.Type)))
        {
            Changed(set, target);
        }
    }

    private void Changed(Expression changed, Expression site)
    {
        var current = OwnershipAnalyzer.Unwrapped(changed);
        while(current is MemberAccessExpression { Member: FieldResult { Field: var field }, Receiver: var holder }
            && ThisTiers.IsValueHolder(holder.Type) && !OwnedSlots.IsOwned(field, holder.Type))
        {
            current = OwnershipAnalyzer.Unwrapped(holder);
        }

        Path(current, ThisTier.Borrowed, site, writes: true);
    }

    private void Arguments(object call)
    {
        foreach(var (value, _, taken) in CallArguments.Of(call, OwnedSlots.Clones) ?? [])
        {
            var required = taken switch
            {
                { Ownership: OwnershipKind.Owned } or { IsRef: true, IsReadonly: false, Ownership: OwnershipKind.Borrowed } => ThisTier.Owned,
                { Ownership: OwnershipKind.Borrowed } => ThisTier.Borrowed,
                { Ownership: OwnershipKind.Frozen } => ThisTier.Frozen,
                { IsRef: true, IsReadonly: true } => ThisTier.ReadonlyRef,
                { IsRef: false, Ownership: OwnershipKind.Unrestricted } when Exclusive(value) => ThisTier.Owned,
                _ => ThisTier.None,
            };
            Demand(value, required, value);

            if(taken is { IsRef: true, IsReadonly: false })
            {
                Path(OwnershipAnalyzer.Unwrapped(value), ThisTier.Borrowed, value, writes: true);
            }
        }
    }

    private static Expression Tested(Expression scrutinee)
    {
        return OwnershipAnalyzer.Unwrapped(scrutinee) switch
        {
            AssignmentExpression { Target: var target } => Tested(target),
            CompoundAssignmentExpression { Target: var target } => Tested(target),
            var tested => tested,
        };
    }

    private void Demand(Expression expression, ThisTier required, Expression site)
    {
        if(required == ThisTier.None)
        {
            return;
        }

        foreach(var selected in OwnershipAnalyzer.Selected(expression))
        {
            var leaf = Referent(selected);

            if(!ReferenceEquals(leaf, selected))
            {
                Demand(leaf, required, site);
            }
            else if(leaf is LocalReferenceExpression { Local: var local } && uses.TryGetValue(local, out var known))
            {
                known.Add((required, site));
            }
            else
            {
                Path(leaf, required, site);
            }
        }
    }

    /// <summary>
    /// A field path asks its root for borrowed at most (ownership-v3 Requirement 7.5). Reading a copyable field asks nothing,
    /// but writing one, by a store, a writable <c>ref</c> or a slot borrow, changes its holder all the same.
    /// </summary>
    private void Path(Expression leaf, ThisTier required, Expression site, bool writes = false)
    {
        leaf = Referent(leaf);

        if(leaf is MemberAccessExpression { Member: FieldResult { Field: var field }, Receiver: var receiver } && OwnedSlots.IsOwned(field, receiver.Type)
            && (writes || OwnedSlots.IsOwnedValue(leaf.Type)))
        {
            var reached = required < ThisTier.Borrowed ? required : ThisTier.Borrowed;
            var holder = writes ? Viewed(receiver) : Referent(receiver);
            if(holder is LocalReferenceExpression { Local: var root } && uses.TryGetValue(root, out var known))
            {
                known.Add((reached, site));
            }
            else
            {
                Path(holder, reached, site, writes);
            }
        }
    }

    private Expression Viewed(Expression holder)
    {
        var seen = new HashSet<LocalVariable>(ReferenceEqualityComparer.Instance);
        holder = Referent(holder);
        while(OwnershipAnalyzer.Unwrapped(holder) is LocalReferenceExpression { Local: var view } && !uses.ContainsKey(view) && views.Of(view) is { } named && seen.Add(view))
        {
            holder = Referent(named);
        }

        return holder;
    }

    private Expression Referent(Expression expression)
    {
        var current = OwnershipAnalyzer.Unwrapped(expression);
        var seen = new HashSet<LocalVariable>(ReferenceEqualityComparer.Instance);

        while(current is LocalReferenceExpression { Local: var alias } && referents.TryGetValue(alias, out var referent) && seen.Add(alias))
        {
            current = referent;
        }

        return ReferenceEquals(current, OwnershipAnalyzer.Unwrapped(expression)) ? expression : current;
    }

    private static ThisTier Declared(LocalVariable local)
    {
        return DeclarationTiers.Honoured(local, OwnedSlots.Clones) switch
        {
            OwnershipKind.Owned => ThisTier.Owned,
            OwnershipKind.Borrowed => ThisTier.Borrowed,
            OwnershipKind.Frozen => ThisTier.Frozen,
            _ => ThisTier.None,
        };
    }

    private static bool Owning(LookupResult? member)
    {
        return member is FieldResult { Field: var field } && OwnedSlots.IsOwned(field, field.DeclaringType);
    }

    private static bool Exclusive(Expression expression)
    {
        return OwnershipAnalyzer.Substructural(expression.Type) is SubstructuralDiscipline.Linear or SubstructuralDiscipline.Affine;
    }
}