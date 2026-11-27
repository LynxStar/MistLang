using Mist.ProgramAnalysis;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;

namespace Mist.ProgramModel.Construction.Binding;

internal static class TupleSplits
{
    /// <summary>
    /// Each target is a local of its own, so the element it takes is judged as that local's value: a split literal's
    /// element passes through <see cref="OwnedProvenance.At"/> for its target, and a Lease of an owned tuple is taken
    /// apart into a clone of each owned element (ownership-v3 Requirements 6.5 and 10.5).
    /// </summary>
    public static Expression Into(Expression initializer, IReadOnlyList<LocalVariable> targets, BuilderContext context)
    {
        var clones = context.ProgramModel.Clones;

        if(initializer is TupleLiteralExpression literal && literal.Elements.Count == targets.Count)
        {
            var elements = literal.Elements.Select((element, i) => OwnedTypes.IsOwnedValue(element.Type, clones)
                ? OwnedProvenance.At(clones, OwnershipKind.Unrestricted, element, into: targets[i]) : element).ToList();
            return elements.SequenceEqual(literal.Elements)
                ? literal
                : new TupleLiteralExpression(literal.Node, elements, literal.ElementNames, literal.Type) { IsTargetTyped = literal.IsTargetTyped };
        }

        if(initializer is LocalReferenceExpression { Local: var lease } && (lease.Ownership is OwnershipKind.Borrowed or OwnershipKind.Frozen ? !lease.IsRef : lease is { IsRef: true, IsReadonly: true } || lease.Parameter?.Modifier is { IsRef: true, IsReadonly: true }))
        {
            return Cloned(initializer, targets.Count, from: null, clones) ?? initializer;
        }

        return initializer;
    }

    public static TupleLiteralExpression? Lease(Expression initializer, IReadOnlyList<LocalVariable> targets, BuilderContext context)
    {
        return initializer is LocalReferenceExpression { Local: var candidate } && LocalOwnership.IsCandidate(candidate, context.ProgramModel.Clones)
            ? Cloned(initializer, targets.Count, candidate, context.ProgramModel.Clones)
            : null;
    }

    private static TupleLiteralExpression? Cloned(Expression initializer, int count, LocalVariable? from, CloneDerivation clones)
    {
        if(initializer.Type is not ITupleType tuple || tuple.ElementTypes.Count != count || !OwnedTypes.IsOwnedValue(tuple, clones))
        {
            return null;
        }

        var elements = tuple.ElementTypes.Select((type, i) => (Expression)new MemberAccessExpression(initializer.Node, initializer, $"Item{i + 1}", type)).ToList();
        var cloned = elements.ConvertAll(element => OwnedTypes.IsOwnedValue(element.Type, clones) ? OwnedProvenance.At(clones, OwnershipKind.Owned, element) : element);
        if(!cloned.Where(element => OwnedTypes.IsOwnedValue(element.Type, clones)).All(element => element is CloneExpression))
        {
            return null;
        }

        cloned = cloned.ConvertAll(element => from is not null && element is CloneExpression clone
            ? new CloneExpression(clone.Node, clone.Source, clone.CopiesOwnedFields) { PendingFrom = from } : element);
        return new TupleLiteralExpression(initializer.Node, cloned, [.. cloned.Select(_ => (string?)null)], initializer.Type);
    }
}