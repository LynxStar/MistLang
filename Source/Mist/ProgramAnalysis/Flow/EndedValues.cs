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

namespace Mist.ProgramAnalysis.Flow;

internal enum EndGuard
{
    Null,
    None,
}

internal sealed record EndedSite(object At, Expression Ended, IMistType Type, EndGuard Guard);

internal enum ConstructorStore
{
    First,
    Overwrite,
    Unknown,
}

/// <summary>
/// The values an operator or an assignment ends where no binding holds them (ownership-v3 Requirements 8.5, 8.6 and 19.1):
/// an unused replace result, ended at the end of its own statement (a for-loop iterator's in place), and the old value an
/// assignment, a take or an initializer entry overwrites in a location that is no home of the lifetime plan (a field, an
/// element, the location a <c>borrowed ref</c> parameter lends), ended once the store is made. A home is the plan's to
/// end, under its flag; a field is null before its first store, which the <see cref="EndGuard.Null"/> guard covers, but a
/// struct or type-parameter field its own constructor has not yet assigned holds a default the store must not end, so
/// such a store ends the old value only where the constructor's flow has stored the field on every path to it. A tested
/// scrutinee is held by <see cref="LentValues.TestedTemporary"/>.
/// </summary>
internal static class EndedValues
{
    public static bool EndsAtScopeExit(IMistType type)
    {
        if(TaskResult.Awaits(type))
        {
            return false;
        }

        if(UnionMembers.Of(type) is { } members)
        {
            return members.Any(IsDroppableParameter) || UnionMembers.Strictest(members
                .Where(member => !TaskResult.IsTask(member) && PurityJudge.Drops(member, awaitable: false).Any())
                .Select(ResultTransfers.Discipline)) is SubstructuralDiscipline.Linear or SubstructuralDiscipline.Relevant;
        }

        return IsDroppableParameter(type)
            || (ResultTransfers.Discipline(type) is SubstructuralDiscipline.Linear or SubstructuralDiscipline.Relevant
                && PurityJudge.Drops(type, awaitable: false).Any());
    }

    public static bool EndsOnAssignment(IMistType type)
    {
        return LocalLifetimes.IsTracked(type) || EndsAtScopeExit(type);
    }

    public static bool Ends(IMistType type)
    {
        return EndsAtScopeExit(type) || TaskResult.Awaits(type);
    }

    public static bool Unowned(ReplaceExpression replace, IReadOnlyDictionary<object, object> parents)
    {
        return Position(replace, parents) is not null;
    }

    public static bool EndsInPlace(ReplaceExpression replace, IReadOnlyDictionary<object, object> parents)
    {
        return Position(replace, parents) is ForStatement;
    }

    private static object? Position(ReplaceExpression replace, IReadOnlyDictionary<object, object> parents)
    {
        if(replace.IsTake || !Ends(replace.Type))
        {
            return null;
        }

        object current = replace;

        while(parents.TryGetValue(current, out var parent))
        {
            switch(parent)
            {
                case ImplicitConversionExpression { Operator: null } or CastExpression { Operator: null } or AsExpression
                    or CoalesceExpression or SwitchArm:
                    current = parent;
                    continue;

                case SwitchExpression choice when !ReferenceEquals(choice.Scrutinee, current):
                    current = parent;
                    continue;

                case ExpressionStatement:
                    return parent;

                case ForStatement loop:
                    return ReferenceEquals(loop.Iterator, current) ? loop : null;

                case MemberAccessExpression access when ReferenceEquals(access.Receiver, current):
                    return parents.TryGetValue(access, out var called) && called is InvocationExpression invocation
                        && ReferenceEquals(invocation.Receiver, access) && Consumes(invocation) ? null : access;

                case InterpolatedStringHole:
                    return parent;

                case InvocationExpression or NewExpression or BinaryExpression or UnaryExpression or CastExpression or ImplicitConversionExpression:
                    return (CallArguments.Of(parent, OwnedSlots.Clones) is { } pairs
                        ? pairs.Any(pair => ReferenceEquals(pair.Argument, current) && pair.Taken is { IsRef: false, Ownership: OwnershipKind.Borrowed or OwnershipKind.Frozen })
                        : parent is BinaryExpression or UnaryExpression) ? parent : null;

                default:
                    return null;
            }
        }

