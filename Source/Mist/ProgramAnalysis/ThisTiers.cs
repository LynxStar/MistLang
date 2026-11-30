using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis;

/// <summary>
/// Method requirements compose over field operations and calls on this; local bindings supply access
/// through <see cref="LocalOwnership"/>, so provenance and use constraints have one decision point.
/// </summary>
internal sealed partial class ThisTiers
{
    private readonly Dictionary<object, IReadOnlyDictionary<Field, FieldUse>> uses = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<object> visitingUses = new(ReferenceEqualityComparer.Instance);
    private ReadonlyInference? readonlyInference;

    public static string Display(ThisTier tier)
    {
        return tier switch
        {
            ThisTier.None => "shared reference",
            ThisTier.ReadonlyRef => "readonly ref",
            ThisTier.Frozen => "frozen",
            ThisTier.Borrowed => "borrowed",
            _ => "owned",
        };
    }

    public static LocalVariable? ExtensionReceiver(object? member)
    {
        var block = member switch
        {
            Method method => (method.SourceDeclaration ?? method).DeclaringBlock,
            Property property => property.DeclaringBlock,
            _ => null,
        };

        return block?.Receiver is { } receiver && OwnedSlots.IsOwnedValue(receiver.Type) ? receiver : null;
    }

    public static LocalVariable? ValueReceiver(object? member)
    {
        var block = member switch
        {
            Method method => (method.SourceDeclaration ?? method).DeclaringBlock,
            Property property => property.DeclaringBlock,
            _ => null,
        };

        return block?.Receiver is { } receiver && IsValue(Requirement.Unrefined(receiver.Type)) && OwnedTypes.IsOwnedType(receiver.Type, OwnedSlots.Clones) ? receiver : null;
    }

    public bool ChangesOrdinary(Method callee)
    {
        var declaration = callee.SourceDeclaration ?? callee;
        return declaration is { Modifiers.IsStatic: false, DeclaringType: StructType { IsIntrinsic: false } owner } and not Constructor
            && !OwnedTypes.IsOwnedType(owner, OwnedSlots.Clones)
            && (declaration.Body is null
                ? ForeignMembers.Is(declaration) && !declaration.Modifiers.IsIntrinsic && !declaration.Modifiers.IsReadonly && !owner.IsReadonly
                : !(readonlyInference ??= new ReadonlyInference(shared: this)).IsReadonly(declaration));
    }

    public Expression? GetterHolder(object node)
    {
        return node switch
        {
            MemberAccessExpression { Member: PropertyResult { Property: { Modifiers.IsStatic: false, Getter: { } getter, DeclaringType: StructType owner } property }, Receiver: var receiver }
                when Changes(getter, owner, receiver) && !(readonlyInference ??= new ReadonlyInference(shared: this)).IsReadonlyGetter(property) => receiver,
            IndexExpression { Indexer: { Getter: { } getter, DeclaringType: StructType owner } indexer, Receiver: var receiver }
                when Changes(getter, owner, receiver) && !(readonlyInference ??= new ReadonlyInference(shared: this)).IsReadonlyGetter(indexer) => receiver,
            _ => null,
        };
    }

    private static bool Changes(PropertyAccessor getter, StructType owner, Expression receiver)
    {
        return (getter.Body is not null || getter.ExpressionBody is not null) && !OwnedTypes.IsOwnedType(owner, OwnedSlots.Clones) && IsValue(Requirement.Unrefined(receiver.Type));
    }

    public static bool IsValueHolder(IMistType type)
    {
        return IsValue(Requirement.Unrefined(type)) || OwnedTypes.Unwrapped(type) is ITupleType;
    }

