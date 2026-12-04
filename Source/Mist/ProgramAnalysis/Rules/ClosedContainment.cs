using Mist.Common.Diagnostics;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Rules;

/// <summary>
/// Unconstrained fields need a containment check at closing; constrained fields rely on the declaration
/// and <see cref="ConstraintAnalyzer"/>. Follow fields and bases changed by substitution, since the
/// registry has no closing for those constructions. Report each closed field once across its uses.
/// Cut a growing cycle when the same edge does the same work on embedded argument shapes, including
/// the argument positions that can reach storage. A finite route can revisit a generic holder with
/// unrelated, larger arguments.
/// </summary>
internal static class ClosedContainment
{
    public static void Judge(AnalysisContext context)
    {
        var closures = context.Model.ConstructorConstraintClosures;
        var interner = context.Model.TypeInterner;
        var reported = new HashSet<string>(StringComparer.Ordinal);
        var judged = new HashSet<(IMistType, TypeSubstitution)>();
        var owners = Owners(context.Types);

        foreach(var closing in closures.Closings.Concat(closures.OpenClosings))
        {
            if(!context.IsInSource(closing.Node) || closing.Argument is ErrorType || !owners.TryGetValue(closing.Parameter, out var owner)
                || !judged.Add((owner, closing.Closing)))
            {
                continue;
            }

            var violations = owner switch
            {
                ConcreteType container => Violations(Closed(container, closing.Closing, interner), closing.Closing, interner),
                TypeAlias { AliasedType: { } aliased } => Nested(closing.Closing.Apply(aliased, interner), interner, route: "", new Walk(), via: null),
                _ => [],
            };

            foreach(var violation in violations)
            {
                if(reported.Add($"{violation.Container.FullyQualifiedName}.{violation.Slot}"))
                {
                    context.Report(
                        ProgramAnalysisDiagnostics.FieldDisciplineContainment, closing.Node, [],
                        new EnumValue(DisciplineAnalyzer.Display(violation.Declared)), DiagnosticSnapshot.Type(violation.Container),
                        new EnumValue(DisciplineAnalyzer.Display(violation.Held)), new NameValue(violation.Slot), new NameValue(violation.Reason));
                }
            }
        }
    }

    private static Dictionary<TypeParameter, MistType> Owners(IReadOnlyList<MistType> types)
    {
        var owners = new Dictionary<TypeParameter, MistType>(ReferenceEqualityComparer.Instance);

        foreach(var type in types)
        {
            var parameters = type switch
            {
                ConcreteType concrete => concrete.TypeParametersList,
                TypeAlias alias => alias.TypeParametersList,
                _ => [],
            };

            foreach(var parameter in parameters)
            {
                owners[parameter] = type;
            }
        }

        return owners;
    }

    internal static IEnumerable<Violation> Violations(ConstructedType closed, TypeSubstitution closing, TypeInterner? interner)
    {
        foreach(var violation in Violations(closed, closing, interner, route: "", new Walk(), via: null))
        {
            yield return violation;
        }
    }

    private static IEnumerable<Violation> Violations(
        ConstructedType closed, TypeSubstitution closing, TypeInterner? interner, string route, Walk walk, object? via)
    {
        if(closed.Definition is not ConcreteType container || Repeats(closed, via, walk))
        {
            yield break;
        }

        walk.Path.Add(new Visit(closed, via));
        try
        {
            foreach(var violation in StorageViolations(closed, container, closing, interner, route, walk))
            {
                yield return violation;
            }
        }
        finally
        {
            walk.Path.RemoveAt(walk.Path.Count - 1);
        }
    }

    private static IEnumerable<Violation> StorageViolations(
        ConstructedType closed, ConcreteType container, TypeSubstitution closing, TypeInterner? interner, string route, Walk walk)
    {
        foreach(var slot in InstanceStorage.Of(container))
        {
            var openType = OwnedTypes.Unwrapped(slot.Type);
            var argument = closing.Apply(openType, interner);
            if(ReferenceEquals(openType, argument))
            {
                continue;
            }

            if(NeedsClosingCheck(openType, container.Discipline))
            {
                var held = OwnedTypes.DisciplineOf(argument);
                if(DisciplineAnalyzer.Reason(OwnedTypes.Substructural(closed), held, OwnedTypes.UndroppedTuple(argument)) is { } reason)
                {
                    yield return new Violation(closed, slot.Name, container.Discipline, held, reason + route);
                }
            }

            var nextRoute = $"{route}, reached from '{TypeDisplay.Mist(closed)}' through field '{slot.Name}'";
            foreach(var violation in Nested(argument, interner, nextRoute, walk, slot.Member))
            {
                yield return violation;
            }
        }

        if(container.BaseType is { } openBase && closing.Apply(openBase, interner) is ConstructedType closedBase
            && !ReferenceEquals(openBase, closedBase))
        {
            var nextRoute = $"{route}, reached through the base of '{TypeDisplay.Mist(closed)}'";
            foreach(var violation in Nested(closedBase, interner, nextRoute, walk, openBase))
            {
                yield return violation;
            }
        }
    }

    private static bool Repeats(ConstructedType closed, object? via, Walk walk)
    {
        var path = walk.Path;
        for(var index = path.Count - 1; index >= 0; index--)
        {
            var visit = path[index];
            if(!ReferenceEquals(visit.Type.Definition, closed.Definition))
            {
                continue;
            }

            if(ContextKeys.Same(visit.Type, closed) || (index > 0 && ReferenceEquals(visit.Via, via)
                && MatchesConstruction(path[index - 1].Type, path[^1].Type)
                && MatchesConstruction(visit.Type, closed)
                && walk.Storage.SameArguments(path[index - 1].Type, path[^1].Type)
                && walk.Storage.SameArguments(visit.Type, closed)))
            {
                return true;
            }
        }

        return false;
    }

