using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction;

// Repeated definitions descend through an earlier argument, including its finite value storage,
// without expanding the repeated definition itself.
internal sealed class StorageRecursion
{
    private readonly List<Visit> visiting = [];

    public bool Enter(IMistType definition, IMistType instance)
    {
        for(var i = visiting.Count - 1; i >= 0; i--)
        {
            if(!ReferenceEquals(visiting[i].Definition, definition))
            {
                continue;
            }

            if(visiting[i].Instance is not ConstructedType previous
                || Same(previous, instance)
                || !Children(previous).Any(child => Contains(child, instance, definition, [])))
            {
                return false;
            }

            break;
        }

        visiting.Add(new Visit(definition, instance));
        return true;
    }

    public void Exit()
    {
        visiting.RemoveAt(visiting.Count - 1);
    }

    private static bool Contains(IMistType container, IMistType instance, IMistType repeated, HashSet<IMistType> visited)
    {
        if(ContainsSyntax(container, instance, []))
        {
            return true;
        }

        var definition = (container as ConstructedType)?.Definition ?? container;
        if(!visited.Add(definition))
        {
            return false;
        }

        try
        {
            return Children(container).Any(child => Contains(child, instance, repeated, visited))
                || (!ReferenceEquals(definition, repeated) && ValueStorage.Describe(container) is { IsComplete: true } storage
                    && storage.Fields.Select(field => field.Type).Concat(storage.BaseType is { } parent ? [parent] : [])
                        .Any(child => Contains(child, instance, repeated, visited)));
        }
        finally
        {
            _ = visited.Remove(definition);
        }
    }

    private static bool ContainsSyntax(IMistType container, IMistType instance, HashSet<IMistType> visited)
    {
        return Same(container, instance)
            || (visited.Add(container) && Children(container).Any(child => ContainsSyntax(child, instance, visited)));
    }

    private static IEnumerable<IMistType> Children(IMistType type)
    {
        return type switch
        {
            ConstructedType constructed => constructed.Enclosing is { } enclosing
                ? constructed.TypeArguments.Append(enclosing)
                : constructed.TypeArguments,
            ITupleType tuple => tuple.ElementTypes,
            TypeAlias { AliasedType: { } aliased } => [aliased],
            LiftedType { Value: TypePackValue pack } => pack.Elements,
            _ => [],
        };
    }

    private static bool Same(IMistType left, IMistType right)
    {
        if(left is NamedTupleType leftTuple)
        {
            left = leftTuple.Underlying;
        }

        if(right is NamedTupleType rightTuple)
        {
            right = rightTuple.Underlying;
        }

        if(ReferenceEquals(left, right))
        {
            return true;
        }

        return (left, right) switch
        {
            (ConstructedType first, ConstructedType second) => ReferenceEquals(first.Definition, second.Definition)
                && SameElements(first.TypeArguments, second.TypeArguments)
                && SameEnclosing(first.Enclosing, second.Enclosing),
            (ITupleType first, ITupleType second) => SameElements(first.ElementTypes, second.ElementTypes),
            (LiftedType { Value: TypePackValue first } firstLifted, LiftedType { Value: TypePackValue second } secondLifted) =>
                Same(firstLifted.Type, secondLifted.Type) && SameElements(first.Elements, second.Elements),
            (LiftedType first, LiftedType second) => Same(first.Type, second.Type) && Equals(first.Value, second.Value),
            _ => false,
        };
    }

    private static bool SameEnclosing(ConstructedType? left, ConstructedType? right)
    {
        return left is null || right is null ? ReferenceEquals(left, right) : Same(left, right);
    }

    private static bool SameElements(IReadOnlyList<IMistType> left, IReadOnlyList<IMistType> right)
    {
        return left.Count == right.Count && left.Zip(right).All(pair => Same(pair.First, pair.Second));
    }

    private sealed record Visit(IMistType Definition, IMistType Instance);
}