    private ThisTier Needed(Method method, LocalVariable? receiver)
    {
        var body = method.Body!;
        var needed = ThisTier.None;
        var views = new LeaseViews(BodyWalker.DescendantsAndSelf(body));
        var locals = LocalDemands.Of(body, this);
        var referents = OwnedTargets.Referents(body);

        foreach(var node in BodyWalker.DescendantsAndSelf(body))
        {
            var demand = node switch
            {
                AssignmentExpression assignment when Deconstructions.Pairs(assignment).Any(pair => IsOwnedLocation(pair.Target, receiver) || Sets(pair.Target, receiver) || WritesSelf(pair.Target, receiver)) => ThisTier.Borrowed,
                CompoundAssignmentExpression compound when IsOwnedLocation(compound.Target, receiver) || Sets(compound.Target, receiver) || WritesSelf(compound.Target, receiver) => ThisTier.Borrowed,
                SwapExpression or ReplaceExpression when Exchanges.Written(node).Any(written => IsOwnedLocation(written, receiver) || WritesSelf(written, receiver)) => ThisTier.Borrowed,
                LocalDeclarationStatement declaration when RefBound(declaration) is { } bound && (IsOwnedLocation(bound, receiver) || WritesSelf(bound, receiver)) => ThisTier.Borrowed,
                LocalDeclarationStatement declaration when method.DeclaredThisTier is null && DeclaredLease(declaration, receiver) is { } leased => leased,
                InvocationExpression { Method: { } callee } invocation when(invocation.Receiver is MemberAccessExpression { Receiver: var self } && SelectsSelf(self, receiver)) || IsImplicit(invocation)
                    => Max(DropsReceiver(callee) ? ThisTier.Owned : Required(callee, receiver?.Type ?? method.DeclaringType), Lent(invocation, receiver)),
                InvocationExpression { Method: { } callee } invocation when ReceiverOf(invocation) is { } path && IsOwnedPath(path, receiver)
                    && (OwnedSlots.IsOwnedValue(path.Type) || (IsValue(path.Type) && PathDemand(callee, path.Type) >= ThisTier.Borrowed))
                    => Max(FromPath(Consumes(callee) ? ThisTier.Owned : PathDemand(callee, path.Type)), Lent(invocation, receiver)),
                InvocationExpression invocation => Lent(invocation, receiver),
                CloneExpression { PendingInto: null, PendingFrom: null } clone when !IsOwnClone(method) && CloneCall(clone) is (_, var copied)
                    => LocalOwnership.SelectsThis(Through(clone.Source), receiver) ? copied
                        : !clone.IsPending && OwnershipAnalyzer.Selected(clone.Source).Any(leaf => IsOwnedPath(OwnershipAnalyzer.Unwrapped(leaf), receiver)) ? FromPath(copied) : ThisTier.None,
                NewExpression creation => Lent(creation, receiver),
                MemberAccessExpression or IndexExpression when GetterHolder(node) is { } read && IsOwnedPath(read, receiver) => ThisTier.Borrowed,
                _ => ThisTier.None,
            };

            demand = Max(demand, Max(Max(LendsLocation(node, body, receiver), ThroughView(node, views, method, receiver)), Lent(FlowGraphs.Shared.Reads.ArgumentsOf(node), receiver)));
            if(method.DeclaredThisTier is null && (HandsOff(node, receiver, locals) || StoresSelf(node, receiver, locals, referents)))
            {
                demand = ThisTier.Owned;
            }

            if(demand > needed)
            {
                needed = demand;
            }
        }

        foreach(var local in locals.Candidates.Where(local => locals.ValuesOf(local).Any(value => LocalOwnership.SelectsThis(value, receiver))))
        {
            var reached = locals.Reached(local);
            var copy = IsValue(Requirement.Unrefined(local.Type)) && !LendingConvention.Located(Requirement.Unrefined(local.Type));
            needed = Max(needed, (reached == ThisTier.Owned || (copy && reached > ThisTier.Frozen) || (reached > ThisTier.Frozen && locals.ValuesOf(local).Any(value => !Cloned(value, local)))) && !IsOwnClone(method) && locals.ValuesOf(local).All(value => ClonesSelf(value, local, receiver))
                ? Max(ThisTier.ReadonlyRef, PurityJudge.CloneOf(local.Type) is { } copied ? Required(copied, local.Type) : ThisTier.None)
                : FromPath(reached));
        }

        return method.DeclaredThisTier is null ? Max(needed, LeaseDemand(locals, body, receiver, OwnershipAnalyzer.IsOwnDrop(method))) : needed;
    }

