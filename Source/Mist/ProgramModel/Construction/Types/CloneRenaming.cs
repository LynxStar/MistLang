using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Types;

/// <summary>
/// A generic source named with type arguments inside its clone's body names the newtype exactly when some
/// instance of the newtype is a clone of that construction (newtypes spec Requirement 3.2). In a newtype over
/// a Box of int, a Box of T is the newtype and a Box of string stays a Box; in a generic newtype over a Box
/// of its own V, a Box of string is that newtype of string.
/// </summary>
internal static class CloneRenaming
{
    private readonly record struct Binding(IMistType Argument, bool IsRepeated);

    public static IMistType? Rename(Scope scope, IMistType definition, IReadOnlyList<IMistType> arguments, TypeInterner interner)
    {
        for(var current = scope; current is not null; current = current.Parent)
        {
            if(current is CloneScope cloneScope)
            {
                return cloneScope is { Clone: { } clone, Arguments: { } pattern } && ReferenceEquals(cloneScope.Source, definition)
                    ? Match(clone, pattern, arguments, interner)
                    : null;
            }
        }

        return null;
    }

    private static IMistType? Match(
        ConcreteType clone, IReadOnlyList<IMistType> pattern, IReadOnlyList<IMistType> arguments, TypeInterner interner)
    {
        var bindings = new Dictionary<TypeParameter, Binding>();

        if(!AllMatch(pattern, arguments, clone, bindings))
        {
            return null;
        }

        return clone.TypeParametersList.Count == 0
            ? clone
            : interner.GetOrCreateConstructedType(clone, [.. clone.TypeParametersList.Select(argumentFor)]);

        IMistType argumentFor(TypeParameter parameter)
        {
            if(!bindings.TryGetValue(parameter, out var binding))
            {
                return parameter;
            }

            return binding.IsRepeated ? NormalizeBinding(binding.Argument, interner) : binding.Argument;
        }
    }

    private static bool AllMatch(
        IReadOnlyList<IMistType> expected, IReadOnlyList<IMistType> actual, ConcreteType clone,
        Dictionary<TypeParameter, Binding> bindings)
    {
        return expected.Count == actual.Count
            && Enumerable.Range(0, expected.Count).All(i => Matches(expected[i], actual[i], clone, bindings));
    }

    private static bool Matches(
        IMistType expected, IMistType actual, ConcreteType clone, Dictionary<TypeParameter, Binding> bindings)
    {
        if(expected is TypeParameter variable && clone.TypeParametersList.Contains(variable))
        {
            if(bindings.TryGetValue(variable, out var bound))
            {
                if(!Same(bound.Argument, actual))
                {
                    return false;
                }

                bindings[variable] = bound with { IsRepeated = true };
            }
            else
            {
                bindings[variable] = new Binding(actual, IsRepeated: false);
            }

            return true;
        }

        return expected is ConstructedType expectedConstruction && actual is ConstructedType actualConstruction
            ? ReferenceEquals(expectedConstruction.Definition, actualConstruction.Definition)
                && AllMatch(expectedConstruction.TypeArguments, actualConstruction.TypeArguments, clone, bindings)
            : Same(expected, actual);
    }

    // An equivalent union can still carry a different emitted generic argument until its duplicates are removed.
    private static IMistType NormalizeBinding(IMistType type, TypeInterner interner)
    {
        switch(type)
        {
            case UnionType union:
                return NormalizeUnionBinding(union, interner);
            case ConstructedType constructed:
                var arguments = NormalizeParts(constructed.TypeArguments, interner);
                var enclosing = constructed.Enclosing is { } parent ? (ConstructedType)NormalizeBinding(parent, interner) : null;
                return ReferenceEquals(arguments, constructed.TypeArguments) && ReferenceEquals(enclosing, constructed.Enclosing)
                    ? constructed
                    : interner.GetOrCreateConstructedType(constructed.Definition, arguments, enclosing);
            case NamedTupleType named:
                var underlying = (TupleType)NormalizeBinding(named.Underlying, interner);
                return ReferenceEquals(underlying, named.Underlying) ? named : new NamedTupleType(underlying, named.ElementNames);
            case TupleType tuple:
                var elements = NormalizeParts(tuple.ElementTypes, interner);
                return ReferenceEquals(elements, tuple.ElementTypes) ? tuple : interner.GetOrCreateTupleType(elements);
            case FunctionType function:
                var parameters = NormalizeParts(function.ParameterTypes, interner);
                var result = NormalizeBinding(function.ReturnType, interner);
                return ReferenceEquals(parameters, function.ParameterTypes) && ReferenceEquals(result, function.ReturnType)
                    ? function
                    : interner.GetOrCreateFunctionType(parameters, result, function.IsPure);
            case LiftedType { Value: TypePackValue pack } lifted:
                IReadOnlyList<IMistType> packed = pack.Elements;
                var normalized = NormalizeParts(packed, interner);
                return ReferenceEquals(normalized, packed) ? lifted : interner.LiftPack(lifted.Type, new TypePackValue(normalized));
            default:
                return type;
        }
    }

