using Mist.Common.Diagnostics;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Types;
using Storm.Runtime;

namespace Mist.ProgramAnalysis.Rules;

internal static class ClosedContainment
{
    public static void Judge(AnalysisContext context)
    {
        var owners = context.Types.ToHashSet(ReferenceEqualityComparer.Instance);
        var open = context.Model.TypeClosings.Where(closing => owners.Contains(closing.Definition));
        foreach(var (node, violation) in OpenViolations(open, context.Model.TypeInterner).Concat(FindViolations(context.Model.ClosedTypes, context.Model.TypeInterner)))
        {
            context.Report(
                ProgramAnalysisDiagnostics.FieldDisciplineContainment, node, [],
                new EnumValue(DisciplineAnalyzer.Display(violation.Declared)), DiagnosticSnapshot.Type(violation.Container),
                new EnumValue(DisciplineAnalyzer.Display(violation.Held)), new NameValue(violation.Slot), new NameValue(violation.Reason));
        }
    }

    internal static IEnumerable<(SyntaxNode Node, Violation Violation)> FindViolations(
        IEnumerable<ClosedTypeUse> uses, TypeInterner interner)
    {
        foreach(var use in uses)
        {
            if(use is { Type: ConstructedType closed, HoldsStorage: true })
            {
                foreach(var violation in StorageViolations(closed, TypeSubstitution.ForReceiver(closed), interner, use.Route))
                {
                    yield return (use.Node, violation);
                }
            }
        }
    }

    internal static IEnumerable<(SyntaxNode Node, Violation Violation)> OpenViolations(IEnumerable<TypeClosing> closings, TypeInterner interner)
    {
        var reported = new HashSet<(string Container, string Slot)>();
        foreach(var closing in closings)
        {
            if(interner.GetOrCreateConstructedType(closing.Definition, closing.Arguments, closing.Enclosing) is var type && !DeclarationClosings.IsClosed(type))
            {
                foreach(var violation in StorageViolations(type, TypeSubstitution.ForReceiver(type), interner, route: ""))
                {
                    if(reported.Add((DiagnosticSnapshot.Type(type).Identity, violation.Slot)))
                    {
                        yield return (closing.Node, violation);
                    }
                }
            }
        }
    }

    private static IEnumerable<Violation> StorageViolations(
        ConstructedType closed, TypeSubstitution closing, TypeInterner interner, string route)
    {
        if(closed.Definition is not ConcreteType { Modifiers.IsClrProjected: false } container)
        {
            yield break;
        }

        foreach(var slot in InstanceStorage.Of(container))
        {
            var openType = OwnedTypes.Unwrapped(slot.Type);
            var substitutedType = closing.Apply(openType, interner);
            if(ReferenceEquals(openType, substitutedType))
            {
                continue;
            }

            var held = OwnedTypes.DisciplineOf(substitutedType);
            if(DisciplineAnalyzer.Reason(OwnedTypes.Substructural(closed), held, OwnedTypes.UndroppedTuple(substitutedType)) is { } reason
                && NeedsClosingCheck(openType, container.Discipline))
            {
                yield return new Violation(closed, slot.Name, container.Discipline, held, reason + route);
            }
        }
    }

    private static bool MatchesConstruction(ConstructedType earlier, ConstructedType later, Func<IMistType, IMistType, bool> sameType)
    {
        return ReferenceEquals(earlier.Definition, later.Definition)
            && earlier.TypeArguments.Count == later.TypeArguments.Count
            && earlier.TypeArguments.Zip(later.TypeArguments).All(pair => RepeatsArgument(pair.First, pair.Second, sameType))
            && (earlier.Enclosing, later.Enclosing) switch
            {
                (null, null) => true,
                ({ } first, { } second) => MatchesConstruction(first, second, sameType),
                _ => false,
            };
    }

    internal static bool RepeatsArgument(IMistType earlier, IMistType later, Func<IMistType, IMistType, bool>? sameType = null)
    {
        return Embeds(earlier, later, sameType ?? ContextKeys.Same) && Observations(earlier).ToHashSet().SetEquals(Observations(later));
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

    private static bool Embeds(IMistType earlier, IMistType later, Func<IMistType, IMistType, bool> sameType)
    {
        if(sameType(earlier, later))
        {
            return true;
        }

        var sameTop = OwnedTypes.DisciplineOf(earlier) == OwnedTypes.DisciplineOf(later)
            && OwnedTypes.UndroppedTuple(earlier) == OwnedTypes.UndroppedTuple(later);
        if(sameTop && earlier is UnionType firstUnion && later is UnionType secondUnion)
        {
            return firstUnion.Constituents.All(part => secondUnion.Constituents.Any(candidate => Embeds(part, candidate, sameType)))
                && secondUnion.Constituents.All(part => firstUnion.Constituents.Any(candidate => Embeds(candidate, part, sameType)));
        }

        var matches = sameTop && (earlier, later) switch
        {
            (ConstructedType first, ConstructedType second) => MatchesConstruction(first, second, sameType),
            (ITupleType first, ITupleType second) => EmbedsSequence(first.ElementTypes, second.ElementTypes, sameType),
            (LiftedType { Value: TypePackValue first }, LiftedType { Value: TypePackValue second }) => EmbedsSequence(first.Elements, second.Elements, sameType),
            (FunctionType first, FunctionType second) => first.IsPure == second.IsPure && Embeds(first.ReturnType, second.ReturnType, sameType)
                && EmbedsSequence(first.ParameterTypes, second.ParameterTypes, sameType),
            _ => false,
        };

        return matches || Children(later).Any(part => Embeds(earlier, part, sameType));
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

    private static bool EmbedsSequence(IReadOnlyList<IMistType> earlier, IReadOnlyList<IMistType> later, Func<IMistType, IMistType, bool> sameType)
    {
        var index = 0;
        foreach(var part in later)
        {
            if(index < earlier.Count && Embeds(earlier[index], part, sameType))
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
            _ => DisciplineAnalyzer.Reason(container, OwnedTypes.DisciplineOf(openType), OwnedTypes.UndroppedTuple(openType)) is null,
        };
    }

    internal sealed record Violation(ConstructedType Container, string Slot, SubstructuralDiscipline Declared, SubstructuralDiscipline Held, string Reason);
}