    private static ThisTier? DeclaredLease(LocalDeclarationStatement declaration, LocalVariable? receiver)
    {
        return declaration is { Local: { IsRef: false, Ownership: OwnershipKind.Borrowed or OwnershipKind.Frozen } local, Initializer: { } value }
            && OwnershipAnalyzer.Selected(value).Select(OwnershipAnalyzer.Unwrapped).Any(leaf => IsOwnedPath(leaf, receiver) && OwnedSlots.IsOwnedValue(leaf.Type))
                ? local.Ownership == OwnershipKind.Borrowed ? ThisTier.Borrowed : ThisTier.Frozen
                : null;
    }

    private static bool HandsOff(object node, LocalVariable? receiver, LocalDemands locals)
    {
        return node switch
        {
            InvocationExpression { Method: not null } or NewExpression { Constructor: not null } => (CallArguments.Of(node, OwnedSlots.Clones) ?? []).Any(pair
                => pair.Taken is { Ownership: OwnershipKind.Owned, IsRef: false } && GivesSelf(pair.Argument, receiver, locals)),
            LocalDeclarationStatement { Local: { Ownership: OwnershipKind.Owned, IsRef: false }, Initializer: { } value } => GivesSelf(value, receiver, locals),
            _ => false,
        };
    }

    private static bool StoresSelf(object node, LocalVariable? receiver, LocalDemands locals, Func<LocalVariable, Expression?> referents)
    {
        return node is AssignmentExpression { IsCoalescing: false } assignment && Deconstructions.Pairs(assignment).Any(pair
            => OwnedTargets.Of(pair.Target, local => local.Ownership == OwnershipKind.Owned, referents, OwnedSlots.Clones) is { Kind: OwnedTarget.Binding or OwnedTarget.Field or OwnedTarget.Slot }
                && GivesSelf(pair.Value, receiver, locals));
    }

    private static bool GivesSelf(Expression value, LocalVariable? receiver, LocalDemands locals)
    {
        return OwnedSlots.IsOwnedValue(value.Type) && CopiesSelf(value, receiver, locals, new HashSet<LocalVariable>(ReferenceEqualityComparer.Instance));
    }

    private static bool CopiesSelf(Expression value, LocalVariable? receiver, LocalDemands locals, HashSet<LocalVariable> seen)
    {
        return OwnershipAnalyzer.Selected(value).Select(OwnershipAnalyzer.Unwrapped).Any(leaf => IsSelf(leaf, receiver)
            || (UncopiedStruct(leaf) is { } uncopied && CopiesSelf(uncopied, receiver, locals, seen))
            || (leaf is LocalReferenceExpression { Local: var copy } && locals.Candidates.Contains(copy) && seen.Add(copy)
                && locals.ValuesOf(copy).Any(copied => LocalOwnership.SelectsThis(copied, receiver) || CopiesSelf(copied, receiver, locals, seen))));
    }

    public static Expression? UncopiedStruct(Expression leaf)
    {
        return leaf is CloneExpression { IsPending: true, CopiesOwnedFields: true } copy && OwnedStructCopies.Of(copy.Type, OwnedSlots.Clones).Refusal is not null
            ? copy.Source
            : null;
    }

    private ThisTier PathDemand(Method callee, IMistType held)
    {
        return ChangesOrdinary(callee) ? Max(ThisTier.Borrowed, Required(callee, held)) : Required(callee, held);
    }

    private static ThisTier LendsLocation(object node, object body, LocalVariable? receiver)
    {
        return node is InvocationExpression or NewExpression && (CallArguments.Of(node, OwnedSlots.Clones) ?? [])
            .Any(pair => pair.Taken is { IsRef: true, IsReadonly: false } && Locations(SlotBorrowArguments.Location(pair.Argument), body).Any(location => IsOwnedLocation(location, receiver)))
            ? ThisTier.Borrowed
            : ThisTier.None;
    }

    private static IEnumerable<Expression> Locations(Expression argument, object body)
    {
        var location = OwnershipAnalyzer.Unwrapped(argument);
        return location is LocalReferenceExpression { Local: { IsRef: true, Parameter: null } }
            ? RefAliases.Of(location, body).Select(aliased => aliased.Root).OfType<Expression>().Select(OwnershipAnalyzer.Unwrapped)
            : [location];
    }