    private static bool MatchesConstruction(ConstructedType earlier, ConstructedType later)
    {
        return ReferenceEquals(earlier.Definition, later.Definition)
            && earlier.TypeArguments.Count == later.TypeArguments.Count
            && earlier.TypeArguments.Zip(later.TypeArguments).All(pair => RepeatsArgument(pair.First, pair.Second))
            && (earlier.Enclosing, later.Enclosing) switch
            {
                (null, null) => true,
                ({ } first, { } second) => MatchesConstruction(first, second),
                _ => false,
            };
    }

    private static bool RepeatsArgument(IMistType earlier, IMistType later)
    {
        return Embeds(earlier, later) && Observations(earlier).ToHashSet().SetEquals(Observations(later));
    }

    private static IEnumerable<(string Head, SubstructuralDiscipline Discipline, bool UndroppedTuple)> Observations(IMistType type)
    {
        var head = type switch
        {
            ConstructedType construction => construction.Definition.FullyQualifiedName,
            RefinedType refined => refined.Declaration.FullyQualifiedName,
            UnionType or ITupleType or FunctionType or LiftedType { Value: TypePackValue } => type.GetType().Name,
            _ => type.FullyQualifiedName,
        };

        yield return (head, OwnedTypes.DisciplineOf(type), OwnedTypes.UndroppedTuple(type));
        foreach(var child in Children(type))
        {
            foreach(var observation in Observations(child))
            {
                yield return observation;
            }
        }
    }

    private static bool Embeds(IMistType earlier, IMistType later)
    {
        if(ContextKeys.Same(earlier, later))
        {
            return true;
        }

        if(OwnedTypes.DisciplineOf(earlier) != OwnedTypes.DisciplineOf(later)
            || OwnedTypes.UndroppedTuple(earlier) != OwnedTypes.UndroppedTuple(later))
        {
            return false;
        }

        if(earlier is UnionType firstUnion && later is UnionType secondUnion)
        {
            return firstUnion.Constituents.All(part => secondUnion.Constituents.Any(candidate => Embeds(part, candidate)))
                && secondUnion.Constituents.All(part => firstUnion.Constituents.Any(candidate => Embeds(candidate, part)));
        }

        var matches = (earlier, later) switch
        {
            (ConstructedType first, ConstructedType second) => MatchesConstruction(first, second),
            (ITupleType first, ITupleType second) => EmbedsSequence(first.ElementTypes, second.ElementTypes),
            (LiftedType { Value: TypePackValue first }, LiftedType { Value: TypePackValue second }) => EmbedsSequence(first.Elements, second.Elements),
            (FunctionType first, FunctionType second) => first.IsPure == second.IsPure && Embeds(first.ReturnType, second.ReturnType)
                && EmbedsSequence(first.ParameterTypes, second.ParameterTypes),
            _ => false,
        };

        return matches || Children(later).Any(part => Embeds(earlier, part));
    }

    private static IEnumerable<IMistType> Children(IMistType type)
    {
        return type switch
        {
            ConstructedType { Enclosing: { } enclosing } constructed => constructed.TypeArguments.Append(enclosing),
            ConstructedType constructed => constructed.TypeArguments,
            LiftedType { Value: TypePackValue pack } => pack.Elements,
            _ => Declarations.Parts(type),
        };
    }

    private static bool EmbedsSequence(IReadOnlyList<IMistType> earlier, IReadOnlyList<IMistType> later)
    {
        var index = 0;
        foreach(var part in later)
        {
            if(index < earlier.Count && Embeds(earlier[index], part))
            {
                index++;
            }
        }

        return index == earlier.Count;
    }

    private static bool NeedsClosingCheck(IMistType openType, SubstructuralDiscipline container)
    {
        return openType switch
        {
            TypeParameter parameter => DisciplineAnalyzer.Constrained(parameter) is null,
            UnionType or ITupleType => DisciplineAnalyzer.Reason(container, OwnedTypes.DisciplineOf(openType), OwnedTypes.UndroppedTuple(openType)) is null,
            _ => false,
        };
    }

    private static IEnumerable<Violation> Nested(IMistType closed, TypeInterner? interner, string route, Walk walk, object? via)
    {
        return OwnedTypes.Unwrapped(closed) switch
        {
            ConstructedType construction => Violations(construction, TypeSubstitution.ForReceiver(construction), interner, route, walk, via),
            UnionType union => union.Constituents.SelectMany(part => Nested(part, interner, route, walk, via)),
            ITupleType tuple => tuple.ElementTypes.SelectMany(part => Nested(part, interner, route, walk, via)),
            _ => [],
        };
    }

    private static ConstructedType Closed(ConcreteType container, TypeSubstitution closing, TypeInterner interner)
    {
        return interner.GetOrCreateConstructedType(container, container.TypeParametersList.ConvertAll(parameter => closing.Apply(parameter, interner)));
    }

    internal sealed record Violation(ConstructedType Container, string Slot, SubstructuralDiscipline Declared, SubstructuralDiscipline Held, string Reason);

    private readonly record struct Visit(ConstructedType Type, object? Via);

    private sealed class Walk
    {
        public List<Visit> Path { get; } = [];

        public ContainmentStorageProjection Storage { get; } = new();
    }
}