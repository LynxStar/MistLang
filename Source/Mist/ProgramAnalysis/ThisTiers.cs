using Mist.ProgramAnalysis.Rules;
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
internal sealed class ThisTiers
{
    private readonly Dictionary<Method, ThisTier> inferred = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<Method> visiting = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<Method, IReadOnlyDictionary<Field, FieldUse>> uses = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<Method> visitingUses = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<Method> byLocation = new(ReferenceEqualityComparer.Instance);

    public static string Display(ThisTier tier)
    {
        return tier switch
        {
            ThisTier.None => "unrestricted",
            ThisTier.ReadonlyRef => "readonly ref",
            ThisTier.Frozen => "frozen",
            ThisTier.Borrowed => "borrowed",
            _ => "owned",
        };
    }

    public ThisTier Required(Method method)
    {
        return method.DeclaredThisTier ?? Inferred(method);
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

        var receiver = ExtensionReceiver(method);
        var needed = Needed(method.Body, receiver);
        if(receiver is not null && IsValue(receiver.Type) && (method.DeclaredThisTier ?? needed) == ThisTier.Borrowed)
        {
            _ = byLocation.Add(method);
            needed = Needed(method.Body, null);
        }

        _ = visiting.Remove(method);
        inferred[method] = needed;
        return needed;
    }

    /// <summary>
    /// In a member of an extension block over an owned value type the block's receiver stands where <c>this</c> stands
    /// in a member of the type, at the member's own tier, except an owned struct's receiver at borrowed: that one would
    /// need passing by location, which the backend does not do for a receiver, so that receiver is read as an untiered source.
    /// </summary>
    public LocalVariable? Receiver(object? member, object? root = null)
    {
        switch(member)
        {
            case Method method when ExtensionReceiver(method) is { } receiver:
                var declaration = method.ClosedBlock is not null ? method.SourceDeclaration ?? method : method;
                _ = Inferred(declaration);
                return byLocation.Contains(declaration) || (IsValue(receiver.Type) && declaration.DeclaredThisTier == ThisTier.Borrowed) ? null : receiver;
            case Property property when ExtensionReceiver(property) is { } receiver:
                return IsValue(receiver.Type) && Source(property, root, this) == ThisTier.Borrowed ? null : receiver;
            default:
                return null;
        }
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

    private ThisTier Needed(Block body, LocalVariable? receiver)
    {
        var needed = ThisTier.None;

        foreach(var node in BodyWalker.DescendantsAndSelf(body))
        {
            var demand = node switch
            {
                AssignmentExpression assignment when Deconstructions.Pairs(assignment).Any(pair => IsOwnedPath(pair.Target, receiver) || Sets(pair.Target, receiver)) => ThisTier.Borrowed,
                CompoundAssignmentExpression compound when IsOwnedPath(compound.Target, receiver) || Sets(compound.Target, receiver) => ThisTier.Borrowed,
                SwapExpression or ReplaceExpression when Exchanges.Written(node).Any(written => IsOwnedPath(written, receiver)) => ThisTier.Borrowed,
                LocalDeclarationStatement declaration when RefBound(declaration) is { } bound && IsOwnedPath(bound, receiver) => ThisTier.Borrowed,
                InvocationExpression { Method: { } callee } invocation when(invocation.Receiver is MemberAccessExpression { Receiver: var self } && IsSelf(self, receiver)) || IsImplicit(invocation)
                    => Max(Required(callee), Lent(invocation, receiver)),
                InvocationExpression { Method: { } callee } invocation when ReceiverOf(invocation) is { } path && IsOwnedPath(path, receiver) && OwnedSlots.IsOwnedValue(path.Type)
                    => Max(FromPath(Consumes(callee) ? ThisTier.Owned : Required(callee)), Lent(invocation, receiver)),
                InvocationExpression invocation => Lent(invocation, receiver),
                NewExpression creation => Lent(creation, receiver),
                _ => ThisTier.None,
            };

            demand = Max(demand, LendsLocation(node, receiver));

            if(demand > needed)
            {
                needed = demand;
            }
        }

        var locals = LocalDemands.Of(body, this);
        foreach(var local in ReachingThis(locals, receiver))
        {
            needed = Max(needed, FromPath(locals.Required(local)));
        }

        return needed;
    }

    /// <summary>
    /// The candidates whose value is <c>this</c>, directly or through another such candidate, a tuple element of one
    /// included: each stands for the receiver, so a <c>ref</c> local bound to a field of any of them is that field of
    /// <c>this</c>, and what each is asked for is asked of the member.
    /// </summary>
    private static HashSet<LocalVariable> ReachingThis(LocalDemands locals, LocalVariable? receiver)
    {
        var reached = new HashSet<LocalVariable>(
            locals.Candidates.Where(local => locals.ValuesOf(local).Any(value => LocalOwnership.SelectsThis(value, receiver))), ReferenceEqualityComparer.Instance);

        for(var grew = true; grew;)
        {
            grew = false;

            foreach(var local in locals.Candidates.Where(local => !reached.Contains(local)).ToList())
            {
                if(locals.ValuesOf(local).SelectMany(OwnershipAnalyzer.Selected).Any(leaf => leaf is LocalReferenceExpression { Local: var source } && reached.Contains(source)))
                {
                    grew |= reached.Add(local);
                }
            }
        }

        return reached;
    }

    private static ThisTier LendsLocation(object node, LocalVariable? receiver)
    {
        return node is InvocationExpression or NewExpression && (CallArguments.Of(node, OwnedSlots.Clones) ?? [])
            .Any(pair => pair.Taken is { IsRef: true, IsReadonly: false } && IsOwnedPath(OwnershipAnalyzer.Unwrapped(SlotBorrowArguments.Location(pair.Argument)), receiver))
            ? ThisTier.Borrowed
            : ThisTier.None;
    }

    private static bool Sets(Expression target, LocalVariable? receiver)
    {
        return target switch
        {
            MemberAccessExpression { Member: PropertyResult { Property: { Modifiers.IsStatic: false, Setter: not null } }, Receiver: var holder }
                => IsSelf(holder, receiver) || (IsOwnedPath(holder, receiver) && OwnedSlots.IsOwnedValue(holder.Type)),
            PropertyReferenceExpression { Property: { Modifiers.IsStatic: false, Setter: not null } } => receiver is null,
            IndexExpression { Indexer.Setter: not null, Receiver: var holder } => IsSelf(holder, receiver) || (IsOwnedPath(holder, receiver) && OwnedSlots.IsOwnedValue(holder.Type)),
            _ => false,
        };
    }

    public static bool IsSelf(Expression expression, LocalVariable? receiver)
    {
        return expression is ThisExpression || (receiver is not null && expression is LocalReferenceExpression { Local: var local } && ReferenceEquals(local, receiver));
    }

    public IReadOnlyDictionary<Field, FieldUse> FieldUses(Method method)
    {
        if(uses.TryGetValue(method, out var known))
        {
            return known;
        }

        var found = new Dictionary<Field, FieldUse>(ReferenceEqualityComparer.Instance);

        if(method.Body is null || !visitingUses.Add(method))
        {
            return found;
        }

        var written = new HashSet<Expression>(ReferenceEqualityComparer.Instance);

        foreach(var assignment in BodyWalker.DescendantsAndSelf(method.Body).OfType<AssignmentExpression>())
        {
            foreach(var (target, _) in Deconstructions.Pairs(assignment))
            {
                _ = written.Add(target);
            }
        }

        written.UnionWith(BodyWalker.DescendantsAndSelf(method.Body).SelectMany(LentPaths).Select(RootOf));
        written.UnionWith(BodyWalker.DescendantsAndSelf(method.Body).OfType<LocalDeclarationStatement>().Select(RefBound).OfType<Expression>().Where(path => IsOwnedPath(path)).Select(RootOf));

        var updated = BodyWalker.DescendantsAndSelf(method.Body).OfType<CompoundAssignmentExpression>().Select(compound => compound.Target)
            .Concat(BodyWalker.DescendantsAndSelf(method.Body).SelectMany(Exchanges.Written));

        foreach(var target in updated)
        {
            _ = written.Add(target);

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

        foreach(var node in BodyWalker.DescendantsAndSelf(method.Body))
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
                    when ReceiverOf(invocation) is null or ThisExpression && ReferenceEquals(callee.DeclaringType, method.DeclaringType):
                    foreach(var (field, use) in FieldUses(callee))
                    {
                        found[field] = found.TryGetValue(field, out var reached) ? reached | use : use;
                    }

                    break;
            }
        }

        var binds = BindsThis(method);
        if(binds || ReachesThisWhole(method))
        {
            foreach(var field in OwnedFieldsOf(method.DeclaringType))
            {
                Record(found, field, writes: true);
            }
        }

        if(!binds && method.DeclaringType is { } declaring && OwnedSlots.IsOwnedValue(declaring) && Required(method) < ThisTier.Borrowed)
        {
            foreach(var field in found.Keys.ToList())
            {
                found[field] = FieldUse.Reads;
            }
        }

        _ = visitingUses.Remove(method);
        uses[method] = found;
        return found;
    }