    private static bool Sets(Expression target, LocalVariable? receiver)
    {
        return target switch
        {
            MemberAccessExpression { Member: PropertyResult { Property: { Modifiers.IsStatic: false, Setter: not null } }, Receiver: var holder } => IsSelf(Through(holder), receiver) || SetsPath(holder, receiver),
            PropertyReferenceExpression { Property: { Modifiers.IsStatic: false, Setter: not null } } => receiver is null,
            IndexExpression { Indexer.Setter: not null, Receiver: var holder } => IsSelf(Through(holder), receiver) || SetsPath(holder, receiver),
            _ => false,
        };
    }

    private static bool WritesSelf(Expression target, LocalVariable? receiver)
    {
        var written = OwnershipAnalyzer.Unwrapped(target);
        return IsSelf(written, receiver) && IsValue(Requirement.Unrefined(written.Type));
    }

    private static bool SetsPath(Expression holder, LocalVariable? receiver)
    {
        return IsOwnedPath(holder, receiver) && (OwnedSlots.IsOwnedValue(holder.Type) || IsValue(Requirement.Unrefined(holder.Type)));
    }

    /// <summary>
    /// Whether the member is a type's own <c>Clone()</c>, where an automatic clone of <c>this</c> would call the member itself
    /// without end, so none is made there (ownership-v3 Requirement 6.1).
    /// </summary>
    public static bool IsOwnClone(object? member)
    {
        return member is Method { DeclaringType: not null } method && CloneCalls.IsClone(method);
    }

    public static bool IsSelf(Expression expression, LocalVariable? receiver)
    {
        return expression is ThisExpression || (receiver is not null && expression is LocalReferenceExpression { Local: var local } && ReferenceEquals(local, receiver));
    }

    public IReadOnlyDictionary<Field, FieldUse> FieldUses(Method method)
    {
        var receiver = ExtensionReceiver(method) ?? ValueReceiver(method);
        return Uses(method, method.Body, method.DeclaringType ?? DefinitionOf(receiver?.Type) ?? LocalFunctionOwner(method), method, receiver);
    }

    private static MemberType? LocalFunctionOwner(Method method)
    {
        return method is { DeclaringType: null, DeclaringBlock: null, Body: { } body }
            ? BodyWalker.DescendantsAndSelf(body).Select(node => node switch
            {
                ThisExpression self => DefinitionOf(self.Type),
                InvocationExpression { Method: { Modifiers.IsStatic: false, DeclaringType: { } declaring } } invocation when OnSelf(invocation, null) => declaring,
                _ => null,
            }).FirstOrDefault(owner => owner is not null)
            : null;
    }

    public IReadOnlyDictionary<Field, FieldUse> SetterUses(object member)
    {
        var (setter, declaring) = member switch
        {
            Property { Setter: { } accessor } property => (accessor, property.DeclaringType),
            Indexer { Setter: { } accessor } indexer => (accessor, indexer.DeclaringType),
            _ => (null, null),
        };

        if(setter is null)
        {
            return new Dictionary<Field, FieldUse>(ReferenceEqualityComparer.Instance);
        }

        if(setter is { Body: null, ExpressionBody: null })
        {
            return setter.IsAuto ? new Dictionary<Field, FieldUse>(ReferenceEqualityComparer.Instance)
                : OwnedFieldsOf(declaring).ToDictionary<Field, Field, FieldUse>(field => field, _ => FieldUse.Writes | FieldUse.Replaces, ReferenceEqualityComparer.Instance);
        }

        var receiver = ExtensionReceiver(member) ?? ValueReceiver(member);
        return Uses(setter, (object?)setter.Body ?? setter.ExpressionBody, declaring ?? DefinitionOf(receiver?.Type), null, receiver);
    }

