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
        foreach(var (node, violation) in FindViolations(context.Model.ClosedTypes, context.Model.TypeInterner))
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
        var identities = new ClosingIdentity();
        var judged = uses.Where(use => use is { Type: ConstructedType, HoldsStorage: true })
            .Select(use => (Use: use, Violations: StorageViolations((ConstructedType)use.Type, TypeSubstitution.ForReceiver((ConstructedType)use.Type), interner, use.Route).ToList()))
            .ToList();
        var reported = judged.Where(item => !item.Use.Derived)
            .SelectMany(item => item.Violations.Select(violation => (identities.Of(item.Use.Type), violation.Slot)))
            .ToHashSet();
        foreach(var (use, violations) in judged)
        {
            var identity = identities.Of(use.Type);
            var earlier = use.Derived ? use.Forms.Select(identities.Of).Where(form => form != identity).ToList() : [];
            foreach(var violation in violations)
            {
                if(!use.Derived || (!earlier.Exists(form => reported.Contains((form, violation.Slot))) && reported.Add((identity, violation.Slot))))
                {
                    yield return (use.Node, violation);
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
            if(ViewsStorage(container, openType))
            {
                continue;
            }

            var substitutedType = closing.Apply(openType, interner);
            if(ReferenceEquals(openType, substitutedType))
            {
                continue;
            }

            var discipline = OwnedTypes.Substructural(closed);
            var projection = OwnedTypes.ProjectionOrigin(closed);
            if(DisciplineAnalyzer.FieldRefusal(discipline, substitutedType, projection) is { } refusal
                && NeedsClosingCheck(openType, container))
            {
                yield return new Violation(closed, slot.Name, discipline, refusal.Held, refusal.Reason + route);
            }
        }
    }

    /// <summary>
    /// A type nested in a projected class may read the array that class stores its elements in. The class keeps the
    /// obligation to drop them, provided no other assembly can build the nested type over an array of its own.
    /// </summary>
    internal static bool ViewsStorage(ConcreteType container, IMistType field)
    {
        return container.DeclaringType is ClassType { CopiedSlot: { } copied } && Indexability.ArrayElement(field) is { } element
            && TypeParameterOccurrences.Mentions(element, copied)
            && container.ConstructorsList.Count > 0 && container.ConstructorsList.TrueForAll(constructor => constructor.Modifiers.Accessibility != Accessibility.Public);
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

    internal static IEnumerable<IMistType> Children(IMistType type)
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

    private static bool NeedsClosingCheck(IMistType openType, ConcreteType container)
    {
        return (container.Discipline == SubstructuralDiscipline.None || DisciplineAnalyzer.UnconstrainedStorage(openType) is null)
            && DisciplineAnalyzer.FieldRefusal(container.Discipline, openType, OwnedTypes.ProjectionOrigin(container)) is null;
    }

    internal sealed record Violation(ConstructedType Container, string Slot, SubstructuralDiscipline Declared, SubstructuralDiscipline Held, string Reason);
}