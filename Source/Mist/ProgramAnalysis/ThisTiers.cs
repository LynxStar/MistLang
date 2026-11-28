using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel;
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
    private readonly Dictionary<Method, ThisTier> inferred = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<Method> visiting = new(ReferenceEqualityComparer.Instance);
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

    public ThisTier Required(Method method)
    {
        return method.DeclaredThisTier ?? (CloneCalls.IsSlot(method) ? ThroughSlot() : Inferred(method));
    }

    /// <summary>
    /// A <c>Clone()</c> through the <c>IClonable</c> slot runs whichever filler the type argument brings, so it needs the
    /// most <c>this</c> access any filler in the program needs.
    /// </summary>
    private ThisTier ThroughSlot()
    {
        return OwnedSlots.Clones.ClonableFillers.Where(filler => filler.DeclaredThisTier != ThisTier.Owned && !visiting.Contains(filler)).Select(Required).DefaultIfEmpty(ThisTier.None).Max();
    }

    public ThisTier Inferred(Method method)
    {
        method = method.ClosedBlock is not null ? method.SourceDeclaration ?? method : method;
        if(inferred.TryGetValue(method, out var known))
        {
            return known;
        }

        if(method.Body is null || !visiting.Add(method))
        {
            return ThisTier.None;
        }

        var needed = Needed(method, ValueReceiver(method) ?? ExtensionReceiver(method));
        _ = visiting.Remove(method);
        inferred[method] = needed;
        return needed;
    }

    /// <summary>
    /// What a local function needs of <c>this</c> apart from handing it to an owned destination, which inside a constructor
    /// is refused at the hand-off itself (MIST0264), so a call of it is judged against the rest of its body.
    /// </summary>
    public ThisTier Unhanded(Method function)
    {
        if(function.Body is null || !visiting.Add(function))
        {
            return ThisTier.None;
        }

        var needed = Needed(function, ValueReceiver(function) ?? ExtensionReceiver(function), handOffs: false);
        _ = visiting.Remove(function);
        return needed;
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

    private ThisTier Needed(Method method, LocalVariable? receiver, bool handOffs = true)
    {
        var body = method.Body!;
        var needed = ThisTier.None;
        var views = new LeaseViews(BodyWalker.DescendantsAndSelf(body));
        var locals = LocalDemands.Of(body, this);

        foreach(var node in BodyWalker.DescendantsAndSelf(body))
        {
            var demand = node switch
            {
                AssignmentExpression assignment when Deconstructions.Pairs(assignment).Any(pair => IsOwnedPath(pair.Target, receiver) || Sets(pair.Target, receiver)) => ThisTier.Borrowed,
                CompoundAssignmentExpression compound when IsOwnedPath(compound.Target, receiver) || Sets(compound.Target, receiver) => ThisTier.Borrowed,
                SwapExpression or ReplaceExpression when Exchanges.Written(node).Any(written => IsOwnedPath(written, receiver)) => ThisTier.Borrowed,
                LocalDeclarationStatement declaration when RefBound(declaration) is { } bound && IsOwnedPath(bound, receiver) => ThisTier.Borrowed,
                LocalDeclarationStatement declaration when method.DeclaredThisTier is null && DeclaredLease(declaration, receiver) is { } leased => leased,
                InvocationExpression { Method: { } callee } invocation when(invocation.Receiver is MemberAccessExpression { Receiver: var self } && IsSelf(self, receiver)) || IsImplicit(invocation)
                    => Max(DropsReceiver(callee) ? ThisTier.Owned : Required(callee), Lent(invocation, receiver)),
                InvocationExpression { Method: { } callee } invocation when ReceiverOf(invocation) is { } path && IsOwnedPath(path, receiver)
                    && (OwnedSlots.IsOwnedValue(path.Type) || (IsValue(path.Type) && PathDemand(callee) >= ThisTier.Borrowed))
                    => Max(FromPath(Consumes(callee) ? ThisTier.Owned : PathDemand(callee)), Lent(invocation, receiver)),
                InvocationExpression invocation => Lent(invocation, receiver),
                CloneExpression { CopiesOwnedFields: false, PendingInto: null, PendingFrom: null } clone when !IsOwnClone(method) && PurityJudge.CloneOf(clone.Source.Type) is { } copied
                    => LocalOwnership.SelectsThis(clone.Source, receiver) ? Required(copied)
                        : !clone.IsPending && OwnershipAnalyzer.Selected(clone.Source).Any(leaf => IsOwnedPath(OwnershipAnalyzer.Unwrapped(leaf), receiver)) ? FromPath(Required(copied)) : ThisTier.None,
                NewExpression creation => Lent(creation, receiver),
                MemberAccessExpression or IndexExpression when GetterHolder(node) is { } read && IsOwnedPath(read, receiver) => ThisTier.Borrowed,
                _ => ThisTier.None,
            };

            demand = Max(demand, Max(LendsLocation(node, body, receiver), ThroughView(node, views, method, receiver)));
            if(handOffs && method.DeclaredThisTier is null && HandsOff(node, receiver, locals))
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
            needed = Max(needed, reached == ThisTier.Owned && !IsOwnClone(method) && locals.ValuesOf(local).All(value => Cloned(value, local))
                ? Max(ThisTier.ReadonlyRef, PurityJudge.CloneOf(local.Type) is { } copied ? Required(copied) : ThisTier.None)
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

    private static bool GivesSelf(Expression value, LocalVariable? receiver, LocalDemands locals)
    {
        return OwnedSlots.IsOwnedValue(value.Type) && CopiesSelf(value, receiver, locals, new HashSet<LocalVariable>(ReferenceEqualityComparer.Instance));
    }

    private static bool CopiesSelf(Expression value, LocalVariable? receiver, LocalDemands locals, HashSet<LocalVariable> seen)
    {
        return OwnershipAnalyzer.Selected(value).Select(OwnershipAnalyzer.Unwrapped).Any(leaf => IsSelf(leaf, receiver)
            || (leaf is LocalReferenceExpression { Local: var copy } && locals.Candidates.Contains(copy) && seen.Add(copy)
                && locals.ValuesOf(copy).Any(copied => LocalOwnership.SelectsThis(copied, receiver) || CopiesSelf(copied, receiver, locals, seen))));
    }

    private ThisTier PathDemand(Method callee)
    {
        return ChangesOrdinary(callee) ? Max(ThisTier.Borrowed, Required(callee)) : Required(callee);
    }

    private static ThisTier LendsLocation(object node, object body, LocalVariable? receiver)
    {
        return node is InvocationExpression or NewExpression && (CallArguments.Of(node, OwnedSlots.Clones) ?? [])
            .Any(pair => pair.Taken is { IsRef: true, IsReadonly: false } && Locations(SlotBorrowArguments.Location(pair.Argument), body).Any(location => IsOwnedPath(location, receiver)))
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
            MemberAccessExpression { Member: PropertyResult { Property: { Modifiers.IsStatic: false, Setter: not null } }, Receiver: var holder } => IsSelf(holder, receiver) || SetsPath(holder, receiver),
            PropertyReferenceExpression { Property: { Modifiers.IsStatic: false, Setter: not null } } => receiver is null,
            IndexExpression { Indexer.Setter: not null, Receiver: var holder } => IsSelf(holder, receiver) || SetsPath(holder, receiver),
            _ => false,
        };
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
        return Uses(method, method.Body, method.DeclaringType, method);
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
                : OwnedFieldsOf(declaring).ToDictionary<Field, Field, FieldUse>(field => field, _ => FieldUse.Writes, ReferenceEqualityComparer.Instance);
        }

        return Uses(setter, (object?)setter.Body ?? setter.ExpressionBody, declaring, null);
    }

    private IReadOnlyDictionary<Field, FieldUse> Uses(object key, object? body, MemberType? declaring, Method? method)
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
        var targets = BodyWalker.DescendantsAndSelf(body).SelectMany(Written).ToList();

        foreach(var target in targets)
        {
            _ = written.Add(target);
            _ = written.Add(RootOf(target));
        }

        written.UnionWith(BodyWalker.DescendantsAndSelf(body).SelectMany(LentPaths).Select(RootOf));
        written.UnionWith(BodyWalker.DescendantsAndSelf(body).OfType<LocalDeclarationStatement>().Select(RefBound).OfType<Expression>().Where(path => IsOwnedPath(path)).Select(RootOf));
        written.UnionWith(LeasedPaths(body, method is not null && OwnershipAnalyzer.IsOwnDrop(method)).Select(RootOf));
        written.UnionWith(BodyWalker.DescendantsAndSelf(body).OfType<LocalDeclarationStatement>().Where(declaration => DeclaredLease(declaration, null) == ThisTier.Borrowed)
            .SelectMany(declaration => OwnershipAnalyzer.Selected(declaration.Initializer!)).Select(OwnershipAnalyzer.Unwrapped).Where(path => IsOwnedPath(path)).Select(RootOf));

        var updated = BodyWalker.DescendantsAndSelf(body).OfType<CompoundAssignmentExpression>().Select(compound => compound.Target)
            .Concat(BodyWalker.DescendantsAndSelf(body).SelectMany(Exchanges.Written));

        foreach(var target in updated)
        {
            _ = written.Add(target);
            _ = written.Add(RootOf(target));

            if(target switch
            {
                FieldReferenceExpression { Field: { Modifiers.IsStatic: false } field } => field,
                MemberAccessExpression { Receiver: ThisExpression, Member: FieldResult { Field: { Modifiers.IsStatic: false } field } } => field,
                _ => null,
            } is { } read)
            {
                Record(found, read, writes: false);
            }
        }

        foreach(var (setter, holder) in targets.Select(Setting).OfType<(object, Expression?)>())
        {
            if(holder is null or ThisExpression)
            {
                Merge(found, SetterUses(setter));
            }
            else if(IsOwnedPath(holder))
            {
                _ = written.Add(RootOf(holder));
            }
        }

        foreach(var node in BodyWalker.DescendantsAndSelf(body))
        {
            switch(node)
            {
                case FieldReferenceExpression { Field: { Modifiers.IsStatic: false } field } reference:
                    Record(found, field, written.Contains(reference));
                    break;

                case MemberAccessExpression { Receiver: ThisExpression, Member: FieldResult { Field: { Modifiers.IsStatic: false } field } } access:
                    Record(found, field, written.Contains(access));
                    break;

                case InvocationExpression { Method: { Modifiers.IsStatic: false } callee } invocation
                    when ReceiverOf(invocation) is null or ThisExpression && ReferenceEquals(callee.DeclaringType, declaring):
                    Merge(found, FieldUses(callee));
                    break;
            }
        }

        var binds = BindsThis(body);
        if(binds || ReachesThisWhole(body, declaring))
        {
            foreach(var field in OwnedFieldsOf(declaring))
            {
                Record(found, field, writes: true);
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

    private static void Merge(Dictionary<Field, FieldUse> found, IReadOnlyDictionary<Field, FieldUse> reached)
    {
        foreach(var (field, use) in reached)
        {
            found[field] = found.TryGetValue(field, out var known) ? known | use : use;
        }
    }

    private static (object Setter, Expression? Holder)? Setting(Expression target)
    {
        return target switch
        {
            MemberAccessExpression { Member: PropertyResult { Property: { Modifiers.IsStatic: false, Setter: not null } property }, Receiver: var holder } => (property, holder),
            PropertyReferenceExpression { Property: { Modifiers.IsStatic: false, Setter: not null } property } => (property, null),
            IndexExpression { Indexer: { Setter: not null } indexer, Receiver: var holder } => (indexer, holder),
            _ => null,
        };
    }

    /// <summary>
    /// A body that lends <c>this</c> at borrowed or more, binds it to a local, or calls a member of <c>this</c> that another type
    /// declares can replace any owned field through a path this walk does not follow, so every owned field counts as written.
    /// Only a body that binds <c>this</c> keeps that count below borrowed: its tier is inferred from the local's own demands,
    /// which do not follow the local into a tuple, a second local or a <c>ref</c> alias of its fields.
    /// </summary>
    private static bool ReachesThisWhole(object body, MemberType? owner)
    {
        return BodyWalker.DescendantsAndSelf(body).Any(node => node switch
        {
            InvocationExpression invocation => LendsThis(invocation)
                || (invocation.Method is { Modifiers.IsStatic: false, DeclaringType: { } declaring } && ReceiverOf(invocation) is null or ThisExpression
                    && !ReferenceEquals(declaring, owner)),
            NewExpression creation => LendsThis(creation),
            _ => false,
        });
    }

    private static bool BindsThis(object body)
    {
        return BodyWalker.DescendantsAndSelf(body).Any(node => node switch
        {
            LocalDeclarationStatement { Initializer: { } value } => LocalOwnership.SelectsThis(value),
            AssignmentExpression assignment => Deconstructions.Pairs(assignment)
                .Any(pair => pair.Target is LocalReferenceExpression && LocalOwnership.SelectsThis(pair.Value)),
            _ => false,
        });
    }

    private static Expression? RefBound(LocalDeclarationStatement declaration)
    {
        return declaration is { Local: { IsRef: true, IsReadonly: false }, Initializer: { } value } ? OwnershipAnalyzer.Unwrapped(value) : null;
    }

    private IEnumerable<Expression> LentPaths(object node)
    {
        var (receiver, callee, arguments, parameters) = node switch
        {
            InvocationExpression invocation => (ReceiverOf(invocation), invocation.Method, invocation.Arguments, invocation.Parameters),
            NewExpression creation => (null, null, creation.Arguments, creation.Constructor?.ParametersList),
            _ => (null, null, [], null),
        };

        if(receiver is not null && callee is not null && IsOwnedPath(receiver) && (Consumes(callee) || Required(callee) >= ThisTier.Borrowed))
        {
            yield return receiver;
        }

        for(var i = 0; parameters is not null && i < arguments.Count && i < parameters.Count; i++)
        {
            if(OwnershipAnalyzer.Unwrapped(arguments[i]) is var path && IsOwnedPath(path)
                && (parameters[i].Modifier.Ownership is OwnershipKind.Owned or OwnershipKind.Borrowed || parameters[i].Modifier is { IsRef: true, IsReadonly: false }))
            {
                yield return path;
            }
        }
    }

    private static Expression RootOf(Expression path)
    {
        return path is MemberAccessExpression { Receiver: var receiver } && receiver is not ThisExpression ? RootOf(receiver) : path;
    }

    private static bool LendsThis(object call)
    {
        return (CallArguments.Of(call, OwnedSlots.Clones) ?? []).Any(pair => OwnershipAnalyzer.Unwrapped(pair.Argument) is ThisExpression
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

    private static void Record(Dictionary<Field, FieldUse> found, Field field, bool writes)
    {
        var use = writes ? FieldUse.Writes : FieldUse.Reads;
        found[field] = found.TryGetValue(field, out var known) ? known | use : use;
    }

    private static ThisTier Lent(object call, LocalVariable? receiver = null)
    {
        var lent = ThisTier.None;

        foreach(var (argument, parameter, taken) in CallArguments.Of(call, OwnedSlots.Clones) ?? [])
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
        return expression switch
        {
            FieldReferenceExpression { Field: var field } => OwnedSlots.IsOwned(field, field.DeclaringType),
            MemberAccessExpression { Receiver: var receiver, Member: FieldResult { Field: var field } }
                => (OwnedSlots.IsOwned(field, receiver.Type) && IsSelf(receiver, self)) || ((OwnedSlots.IsOwned(field, receiver.Type) || IsValueHolder(receiver.Type)) && IsOwnedPath(receiver, self)),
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
        if(DeclarationTiers.RefusesParameter(local, OwnedSlots.Clones))
        {
            return ThisTier.Owned;
        }

        return DeclarationTiers.Honoured(local, OwnedSlots.Clones) switch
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
}