    private static IReadOnlyList<IMistType> NormalizeParts(IReadOnlyList<IMistType> parts, TypeInterner interner)
    {
        IMistType[]? normalized = null;
        for(var i = 0; i < parts.Count; i++)
        {
            var part = NormalizeBinding(parts[i], interner);
            if(!ReferenceEquals(part, parts[i]))
            {
                normalized ??= [.. parts];
                normalized[i] = part;
            }
        }

        return normalized ?? parts;
    }

    private static IMistType NormalizeUnionBinding(UnionType union, TypeInterner interner)
    {
        var parts = NormalizeParts(union.Constituents, interner);
        var distinct = new List<IMistType>(parts.Count);

        foreach(var part in parts)
        {
            var index = distinct.FindIndex(previous => Same(previous, part));
            if(index < 0)
            {
                distinct.Add(part);
            }
            else if(distinct[index] is NamedTupleType named
                && (part is not NamedTupleType other || !named.ElementNames.SequenceEqual(other.ElementNames)))
            {
                distinct[index] = named.Underlying;
            }
        }

        return distinct.Count == union.Constituents.Count && ReferenceEquals(parts, union.Constituents)
            ? union
            : interner.GetOrCreateUnionType(distinct);
    }

    private static bool Same(IMistType? left, IMistType? right)
    {
        if(ReferenceEquals(left, right))
        {
            return true;
        }

        if(left is null || right is null)
        {
            return false;
        }

        return (left, right) switch
        {
            (IUnionType, _) or (_, IUnionType) => SameUnionConstituents(left, right),
            (TypeParameter, _) or (_, TypeParameter) => false,
            (ConstructedType leftConstruction, ConstructedType rightConstruction) =>
                ReferenceEquals(leftConstruction.Definition, rightConstruction.Definition)
                && Same(leftConstruction.Enclosing, rightConstruction.Enclosing)
                && SameTypes(leftConstruction.TypeArguments, rightConstruction.TypeArguments),
            (ITupleType leftTuple, ITupleType rightTuple) => SameTypes(leftTuple.ElementTypes, rightTuple.ElementTypes),
            (IFunctionType leftFunction, IFunctionType rightFunction) =>
                leftFunction.IsPure == rightFunction.IsPure
                && SameTypes(leftFunction.ParameterTypes, rightFunction.ParameterTypes)
                && Same(leftFunction.ReturnType, rightFunction.ReturnType),
            (LiftedType { Value: TypePackValue leftPack } leftLifted, LiftedType { Value: TypePackValue rightPack } rightLifted) =>
                Same(leftLifted.Type, rightLifted.Type) && SameTypes(leftPack.Elements, rightPack.Elements),
            _ => left.FullyQualifiedName == right.FullyQualifiedName,
        };
    }

    private static bool SameUnionConstituents(IMistType left, IMistType right)
    {
        var leftConstituents = left is IUnionType leftUnion ? leftUnion.Constituents : [left];
        var rightConstituents = right is IUnionType rightUnion ? rightUnion.Constituents : [right];

        return leftConstituents.All(item => rightConstituents.Any(other => Same(item, other)))
            && rightConstituents.All(item => leftConstituents.Any(other => Same(item, other)));
    }

    private static bool SameTypes(IReadOnlyList<IMistType> left, IReadOnlyList<IMistType> right)
    {
        return left.Count == right.Count && left.Zip(right).All(pair => Same(pair.First, pair.Second));
    }
}