    /// <summary>
    /// A body that lends <c>this</c> at borrowed or more, binds it to a local, or calls a member of <c>this</c> that another type
    /// declares can replace any owned field through a path this walk does not follow, so every owned field counts as written.
    /// Only a body that binds <c>this</c> keeps that count below borrowed: its tier is inferred from the local's own demands,
    /// which do not follow the local into a tuple, a second local or a <c>ref</c> alias of its fields.
    /// </summary>
    private static bool ReachesThisWhole(Method method)
    {
        return BodyWalker.DescendantsAndSelf(method.Body!).Any(node => node switch
        {
            InvocationExpression invocation => LendsThis(invocation)
                || (invocation.Method is { Modifiers.IsStatic: false, DeclaringType: { } declaring } && ReceiverOf(invocation) is null or ThisExpression
                    && !ReferenceEquals(declaring, method.DeclaringType)),
            NewExpression creation => LendsThis(creation),
            _ => false,
        });
    }

    private static bool BindsThis(Method method)
    {
        return BodyWalker.DescendantsAndSelf(method.Body!).Any(node => node switch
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
                => OwnedSlots.IsOwned(field, receiver.Type) && (IsSelf(receiver, self) || IsOwnedPath(receiver, self)),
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

    /// <summary>
    /// What <c>this</c> provides inside a body (ownership-v3 Requirement 13 with owned-fields Requirement 17): the member's
    /// own tier, at least readonly ref; borrowed while the object is being built or set, or in its own <c>Drop()</c>, where
    /// only its owned paths are owned (Requirement 9.2); readonly ref in a getter. A body whose member is unknown keeps owned.
    /// </summary>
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