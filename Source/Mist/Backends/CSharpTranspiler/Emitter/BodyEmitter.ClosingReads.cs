using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramModel;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;

namespace Mist.Backends.CSharpTranspiler.Emitter;

/// <summary>
/// C# reads a property once however many arms or alternatives test it, but it cannot see that two reads through
/// <see cref="ClosingProperties"/>' indexer are one member. Patterns that repeat such a read are therefore tested through
/// <see cref="SwitchObservations"/>, whose cells are declared in the tested expression itself: an <c>is var</c> always
/// matches, so C# has them assigned in every arm, and no position that takes only an expression is lost.
/// </summary>
internal static partial class BodyEmitter
{
    private static bool RepeatsClosingRead(IEnumerable<Pattern> patterns)
    {
        var reading = patterns.SelectMany(SlotBases.WithRefinements).Where(node => node is PropertyPattern { Subpatterns.Count: > 0 } or ListPattern).ToList();
        return reading.Count > 1 && reading.Exists(ReadsClosingProperty);
    }

    private static IMistType ObservedSubject(IMistType type)
    {
        return OptionalUnion.InnerType(type) is { } inner && TypeNameEmitter.IsReferenceKind(inner) ? inner : type;
    }

    private static ObservedStorage? ObserveClosingArms(SwitchExpression choice, DiagnosticBag diagnostics)
    {
        var arms = PackTuplePatterns.Reached(choice.Arms).ToList();
        if(!RepeatsClosingRead(arms.Select(arm => arm.Pattern)))
        {
            return null;
        }

        var observations = new SwitchObservations(narrows: true);
        var decisions = new Dictionary<SwitchArm, SwitchObservations.Decision>(ReferenceEqualityComparer.Instance);
        foreach(var arm in arms)
        {
            if(observations.Plan(arm, ObservedSubject(choice.Scrutinee.Type), RequiredArmBindings(arm, LifetimeLowering.Active).Materialized) is not { } decision)
            {
                return null;
            }

            decisions.Add(arm, decision);
        }

        var held = TemporaryName();
        var tested = new CSharpWriter();
        EmitScrutinee(choice.Scrutinee, RelationalPrecedence + 1, tested, diagnostics);
        return new ObservedStorage(held, $"{tested} is var {held} && {observations.Cells()}", decisions);
    }

    private static bool EmitObservedAlternatives(Pattern pattern, List<HoistedTest>? hoisted, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(hoisted is null || matchedSubject is not { } subject || pattern is not (ConjunctionPattern or DisjunctionPattern or NegatedPattern)
            || !RepeatsClosingRead([pattern]) || DeclaredArmBindings(BodyWalker.DescendantsAndSelf(pattern)).Any())
        {
            return false;
        }

        var observations = new SwitchObservations(narrows: true);
        if(observations.Plan(pattern, ObservedSubject(subject)) is not { } decision)
        {
            return false;
        }

        var held = TemporaryName();
        writer.Append($"var {held}");
        hoisted.Add(new HoistedTest($"({observations.Cells()} && {SwitchObservations.Render(decision, held, diagnostics)})", ReadsSlot: true));
        return true;
    }

    private sealed record ObservedStorage(string Location, string Reads, Dictionary<SwitchArm, SwitchObservations.Decision> Arms)
        : PatternStorage(Location, Reads);
}