        return null;
    }

    public static bool IsDiscardedTask(ReplaceExpression replace)
    {
        return !replace.IsTake && TaskResult.Awaits(replace.Type);
    }

    public static EndGuard? Overwritten(Expression target, object? member, Func<LocalVariable, Expression?> referent, AssignmentExpression? store = null)
    {
        var ends = store is not null && Exchanges.TakeOf(store) is not null ? Ends(target.Type) : EndsOnAssignment(target.Type) || TaskResult.Awaits(target.Type);
        if(!ends)
        {
            return null;
        }

        var guard = Unguarded(target.Type) || TaskResult.Awaits(target.Type) ? EndGuard.None : EndGuard.Null;

        return OwnershipAnalyzer.Unwrapped(target) switch
        {
            ThisExpression => store is not null && Whole(store, member).Count > 0 ? EndGuard.None : null,
            LocalReferenceExpression { Local: { IsRef: true, Parameter: null } alias } => referent(alias) is { } storage ? Overwritten(storage, member, referent, store) : null,
            LocalReferenceExpression { Local.Parameter.Modifier: { IsRef: true, IsReadonly: false } } => guard,
            FieldReferenceExpression { Field: { Modifiers.IsStatic: false } field } => OfThis(field, member, guard, store),
            MemberAccessExpression { Receiver: ThisExpression, Member: FieldResult { Field: { Modifiers.IsStatic: false } field } } => OfThis(field, member, guard, store),
            MemberAccessExpression { Member: FieldResult { Field.Modifiers.IsStatic: false } } => guard,
            MemberAccessExpression { Receiver: ThisExpression, Member: PropertyResult { Property: var property } } => Stored(property, member, guard, store),
            MemberAccessExpression { Member: PropertyResult { Property: var property } } => Stored(property, member: null, guard, store: null),
            PropertyReferenceExpression { Property: var property } => Stored(property, member, guard, store),
            BackingFieldReferenceExpression { Property: var property } => property.Modifiers.IsStatic || ThisTiers.IsValue(property.Type) ? null : guard,
            IndexExpression { Indexer: null } or ElementReadExpression => guard,
            _ => null,
        };
    }

    /// <summary>
    /// The old values a store of the whole of <c>this</c> in a struct's constructor ends: each slot's, as a store into that
    /// slot alone would end it, so a slot the constructor has not yet stored ends nothing.
    /// </summary>
    public static IReadOnlyList<(InstanceStorage Slot, EndGuard Guard)> Whole(AssignmentExpression store, object? member)
    {
        if(member is not Constructor { DeclaringType: StructType declaring } constructor || OwnershipAnalyzer.Unwrapped(store.Target) is not ThisExpression)
        {
            return [];
        }

        var stores = ConstructorStores.Whole(constructor, store);
        var ended = new List<(InstanceStorage, EndGuard)>();
        foreach(var slot in InstanceStorage.Of(declaring).Where(slot => EndsOnAssignment(slot.Type) || TaskResult.Awaits(slot.Type)))
        {
            var guard = Unguarded(slot.Type) || TaskResult.Awaits(slot.Type) ? EndGuard.None : EndGuard.Null;
            var kind = stores.Where(found => ReferenceEquals(found.Slot, slot.Member)).Select(found => (ConstructorStore?)found.Store).FirstOrDefault() ?? ConstructorStore.Unknown;
            if(kind is not ConstructorStore.First && (!Seeds(slot, constructor) || kind is ConstructorStore.Overwrite))
            {
                ended.Add((slot, guard));
            }
        }

        return ended;
    }

    public static Property? UnendableSetterStore(AssignmentExpression store)
    {
        return OwnershipAnalyzer.Unwrapped(store.Target) is BackingFieldReferenceExpression { Property: { Modifiers.IsStatic: false } property }
            && ThisTiers.IsValue(property.Type) && Exchanges.TakeOf(store) is null && EndsOnAssignment(property.Type) ? property : null;
    }

