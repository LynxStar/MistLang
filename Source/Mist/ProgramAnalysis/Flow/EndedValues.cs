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

/// <summary>
/// The values an operator or an assignment ends where no binding holds them (ownership-v3 Requirements 8.5, 8.6 and 19.1):
/// an unused replace result, ended at the end of its own statement, and the old value an assignment, a take or an
/// initializer entry overwrites in a location that is no home of the lifetime plan (a field, an element, the location a
/// <c>borrowed ref</c> parameter lends), ended once the store is made. A home is the plan's to end, under its flag; a
/// field is null before its first store, which the <see cref="EndGuard.Null"/> guard covers, but a struct field its own
/// constructor has not yet assigned holds a default the store must not end. A discarded task is the statement's own to
/// complete, as other discarded tasks are, and a tested scrutinee is held by <see cref="LentValues.TestedTemporary"/>.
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
        return LocalLifetimes.IsTracked(type) || Constrained(type, TypeParameterConstraintKind.Linear);
    }

    public static bool Ends(IMistType type)
    {
        return EndsAtScopeExit(type) || TaskResult.Awaits(type);
    }

    public static bool Unowned(ReplaceExpression replace, IReadOnlyDictionary<object, object> parents)
    {
        if(replace.IsTake || !Ends(replace.Type))
        {
            return false;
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
                    return !IsDiscardedTask(replace);

                case ForStatement loop:
                    return ReferenceEquals(loop.Iterator, current);

                case MemberAccessExpression access when ReferenceEquals(access.Receiver, current):
                    return !(parents.TryGetValue(access, out var called) && called is InvocationExpression invocation
                        && ReferenceEquals(invocation.Receiver, access) && Consumes(invocation));

                case InterpolatedStringHole:
                    return true;

                case InvocationExpression or NewExpression or BinaryExpression or UnaryExpression or CastExpression or ImplicitConversionExpression:
                    return CallArguments.Of(parent, OwnedSlots.Clones) is { } pairs
                        ? pairs.Any(pair => ReferenceEquals(pair.Argument, current) && pair.Taken is { IsRef: false, Ownership: OwnershipKind.Borrowed or OwnershipKind.Frozen })
                        : parent is BinaryExpression or UnaryExpression;

                default:
                    return false;
            }
        }

        return false;
    }

    public static bool IsDiscardedTask(ReplaceExpression replace)
    {
        return !replace.IsTake && TaskResult.Awaits(replace.Type);
    }

    public static EndGuard? Overwritten(Expression target, object? member, Func<LocalVariable, Expression?> referent)
    {
        if(!EndsOnAssignment(target.Type))
        {
            return null;
        }

        var guard = Unguarded(target.Type) ? EndGuard.None : EndGuard.Null;

        return OwnershipAnalyzer.Unwrapped(target) switch
        {
            LocalReferenceExpression { Local: { IsRef: true, Parameter: null } alias } => referent(alias) is { } storage ? Overwritten(storage, member, referent) : null,
            LocalReferenceExpression { Local.Parameter.Modifier: { IsRef: true, Ownership: OwnershipKind.Borrowed } } => guard,
            FieldReferenceExpression { Field: { Modifiers.IsStatic: false } field } => OfThis(field, member, guard),
            MemberAccessExpression { Receiver: ThisExpression, Member: FieldResult { Field: { Modifiers.IsStatic: false } field } } => OfThis(field, member, guard),
            MemberAccessExpression { Member: FieldResult { Field.Modifiers.IsStatic: false } } => guard,
            IndexExpression { Indexer: null } or ElementReadExpression => guard,
            _ => null,
        };
    }

    public static bool Restores(Constructor constructor, Field field)
    {
        return constructor.Body is { } body && ThisTiers.IsValue(field.Type) && EndsOnAssignment(field.Type) && Unseeded(constructor, field)
            && BodyWalker.DescendantsAndSelf(body).OfType<AssignmentExpression>().Count(assignment => !assignment.IsCoalescing && Names(assignment.Target, field)) > 1;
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

        foreach(var node in BodyWalker.DescendantsAndSelf(root))
        {
            if(node is AssignmentExpression { IsCoalescing: false } assignment && Overwritten(assignment.Target, member, referent) is { } guard)
            {
                yield return new EndedSite(assignment, assignment.Target, assignment.Target.Type, guard);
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
        if(entry is not { IsTargetFailed: false, Add: null, Member: FieldResult { Field: { Modifiers.IsStatic: false } field } } || !EndsOnAssignment(field.Type))
        {
            return null;
        }

        return !Unguarded(field.Type) ? EndGuard.Null
            : creation.Constructor is { Body: not null } ? EndGuard.None
            : null;
    }

    public static Expression? Referent(LocalVariable local, object? root)
    {
        return root is null ? null : BodyWalker.DescendantsAndSelf(root).OfType<LocalDeclarationStatement>()
            .FirstOrDefault(declaration => ReferenceEquals(declaration.Local, local))?.Initializer;
    }

    private static EndGuard? OfThis(Field field, object? member, EndGuard guard)
    {
        if(member is Method { Name: "Drop", ParametersList.Count: 0, Modifiers.IsStatic: false, DeclaringType: ConcreteType holder }
            && holder.FieldsList.Contains(field) && LocalLifetimes.IsHeld(field.Type))
        {
            return null;
        }

        return member is Constructor constructor && ThisTiers.IsValue(field.Type) && Unseeded(constructor, field) ? null : guard;
    }

    private static bool Unseeded(Constructor constructor, Field field)
    {
        return constructor is { ChainKind: not ConstructorChainKind.This, DeclaringType: ConcreteType declaring }
            && declaring.FieldsList.Contains(field) && field.Initializer is null && !Defaultability.HasDefault(Requirement.Unrefined(field.Type));
    }

    private static bool Names(Expression target, Field field)
    {
        return OwnershipAnalyzer.Unwrapped(target) switch
        {
            FieldReferenceExpression reference => ReferenceEquals(reference.Field, field),
            MemberAccessExpression { Receiver: ThisExpression, Member: FieldResult found } => ReferenceEquals(found.Field, field),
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