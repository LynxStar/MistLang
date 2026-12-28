using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Rules;

internal sealed partial class RefinementAnalyzer
{
    private sealed partial class Proving
    {
        private void Need(
            ref ProofReplay replay, FactState state, Expression value, IMistType target, Expression at, string? onConstraint = null,
            Expression? measured = null, Reading? reading = null, SlotMeeting? meeting = null, PlainEntry plain = PlainEntry.Factory)
        {
            reading ??= Reading.None;

            if(value.Type is ErrorType)
            {
                return;
            }

            if(SlotIdentity.Judge(state, value, target, factReading, budget, Met(replay, meeting)) is { } unproven)
            {
                ReportClosing(ref replay, unproven, at.Node, [value]);
                return;
            }

            NeedRefinement(state, value, target, at, onConstraint, measured, reading, plain);
        }

        private void NeedRefinement(
            FactState state, Expression value, IMistType target, Expression at, string? onConstraint, Expression? measured, Reading reading,
            PlainEntry plain, object? position = null, bool stored = false)
        {
            var representation = context.Model.TypeInterner.Emitted.Unions;
            var destination = RefinementDestination.Bind(value, target, representation);
            if(destination.Candidates.Count == 0)
            {
                if(plain != PlainEntry.None && PlainConstituent.Present(value, target) is var (optional, payload))
                {
                    NeedRefinement(state, new ElementReadExpression(value.Node, payload), target, at, onConstraint, measured, reading, PlainEntry.Factory, optional);
                }
                else if(plain == PlainEntry.Conversion
                    && TupleEntry.Of(TupleEntry.Choices(representation, value, target, destination.Conversion), (element, slot) => Meets(state, element, slot, reading, measured: null)) is { } entry)
                {
                    if(entry.Constituent is { } entered)
                    {
                        context.Refinements.Enter(position ?? value, entered, target);
                    }
                    else
                    {
                        RefinementFindings.ReportUnreadable(context, value, entry.Refused, DiagnosticSnapshot.Type(target), at, onConstraint: null);
                    }
                }

                return;
            }

            if(onConstraint is not null && Requirement.IsAnonymous(target) && !LiteralPredicates.Applies(target)
                && destination.Candidates[0].Required is { Bounds.Length: > 0 } constrained)
            {
                Need(state, value, constrained, at, onConstraint, measured: measured, reading: reading);
                return;
            }

            var choice = Choose(state, value, destination, reading, measured, plain, stored);

            if(choice.Spelled is { } spelled)
            {
                if(value is ElementReadExpression && position is Expression optional)
                {
                    context.Refinements.EnterPresent(optional, spelled, target);
                }
                else
                {
                    context.Refinements.Enter(position ?? value, spelled, target);
                }
            }

            if(choice.Failure is not { Candidate: var failed } failure)
            {
                return;
            }

            var shown = DiagnosticSnapshot.Type(choice.StoredTarget ?? target);
            var constraint = Requirement.IsAnonymous(target) ? onConstraint : null;
            if(LiteralPredicates.Applies(failed.Type))
            {
                RefinementFindings.ReportLiteral(context, value, failed.Type, shown, at, constraint, failure.Violation, failure.Proof);
            }
            else if(failed.Required is { } required)
            {
                RefinementFindings.Report(
                    context, failure.Known, value, Stated(Read(required, proving: false, reading), Length(state, measured)), shown, at,
                    onConstraint: constraint, proof: failure.Proof);
            }
            else
            {
                RefinementFindings.ReportUnreadable(context, value, choice.StoredTarget ?? destination.Candidates[0].Type, shown, at, constraint);
            }
        }

        private RefinementChoice Choose(
            FactState state, Expression value, RefinementDestination destination, Reading reading, Expression? measured, PlainEntry plain, bool stored)
        {
            var known = Known(state, value);
            var literal = LiteralValue.Of(value, held => state.TryGetValue(held, out var exact) ? exact.Literal : null);
            return RefinementDecision.Choose(destination, known.Values, literal, known.Real, matchLimit, plain,
                candidate => ProveRefinement(state, value, candidate, reading, measured),
                required => Satisfied(known, Read(required, proving: true, reading), measured, Length(state, measured)), stored);
        }

        private bool Meets(FactState state, Expression value, IMistType constituent, Reading reading, Expression? measured)
        {
            var slot = RefinementDestination.ForCandidate(value, constituent);
            return Choose(state, value, slot, reading, measured, PlainEntry.None, stored: false).Failure is null;
        }
    }
}