    private IReadOnlyDictionary<Field, FieldUse> Uses(object key, object? body, MemberType? declaring, Method? method, LocalVariable? receiver)
    {
        if(uses.TryGetValue(key, out var known))
        {
            return known;
        }

        var found = new Dictionary<Field, FieldUse>(ReferenceEqualityComparer.Instance);

        if(body is null || !visitingUses.Add(key))
        {
            return found;
        }

        var written = new HashSet<Expression>(ReferenceEqualityComparer.Instance);
        var replaced = new HashSet<Expression>(ReferenceEqualityComparer.Instance);
        void wrote(Expression target, bool whole)
        {
            _ = written.Add(target);
            foreach(var place in Places(target, Shares(target)))
            {
                foreach(var root in RootsOf(place, receiver, Shares(target)))
                {
                    _ = written.Add(place);
                    _ = written.Add(root);
                    if(whole || ReferenceEquals(root, place) || OwnedSlots.IsOwnedValue(place.Type))
                    {
                        _ = replaced.Add(place);
                        _ = replaced.Add(root);
                    }
                }
            }
        }

        var targets = BodyWalker.DescendantsAndSelf(body).SelectMany(Written).ToList();

        foreach(var target in targets)
        {
            wrote(target, whole: false);
        }

        var lent = BodyWalker.DescendantsAndSelf(body).SelectMany(node => LentPaths(node, receiver))
            .Concat(BodyWalker.DescendantsAndSelf(body).OfType<LocalDeclarationStatement>().Select(RefBound).OfType<Expression>().Where(path => IsOwnedLocation(path, receiver)))
            .Concat(LeasedPaths(body, method is not null && OwnershipAnalyzer.IsOwnDrop(method), receiver))
            .Concat(BodyWalker.DescendantsAndSelf(body).OfType<LocalDeclarationStatement>().Where(declaration => DeclaredLease(declaration, receiver) == ThisTier.Borrowed)
                .SelectMany(declaration => OwnershipAnalyzer.Selected(declaration.Initializer!)).Select(OwnershipAnalyzer.Unwrapped).Where(path => IsOwnedPath(path, receiver)));

        foreach(var path in lent.ToList())
        {
            wrote(path, whole: true);
        }

        var updated = BodyWalker.DescendantsAndSelf(body).OfType<CompoundAssignmentExpression>().Select(compound => compound.Target)
            .Concat(BodyWalker.DescendantsAndSelf(body).SelectMany(Exchanges.Written));

        foreach(var target in updated)
        {
            wrote(target, whole: false);

            if(OwnField(target, receiver) is { } read)
            {
                Record(found, read, writes: false);
            }
        }

        foreach(var (setter, holder) in targets.Select(Setting).OfType<(object, Expression?)>())
        {
            if(holder is null || IsSelf(holder, receiver))
            {
                Merge(found, SetterUses(setter));
            }
            else if(DenotesSelf(holder, receiver))
            {
                // A cast or identity bang of this counts only where it writes, here and in the field and call walks below: the
                // spec does not decide whether a read through one meets a borrowed loan of the field, so such a read stays admitted.
                Merge(found, SetterUses(setter).Where(use => use.Value.HasFlag(FieldUse.Writes)));
            }
            else if(IsOwnedPath(holder, receiver))
            {
                wrote(holder, whole: true);
            }
        }

        foreach(var node in BodyWalker.DescendantsAndSelf(body))
        {
            if(node is Expression path && OwnField(path, receiver) is { } field)
            {
                Record(found, field, written.Contains(path), replaced.Contains(path));
            }
            else if(node is MemberAccessExpression { Receiver: var holder, Member: FieldResult { Field: { Modifiers.IsStatic: false } reached } } && written.Contains(node) && DenotesSelf(holder, receiver))
            {
                Record(found, reached, writes: true, replaced.Contains(node));
            }
            else if(node is InvocationExpression { Method: { Modifiers.IsStatic: false } callee } invocation && OnSelf(invocation, receiver) && Summarized(callee, declaring))
            {
                Merge(found, FieldUses(callee));
            }
            else if(node is InvocationExpression { Method: { Modifiers.IsStatic: false } wrapped } call && ReceiverOf(call) is { } on && DenotesSelf(on, receiver) && Summarized(wrapped, declaring))
            {
                Merge(found, FieldUses(wrapped).Where(use => use.Value.HasFlag(FieldUse.Writes)));
            }
        }

        var binds = BindsThis(body, receiver);
        if(binds || ReachesThisWhole(body, declaring, receiver))
        {
            foreach(var field in OwnedFieldsOf(declaring))
            {
                Record(found, field, writes: true, replaces: true);
            }
        }

        if(method is not null && !binds && declaring is { } owner && OwnedSlots.IsOwnedValue(owner) && Required(method) < ThisTier.Borrowed)
        {
            foreach(var field in found.Keys.ToList())
            {
                found[field] = FieldUse.Reads;
            }
        }

        _ = visitingUses.Remove(key);
        uses[key] = found;
        return found;
    }

