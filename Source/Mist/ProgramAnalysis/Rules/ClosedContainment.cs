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
/// Stop at <see cref="Depth"/> constructions: polymorphic recursion produces fresh identities indefinitely.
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
                TypeAlias { AliasedType: { } aliased } => Nested(closing.Closing.Apply(aliased, interner), interner, route: "", visited: []),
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
        foreach(var violation in Violations(closed, closing, interner, route: "", visited: []))
        {
            yield return violation;
        }
    }

    private static IEnumerable<Violation> Violations(
        ConstructedType closed, TypeSubstitution closing, TypeInterner? interner, string route, HashSet<IMistType> visited)
    {
        if(closed.Definition is not ConcreteType container)
        {
            yield break;
        }

        foreach(var slot in InstanceStorage.Of(container))
        {
            var openType = OwnedTypes.Unwrapped(slot.Type);
            switch(openType)
            {
                case TypeParameter parameter when container.TypeParametersList.Contains(parameter) && DisciplineAnalyzer.Constrained(parameter) is null:
                case UnionType union when DisciplineAnalyzer.Reason(container.Discipline, OwnedTypes.DisciplineOf(union), OwnedTypes.UndroppedTuple(union)) is null:
                    var argument = closing.Apply(openType, interner);
                    var held = argument is TypeParameter forwarded
                        ? DisciplineAnalyzer.Constrained(forwarded) ?? SubstructuralDiscipline.None
                        : OwnedTypes.DisciplineOf(argument);
                    var undroppedTuple = openType is UnionType && OwnedTypes.UndroppedTuple(argument);

                    if(DisciplineAnalyzer.Reason(OwnedTypes.Substructural(closed), held, undroppedTuple) is { } reason)
                    {
                        yield return new Violation(closed, slot.Name, container.Discipline, held, reason + route);
                    }

                    break;

                case var _ when slot.Type is ConstructedType through && Mentions(through, container.TypeParametersList):
                    var nextRoute = $"{route}, reached from '{TypeDisplay.Mist(closed)}' through field '{slot.Name}'";
                    foreach(var violation in Nested(closing.Apply(through, interner), interner, nextRoute, visited))
                    {
                        yield return violation;
                    }

                    break;
            }
        }
    }

    private static IEnumerable<Violation> Nested(IMistType closed, TypeInterner? interner, string route, HashSet<IMistType> visited)
    {
        return closed is ConstructedType construction && visited.Count < Depth && visited.Add(construction)
            ? Violations(construction, TypeSubstitution.ForReceiver(construction), interner, route, visited)
            : [];
    }

    private static ConstructedType Closed(ConcreteType container, TypeSubstitution closing, TypeInterner interner)
    {
        return interner.GetOrCreateConstructedType(container, container.TypeParametersList.ConvertAll(parameter => closing.Apply(parameter, interner)));
    }

    private static bool Mentions(IMistType type, IReadOnlyList<TypeParameter> parameters)
    {
        return type switch
        {
            TypeParameter parameter => parameters.Contains(parameter),
            UnionType union => union.Constituents.Any(part => Mentions(part, parameters)),
            ConstructedType constructed => constructed.TypeArguments.Any(argument => Mentions(argument, parameters))
                || (constructed.Enclosing is { } enclosing && Mentions(enclosing, parameters)),
            _ => false,
        };
    }

    internal sealed record Violation(ConstructedType Container, string Slot, SubstructuralDiscipline Declared, SubstructuralDiscipline Held, string Reason);
}