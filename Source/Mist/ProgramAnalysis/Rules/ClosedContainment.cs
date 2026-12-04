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
/// Only growing revisits consume the recursion allowance: a finite type argument can nest the same
/// declaration, while a recursively expanding field can produce fresh constructions indefinitely.
/// </summary>
internal static class ClosedContainment
{
    private const int MaxGrowingRevisits = 8;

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
                TypeAlias { AliasedType: { } aliased } => Nested(closing.Closing.Apply(aliased, interner), interner, route: "", path: []),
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
        foreach(var violation in Violations(closed, closing, interner, route: "", path: []))
        {
            yield return violation;
        }
    }

    private static IEnumerable<Violation> Violations(
        ConstructedType closed, TypeSubstitution closing, TypeInterner? interner, string route, List<Visit> path)
    {
        if(closed.Definition is not ConcreteType container)
        {
            yield break;
        }

        var size = ShapeSize(closed);
        if(path.Exists(visit => ReferenceEquals(visit.Type.Definition, container) && ContextKeys.Same(visit.Type, closed))
            || path.Count(visit => ReferenceEquals(visit.Type.Definition, container) && visit.Size < size) > MaxGrowingRevisits)
        {
            yield break;
        }

        path.Add(new Visit(closed, size));
        try
        {
            foreach(var violation in StorageViolations(closed, container, closing, interner, route, path))
            {
                yield return violation;
            }
        }
        finally
        {
            path.RemoveAt(path.Count - 1);
        }
    }

    private static IEnumerable<Violation> StorageViolations(
        ConstructedType closed, ConcreteType container, TypeSubstitution closing, TypeInterner? interner, string route, List<Visit> path)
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
            foreach(var violation in Nested(argument, interner, nextRoute, path))
            {
                yield return violation;
            }
        }

        if(container.BaseType is { } openBase && closing.Apply(openBase, interner) is ConstructedType closedBase
            && !ReferenceEquals(openBase, closedBase))
        {
            var nextRoute = $"{route}, reached through the base of '{TypeDisplay.Mist(closed)}'";
            foreach(var violation in Nested(closedBase, interner, nextRoute, path))
            {
                yield return violation;
            }
        }
    }

    private static int ShapeSize(IMistType type)
    {
        return type switch
        {
            ConstructedType { Enclosing: { } enclosing } => 1 + ShapeSize(enclosing) + Declarations.Parts(type).Sum(ShapeSize),
            LiftedType { Value: TypePackValue pack } => 1 + pack.Elements.Sum(ShapeSize),
            _ => 1 + Declarations.Parts(type).Sum(ShapeSize),
        };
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

    private static IEnumerable<Violation> Nested(IMistType closed, TypeInterner? interner, string route, List<Visit> path)
    {
        return OwnedTypes.Unwrapped(closed) switch
        {
            ConstructedType construction => Violations(construction, TypeSubstitution.ForReceiver(construction), interner, route, path),
            UnionType union => union.Constituents.SelectMany(part => Nested(part, interner, route, path)),
            ITupleType tuple => tuple.ElementTypes.SelectMany(part => Nested(part, interner, route, path)),
            _ => [],
        };
    }

    private static ConstructedType Closed(ConcreteType container, TypeSubstitution closing, TypeInterner interner)
    {
        return interner.GetOrCreateConstructedType(container, container.TypeParametersList.ConvertAll(parameter => closing.Apply(parameter, interner)));
    }

    internal sealed record Violation(ConstructedType Container, string Slot, SubstructuralDiscipline Declared, SubstructuralDiscipline Held, string Reason);

    private readonly record struct Visit(ConstructedType Type, int Size);
}