    /// <summary>
    /// A body that lends <c>this</c> at borrowed or more, binds it to a local, or calls a member of <c>this</c> that another type
    /// declares can replace any owned field through a path this walk does not follow, so every owned field counts as written.
    /// Only a body that binds <c>this</c> keeps that count below borrowed: its tier is inferred from the local's own demands,
    /// which do not follow the local into a tuple, a second local or a <c>ref</c> alias of its fields.
    /// </summary>
    private static bool ReachesThisWhole(object body, MemberType? owner, LocalVariable? receiver)
    {
        return BodyWalker.DescendantsAndSelf(body).Any(node => node switch
        {
            InvocationExpression invocation => LendsThis(invocation, receiver)
                || (invocation.Method is { Modifiers.IsStatic: false } callee && OnSelf(invocation, receiver) && !Summarized(callee, owner)
                    && (callee.DeclaringType is not null || (callee.SourceDeclaration ?? callee).DeclaringBlock is not null)),
            NewExpression creation => LendsThis(creation, receiver),
            _ => false,
        });
    }

    private static bool BindsThis(object body, LocalVariable? receiver)
    {
        return BodyWalker.DescendantsAndSelf(body).Any(node => node switch
        {
            LocalDeclarationStatement { Initializer: { } value } => LocalOwnership.SelectsThis(value, receiver),
            AssignmentExpression assignment => Deconstructions.Pairs(assignment)
                .Any(pair => pair.Target is LocalReferenceExpression && LocalOwnership.SelectsThis(pair.Value, receiver)),
            _ => false,
        });
    }

    private static Field? OwnField(Expression path, LocalVariable? receiver)
    {
        return path switch
        {
            FieldReferenceExpression { Field: { Modifiers.IsStatic: false } field } => field,
            MemberAccessExpression { Receiver: var holder, Member: FieldResult { Field: { Modifiers.IsStatic: false } field } } when IsSelf(holder, receiver) => field,
            _ => null,
        };
    }

    private static bool OnSelf(InvocationExpression invocation, LocalVariable? receiver)
    {
        return ReceiverOf(invocation) is not { } on || IsSelf(on, receiver);
    }

    /// <summary>
    /// The calls on the receiver whose own field summary stands for the call: a member of the same type, a local function, or
    /// a member of an extension block, whose receiver is the caller's. A member another type declares is counted whole by
    /// <see cref="ReachesThisWhole"/>.
    /// </summary>
    internal static bool Summarized(Method callee, MemberType? declaring)
    {
        return ReferenceEquals(callee.DeclaringType, declaring) || (callee.SourceDeclaration ?? callee) is { DeclaringBlock: not null, Body: not null }
            || callee is { DeclaringType: null, DeclaringBlock: null, Body: not null };
    }

    private static Expression? RefBound(LocalDeclarationStatement declaration)
    {
        return declaration is { Local: { IsRef: true, IsReadonly: false }, Initializer: { } value } ? OwnershipAnalyzer.Unwrapped(value) : null;
    }

    private IEnumerable<Expression> LentPaths(object node, LocalVariable? self)
    {
        var (receiver, callee, arguments, parameters) = node switch
        {
            InvocationExpression invocation => (ReceiverOf(invocation), invocation.Method, invocation.Arguments, invocation.Parameters),
            NewExpression creation => (null, null, creation.Arguments, creation.Constructor?.ParametersList),
            _ => (null, null, [], null),
        };

        if(receiver is not null && callee is not null && IsOwnedPath(receiver, self) && (Consumes(callee) || Required(callee) >= ThisTier.Borrowed))
        {
            yield return receiver;
        }

        for(var i = 0; parameters is not null && i < arguments.Count && i < parameters.Count; i++)
        {
            if(OwnershipAnalyzer.Unwrapped(arguments[i]) is var path && IsOwnedPath(path, self)
                && (parameters[i].Modifier.Ownership is OwnershipKind.Owned or OwnershipKind.Borrowed || parameters[i].Modifier is { IsRef: true, IsReadonly: false }))
            {
                yield return path;
            }
        }
    }

