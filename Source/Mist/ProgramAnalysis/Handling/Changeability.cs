using System.Collections.Immutable;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Handling;

internal sealed class Changeability(CloneDerivation clones)
{
    private readonly Dictionary<IMistType, IReadOnlyCollection<TypeParameter>?> settled = new(ReferenceEqualityComparer.Instance);

    /// <summary>
    /// None where nothing can change the value, null where something can, and otherwise the type parameters that decide it.
    /// </summary>
    public IReadOnlyCollection<TypeParameter>? Of(IMistType type)
    {
        if(!settled.TryGetValue(type, out var known))
        {
            known = Judge(type);
            settled[type] = known;
        }

        return known;
    }

    public ImmutableHashSet<Held> Narrowed(ImmutableHashSet<Held> held, IMistType type)
    {
        if(held.IsEmpty)
        {
            return held;
        }

        return Of(type) switch
        {
            null => held,
            { Count: 0 } => Held.Nothing,
            var deciding => [.. held.SelectMany(value => value.OnlyIf is null ? deciding.Select(parameter => value with { OnlyIf = parameter }) : [value])],
        };
    }

    public IEnumerable<TypeParameter?> Closed(TypeParameter? held, TypeSubstitution closing)
    {
        if(held is null)
        {
            return [null];
        }

        var argument = closing.Apply(held, interner: null);

        if(OwnedTypes.IsOwnedType(argument, clones))
        {
            return [];
        }

        return Of(argument) ?? (IEnumerable<TypeParameter?>)[null];
    }

    public bool IsGoverned(IMistType type)
    {
        return OwnedTypes.IsOwnedType(type, clones);
    }

    private IReadOnlyCollection<TypeParameter>? Judge(IMistType type)
    {
        return CloneDerivation.Underlying(type) switch
        {
            ErrorType => [],
            IFunctionType function => Of(function.ReturnType),
            UnionType union => Every(union.Constituents),
            INamedTupleType named => Every(named.Underlying.ElementTypes),
            ITupleType tuple => Every(tuple.ElementTypes),
            ConstructedType { Definition.FullyQualifiedName: var name, TypeArguments: [var element, ..] } when name == WellKnownTypes.ReadOnlySpan.FullyQualifiedName => Of(element),
            TypeParameter parameter when parameter.ConstraintsList.OfType<TypeConstraint>()
                            .Any(constraint => PurityJudge.DefinitionOf(constraint.ConstraintType) is ClassType && Of(constraint.ConstraintType) is null) => null,
            var plain => clones.ChangeableThrough(plain),
        };
    }

    private HashSet<TypeParameter>? Every(IEnumerable<IMistType> parts)
    {
        var deciding = new HashSet<TypeParameter>(ReferenceEqualityComparer.Instance);

        foreach(var part in parts)
        {
            if(Of(part) is not { } through)
            {
                return null;
            }

            deciding.UnionWith(through);
        }

        return deciding;
    }
}