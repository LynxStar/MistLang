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
/// and <see cref="ConstraintAnalyzer"/>. Follow closed fields too, since the registry has no closing for
/// those constructions. Report each closed field once because the fault belongs to the type, not its uses.
/// Limit each path to <see cref="Depth"/> nested constructions: polymorphic recursion produces fresh identities indefinitely.
/// </summary>
internal static class ClosedContainment
{
    private const int Depth = 8;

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
                TypeAlias { AliasedType: { } aliased } => Nested(closing.Closing.Apply(aliased, interner), interner, route: "", depth: 1, visited: []),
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
        foreach(var violation in Violations(closed, closing, interner, route: "", depth: 0, visited: []))
        {
            yield return violation;
        }
    }

    private static IEnumerable<Violation> Violations(
        ConstructedType closed, TypeSubstitution closing, TypeInterner? interner, string route, int depth, Dictionary<ConstructedType, int> visited)
    {
        if(closed.Definition is not ConcreteType container || depth > Depth
            || (visited.TryGetValue(closed, out var previousDepth) && previousDepth <= depth))
        {
            yield break;
        }

        visited[closed] = depth;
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
            foreach(var violation in Nested(argument, interner, nextRoute, depth + 1, visited))
            {
                yield return violation;
            }
        }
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

    private static IEnumerable<Violation> Nested(
        IMistType closed, TypeInterner? interner, string route, int depth, Dictionary<ConstructedType, int> visited)
    {
        return OwnedTypes.Unwrapped(closed) switch
        {
            ConstructedType construction => Violations(construction, TypeSubstitution.ForReceiver(construction), interner, route, depth, visited),
            UnionType union => union.Constituents.SelectMany(part => Nested(part, interner, route, depth, visited)),
            ITupleType tuple => tuple.ElementTypes.SelectMany(part => Nested(part, interner, route, depth, visited)),
            _ => [],
        };
    }

    private static ConstructedType Closed(ConcreteType container, TypeSubstitution closing, TypeInterner interner)
    {
        return interner.GetOrCreateConstructedType(container, container.TypeParametersList.ConvertAll(parameter => closing.Apply(parameter, interner)));
    }

    internal sealed record Violation(ConstructedType Container, string Slot, SubstructuralDiscipline Declared, SubstructuralDiscipline Held, string Reason);
}