    private static bool LendsThis(object call, LocalVariable? receiver)
    {
        return (CallArguments.Of(call, OwnedSlots.Clones) ?? []).Any(pair => IsSelf(OwnershipAnalyzer.Unwrapped(pair.Argument), receiver)
            && (pair.Taken.Ownership is OwnershipKind.Owned or OwnershipKind.Borrowed || pair.Taken is { IsRef: true, IsReadonly: false }));
    }

    private static IEnumerable<Field> OwnedFieldsOf(MemberType? declaring)
    {
        var visited = new HashSet<ConcreteType>(ReferenceEqualityComparer.Instance);

        for(var current = declaring as ConcreteType; current is not null && visited.Add(current); current = DefinitionOf(current.BaseType))
        {
            foreach(var field in current.FieldsList.Where(field => OwnedSlots.IsOwned(field, current)))
            {
                yield return field;
            }
        }
    }

    private static ConcreteType? DefinitionOf(IMistType? type)
    {
        return (type is ConstructedType constructed ? constructed.Definition : type) as ConcreteType;
    }

    private static void Record(Dictionary<Field, FieldUse> found, Field field, bool writes, bool replaces = false)
    {
        var use = replaces ? FieldUse.Writes | FieldUse.Replaces : writes ? FieldUse.Writes : FieldUse.Reads;
        found[field] = found.TryGetValue(field, out var known) ? known | use : use;
    }

    private static ThisTier Lent(object call, LocalVariable? receiver = null)
    {
        return Lent(CallArguments.WithContext(call, OwnedSlots.Clones), receiver);
    }

    private static ThisTier Lent(IReadOnlyList<CallArgument> pairs, LocalVariable? receiver)
    {
        var lent = ThisTier.None;

        foreach(var (argument, parameter, taken) in pairs)
        {
            var demand = taken is { Ownership: OwnershipKind.Owned, IsRef: false } ? ThisTier.Owned : LendTier(parameter);

            if(IsSelf(argument, receiver) && (!IsValue(argument.Type) || OwnedSlots.IsOwnedValue(argument.Type)))
            {
                lent = Max(lent, LendTier(parameter));
            }
            else if(OwnershipAnalyzer.Unwrapped(argument) is var path && IsOwnedPath(path, receiver) && OwnedSlots.IsOwnedValue(path.Type))
            {
                lent = Max(lent, FromPath(demand));
            }
        }

        return lent;
    }

    private static ThisTier FromPath(ThisTier demand)
    {
        return demand < ThisTier.Borrowed ? demand : ThisTier.Borrowed;
    }

    public static bool DropsReceiver(Method callee)
    {
        return callee is { Name: "Drop", ParametersList.Count: 0, Modifiers.IsStatic: false }
            && (callee.DeclaringType ?? callee.DeclaringBlock?.ResolvedReceiverType) is { } type
            && OwnershipAnalyzer.Substructural(type) is SubstructuralDiscipline.Linear or SubstructuralDiscipline.Affine;
    }

    private static bool Consumes(Method callee)
    {
        return callee.DeclaredThisTier == ThisTier.Owned || callee is { Name: "Drop", ParametersList.Count: 0 };
    }

    private static bool IsImplicit(InvocationExpression invocation)
    {
        return invocation is { Receiver: MethodReferenceExpression, Method: { Modifiers.IsStatic: false } method } && (method.DeclaringType is not null || method.DeclaringBlock is not null);
    }

    private static bool IsOwnedPath(Expression expression, LocalVariable? self = null)
    {
        return IsOwnedPath(expression, self, Shares(expression));
    }

    private static bool IsOwnedLocation(Expression location, LocalVariable? self)
    {
        return IsOwnedPath(location, self, shared: false);
    }

    private static bool IsOwnedPath(Expression expression, LocalVariable? self, bool shared)
    {
        return expression switch
        {
            FieldReferenceExpression { Field: var field } => OwnedSlots.IsOwned(field, field.DeclaringType),
            MemberAccessExpression { Receiver: var receiver, Member: FieldResult { Field: var field } }
                => (OwnedSlots.IsOwned(field, receiver.Type) && IsSelf(shared ? OwnershipAnalyzer.Unwrapped(Through(receiver)) : Through(receiver), self))
                || ((OwnedSlots.IsOwned(field, receiver.Type) || IsValueHolder(receiver.Type)) && IsOwnedPath(receiver, self, shared || Shares(receiver))),
            ResultIdentityExpression identity => IsOwnedPath(identity.Operand, self, shared),
            _ when IsSelection(expression, shared) => OwnershipAnalyzer.Selected(expression).Any(leaf => IsOwnedPath(leaf, self, shared)),
            _ when(shared ? OwnershipAnalyzer.Unwrapped(expression) : Through(expression)) is var operand && !ReferenceEquals(operand, expression) => IsOwnedPath(operand, self, shared),
            _ => false,
        };
    }