    public static bool EndsProperty(AssignmentExpression store, object? member)
    {
        return OwnershipAnalyzer.Unwrapped(store.Target) is MemberAccessExpression { Member: PropertyResult } or PropertyReferenceExpression
            && Overwritten(store.Target, member, _ => null, store) is not null;
    }

    public static IEnumerable<(AssignmentExpression Store, string Name)> Unendable(Constructor constructor)
    {
        if(constructor is not { Body: { } body, DeclaringType: ConcreteType declaring })
        {
            yield break;
        }

        var tracked = InstanceStorage.Of(declaring).Where(slot => Seeds(slot, constructor) && EndsOnAssignment(slot.Type)).ToList();
        if(tracked.Count == 0)
        {
            yield break;
        }

        foreach(var assignment in BodyWalker.DescendantsAndSelf(body).OfType<AssignmentExpression>().Where(assignment => !assignment.IsCoalescing))
        {
            if(tracked.FirstOrDefault(slot => Names(assignment.Target, slot.Member)) is { } slot && StoreOf(constructor, assignment) is ConstructorStore.Unknown)
            {
                yield return (assignment, slot.Name);
            }
            else if(OwnershipAnalyzer.Unwrapped(assignment.Target) is ThisExpression && ConstructorStores.Whole(constructor, assignment)
                .FirstOrDefault(found => found.Store is ConstructorStore.Unknown && tracked.Exists(slot => ReferenceEquals(slot.Member, found.Slot))) is { Slot: { } unknown })
            {
                yield return (assignment, tracked.First(slot => ReferenceEquals(slot.Member, unknown)).Name);
            }
        }
    }

    public static ConstructorStore StoreOf(Constructor constructor, AssignmentExpression store)
    {
        return ConstructorStores.Of(constructor).GetValueOrDefault(store, ConstructorStore.Unknown);
    }

    public static IReadOnlyList<EndedSite> Sites(object root, object? member)
    {
        var parents = OwnershipAnalyzer.Parents(root);
        var replaces = BodyWalker.DescendantsAndSelf(root).OfType<ReplaceExpression>().Where(replace => Unowned(replace, parents))
            .Select(replace => new EndedSite(replace, replace, replace.Type, EndGuard.None));
        return [.. replaces, .. Overwritten(root, member)];
    }

    public static IReadOnlyDictionary<object, EndGuard> Overwrites(object root, object? member)
    {
        return Overwritten(root, member).ToDictionary(site => site.At, site => site.Guard, ReferenceEqualityComparer.Instance);
    }

    private static IEnumerable<EndedSite> Overwritten(object root, object? member)
    {
        Expression? referent(LocalVariable local)
        {
            return Referent(local, root);
        }

        var parents = OwnershipAnalyzer.Parents(root);

        foreach(var node in BodyWalker.DescendantsAndSelf(root))
        {
            if(node is AssignmentExpression { IsCoalescing: false } assignment && Overwritten(assignment.Target, member, referent, assignment) is { } guard)
            {
                yield return new EndedSite(assignment, assignment.Target, assignment.Target.Type, guard);
            }
            else if(node is ReplaceExpression replace && EndsInPlace(replace, parents))
            {
                yield return new EndedSite(replace, replace, replace.Type, EndGuard.None);
            }
            else if(node is NewExpression creation)
            {
                foreach(var entry in creation.Initializer)
                {
                    if(Entry(creation, entry) is { } entered)
                    {
                        yield return new EndedSite(entry, entry.Value, entry.Value.Type, entered);
                    }
                }
            }
        }
    }

    public static EndGuard? Entry(NewExpression creation, ObjectInitializerAssignment entry)
    {
        var declared = entry switch
        {
            { IsTargetFailed: false, Add: null, Member: FieldResult { Field: { Modifiers.IsStatic: false } field } } => field.Type,
            { IsTargetFailed: false, Add: null, Member: PropertyResult { Property: { Modifiers.IsStatic: false, Setter.IsAuto: true } property } } => property.Type,
            _ => null,
        };

        if(declared is null || TypeSubstitution.ForReceiver(creation.Type as ConstructedType).Apply(declared, interner: null) is not { } type || !EndsOnAssignment(type))
        {
            return null;
        }

        return !Unguarded(type) ? EndGuard.Null
            : creation.Constructor is { Body: not null } ? EndGuard.None
            : null;
    }

