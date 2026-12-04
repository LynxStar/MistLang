using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Rules;

/// <summary>
/// A wrapper can park a value in one parameter and forward it through another. Use the fixed point
/// of the parameters reachable through fields and bases so recursive declarations can forward a
/// value without mistaking unused type arguments for storage.
/// </summary>
internal sealed class ContainmentStorageProjection
{
    private readonly List<ConcreteType> definitions = [];
    private readonly Dictionary<ConcreteType, HashSet<TypeParameter>> parameters = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<IMistType, HashSet<Observation>> observations = new(ReferenceEqualityComparer.Instance);

    public bool SameArguments(ConstructedType earlier, ConstructedType later)
    {
        return earlier.TypeArguments.Zip(later.TypeArguments).All(pair => Same(pair.First, pair.Second))
            && (earlier.Enclosing, later.Enclosing) switch
            {
                (null, null) => true,
                ({ } first, { } second) => SameArguments(first, second),
                _ => false,
            };
    }

    private bool Same(IMistType earlier, IMistType later)
    {
        return ReferenceEquals(earlier, later) || ObservationsOf(earlier).SetEquals(ObservationsOf(later));
    }

    private HashSet<Observation> ObservationsOf(IMistType type)
    {
        if(observations.TryGetValue(type, out var known))
        {
            return known;
        }

        var found = new HashSet<Observation>();
        if(OwnedTypes.Unwrapped(type) is ConstructedType { Definition: ConcreteType definition } closed)
        {
            _ = found.Add(new Observation(definition, string.Join(",", Arguments(closed).Select(Discipline))));
        }

        foreach(var child in ProjectedChildren(type, ParametersOf))
        {
            found.UnionWith(ObservationsOf(child));
        }

        observations.Add(type, found);
        return found;
    }

    private static string Discipline(IMistType argument)
    {
        return $"{OwnedTypes.DisciplineOf(argument)}/{OwnedTypes.Substructural(argument)}/{OwnedTypes.UndroppedTuple(argument)}";
    }

    private static IEnumerable<IMistType> Arguments(ConstructedType type)
    {
        return type.Enclosing is { } enclosing ? type.TypeArguments.Concat(Arguments(enclosing)) : type.TypeArguments;
    }

    private HashSet<TypeParameter> ParametersOf(ConcreteType definition)
    {
        if(parameters.TryGetValue(definition, out var known))
        {
            return known;
        }

        var start = definitions.Count;
        known = Register(definition);
        bool changed;
        do
        {
            changed = false;
            for(var index = start; index < definitions.Count; index++)
            {
                var current = definitions[index];
                var reachable = parameters[current];
                var previousCount = reachable.Count;
                var slots = InstanceStorage.Of(current).Select(slot => slot.Type);
                if(current.BaseType is { } parent)
                {
                    slots = slots.Append(parent);
                }

                reachable.UnionWith(slots.SelectMany(ReachableParameters).ToList());
                changed |= reachable.Count != previousCount;
            }
        }
        while(changed);

        return known;
    }

    private HashSet<TypeParameter> Register(ConcreteType definition)
    {
        if(!parameters.TryGetValue(definition, out var reachable))
        {
            reachable = [];
            parameters.Add(definition, reachable);
            definitions.Add(definition);
        }

        return reachable;
    }

    private IEnumerable<TypeParameter> ReachableParameters(IMistType type)
    {
        return OwnedTypes.Unwrapped(type) switch
        {
            PackElementType element => [element.Pack],
            TypeParameter parameter => [parameter],
            SpreadType spread => ReachableParameters(spread.Operand),
            ConcreteType { DeclaringType: not null } nested => Register(nested),
            _ => ProjectedChildren(type, Register).SelectMany(ReachableParameters),
        };
    }

    private static IEnumerable<IMistType> ProjectedChildren(IMistType type, Func<ConcreteType, HashSet<TypeParameter>> parametersOf)
    {
        if(type is LiftedType { Value: TypePackValue pack })
        {
            return pack.Elements;
        }

        return OwnedTypes.Unwrapped(type) switch
        {
            ConstructedType { Definition: ConcreteType definition } closed => Project(closed, parametersOf(definition)),
            UnionType union => union.Constituents,
            ITupleType tuple => tuple.ElementTypes,
            _ => [],
        };
    }

    private static IEnumerable<IMistType> Project(ConstructedType type, HashSet<TypeParameter> reachable)
    {
        var closing = TypeSubstitution.ForReceiver(type);
        return reachable.Select(parameter => closing.Apply(parameter, interner: null));
    }

    private readonly record struct Observation(ConcreteType Definition, string Arguments);
}