    public static ThisTier LendTier(Parameter parameter)
    {
        return parameter.Modifier switch
        {
            { Ownership: OwnershipKind.Borrowed } => ThisTier.Borrowed,
            { Ownership: OwnershipKind.Frozen } => ThisTier.Frozen,
            _ => ThisTier.None,
        };
    }

    private static ThisTier Max(ThisTier left, ThisTier right)
    {
        return left > right ? left : right;
    }

    public ThisTier Provided(Expression? receiver, object? enclosing, object? root = null)
    {
        return receiver switch
        {
            null => ThisTier.Owned,
            ThisExpression => Source(enclosing, root, this),
            LocalReferenceExpression local => Declared(local.Local),
            FieldReferenceExpression field when !OwnedSlots.IsOwned(field.Field, field.Field.DeclaringType) => ThisTier.None,
            FieldReferenceExpression field when OwnedSlots.IsOwnedValue(field.Type) && !(enclosing is Method method && OwnershipAnalyzer.IsOwnDrop(method)) => Source(enclosing, root, this),
            FieldReferenceExpression => ThisTier.Owned,
            _ => ThisTier.Owned,
        };
    }

    public static ThisTier Source(object? member, object? root, ThisTiers tiers)
    {
        return member switch
        {
            Constructor or Field => ThisTier.Borrowed,
            Method { DeclaredThisTier: ThisTier.Owned } => ThisTier.Owned,
            Method method when OwnershipAnalyzer.IsOwnDrop(method) => ThisTier.Borrowed,
            Method method => Max(ThisTier.ReadonlyRef, tiers.Required(method)),
            Property property when root is not null => Accessor(PurityInference.AccessorOf(property.Getter, property.Setter, root), property.Getter),
            Indexer indexer when root is not null => Accessor(PurityInference.AccessorOf(indexer.Getter, indexer.Setter, root), indexer.Getter),
            _ => ThisTier.Owned,
        };
    }

    private static ThisTier Accessor(PropertyAccessor? accessor, PropertyAccessor? getter)
    {
        return accessor is null ? ThisTier.Owned : ReferenceEquals(accessor, getter) ? ThisTier.ReadonlyRef : ThisTier.Borrowed;
    }

    public static ThisTier Declared(LocalVariable local)
    {
        return local.Ownership switch
        {
            OwnershipKind.Owned => ThisTier.Owned,
            OwnershipKind.Borrowed => ThisTier.Borrowed,
            OwnershipKind.Frozen => ThisTier.Frozen,
            _ when local is { IsRef: true, Parameter.Modifier.IsReadonly: true } or { IsRef: true, IsReadonly: true } => ThisTier.ReadonlyRef,
            _ => ThisTier.None,
        };
    }

    public static string? OwnedSlot(Expression target)
    {
        return target switch
        {
            FieldReferenceExpression { Field: var field } when OwnedSlots.IsOwned(target) => $"owned field '{field.Name}'",
            MemberAccessExpression { Member: FieldResult { Field: var field } } when OwnedSlots.IsOwned(target) => $"owned field '{field.Name}'",
            _ => null,
        };
    }

    public static Expression? ReceiverOf(InvocationExpression invocation)
    {
        return invocation.Receiver switch
        {
            MemberAccessExpression access => access.Receiver,
            FunctionReferenceExpression function => function.Receiver,
            MethodGroupExpression group => group.Receiver,
            _ => null,
        };
    }

    public static bool IsValue(IMistType type)
    {
        return type is StructType or ConstructedType { Definition: StructType };
    }
}

[Flags]
internal enum FieldUse
{
    Reads = 1,
    Writes = 2,
    Replaces = 4,
}