    public static Expression? Referent(LocalVariable local, object? root)
    {
        return root is null ? null : BodyWalker.DescendantsAndSelf(root).OfType<LocalDeclarationStatement>()
            .FirstOrDefault(declaration => ReferenceEquals(declaration.Local, local))?.Initializer;
    }

    private static EndGuard? OfThis(Field field, object? member, EndGuard guard, AssignmentExpression? store)
    {
        if(member is Method { Name: "Drop", ParametersList.Count: 0, Modifiers.IsStatic: false, DeclaringType: ConcreteType holder }
            && holder.FieldsList.Contains(field) && LocalLifetimes.IsHeld(field.Type))
        {
            return null;
        }

        return Seeded(field, member, guard, store);
    }

    private static EndGuard? Stored(Property property, object? member, EndGuard guard, AssignmentExpression? store)
    {
        return property is { Modifiers.IsStatic: false, Setter.IsAuto: true } ? Seeded(property, member, guard, store) : null;
    }

    private static EndGuard? Seeded(object storage, object? member, EndGuard guard, AssignmentExpression? store)
    {
        if(member is Constructor { DeclaringType: ConcreteType declaring } constructor
            && InstanceStorage.Of(declaring).FirstOrDefault(slot => ReferenceEquals(slot.Member, storage)) is { } slot)
        {
            if(Seeds(slot, constructor))
            {
                return store is not null && StoreOf(constructor, store) is ConstructorStore.Overwrite ? guard : null;
            }

            if(TaskResult.IsValueTask(slot.Type) && store is not null && StoreOf(constructor, store) is ConstructorStore.First)
            {
                return null;
            }
        }

        return guard;
    }

    private static bool Seeds(InstanceStorage slot, Constructor constructor)
    {
        var generic = slot.Type is TypeParameter || UnionMembers.Of(slot.Type)?.Any(member => member is TypeParameter) == true;
        return (ThisTiers.IsValue(slot.Type) || generic)
            && constructor.ChainKind is not ConstructorChainKind.This && slot.Initializer is null
            && (generic || !Defaultability.HasDefault(Requirement.Unrefined(slot.Type)));
    }

    public static bool Names(Expression target, object storage)
    {
        return OwnershipAnalyzer.Unwrapped(target) switch
        {
            FieldReferenceExpression reference => ReferenceEquals(reference.Field, storage),
            MemberAccessExpression { Receiver: var holder, Member: FieldResult found } when ThisTiers.Through(holder) is ThisExpression => ReferenceEquals(found.Field, storage),
            PropertyReferenceExpression reference => ReferenceEquals(reference.Property, storage),
            MemberAccessExpression { Receiver: var holder, Member: PropertyResult found } when ThisTiers.Through(holder) is ThisExpression => ReferenceEquals(found.Property, storage),
            _ => false,
        };
    }

    private static bool Unguarded(IMistType type)
    {
        return ThisTiers.IsValue(type) || UnionMembers.Of(type) is not null;
    }

    private static bool Consumes(InvocationExpression invocation)
    {
        return invocation.Method is { Name: "Drop", ParametersList.Count: 0 } || LocalLifetimes.ConsumesReceiver(invocation);
    }

    private static bool IsDroppableParameter(IMistType type)
    {
        return Constrained(type, TypeParameterConstraintKind.Linear) || Constrained(type, TypeParameterConstraintKind.Relevant);
    }

    private static bool Constrained(IMistType type, TypeParameterConstraintKind kind)
    {
        var parameter = type as TypeParameter ?? (UnionMembers.Union(type) is { } union ? OptionalUnion.InnerType(union) as TypeParameter : null);
        return parameter is not null && parameter.ConstraintsList.Exists(constraint => constraint is KeywordConstraint found && found.Kind == kind);
    }
}