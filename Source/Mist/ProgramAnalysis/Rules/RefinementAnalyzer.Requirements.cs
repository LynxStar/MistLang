using Mist.ProgramAnalysis.Facts;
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
            FactState state, Expression value, IMistType target, Expression at, string? onConstraint = null,
            Expression? measured = null, Reading? reading = null, SlotMeeting? meeting = null, PlainEntry plain = PlainEntry.Factory)
        {
            reading ??= Reading.None;

            if(value.Type is ErrorType)
            {
                return;
            }

            if(SlotIdentity.Judge(state, value, target, factReading, budget, Met(meeting)) is { } unproven)
            {
                ReportClosing(unproven, at.Node, [value]);
                return;
            }

            NeedRefinement(state, value, target, at, onConstraint, measured, reading, plain);
        }

        private void NeedRefinement(
            FactState state, Expression value, IMistType target, Expression at, string? onConstraint, Expression? measured, Reading reading,
            PlainEntry plain, object? position = null)
        {
            var considered = Considered(target, value.Type, value);

            if(considered.Count == 0)
            {
                if(plain != PlainEntry.None && PlainConstituent.Present(value, target) is var (optional, payload))
                {
                    NeedRefinement(state, new ElementReadExpression(value.Node, payload), target, at, onConstraint, measured, reading, PlainEntry.Factory, optional);
                }
                else if(plain == PlainEntry.Conversion
                    && TupleEntry.Of(TupleEntry.Choices(context.Model.TypeInterner.Emitted.Unions, value, target), (element, slot) => Meets(state, element, slot, reading, measured: null)) is { } entry)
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
                && Requirement.OfType(target) is { Bounds.Length: > 0 } constrained)
            {
                Need(state, value, constrained, at, onConstraint, measured: measured, reading: reading);
                return;
            }

            Proof? proof = null;
            var reported = 0;
            for(var i = 0; i < considered.Count; i++)
            {
                var outcome = ProveRefinement(state, value, considered[i], reading, measured);
                if(outcome is Proven)
                {
                    EnterProven(state, value, target, considered, reading, measured, plain, position);
                    return;
                }

                if(i == 0 || (outcome is Exhausted && proof is not Exhausted))
                {
                    (proof, reported) = (outcome, i);
                }
            }

            var known = Known(state, value);

            var literal = LiteralValue.Of(value, held => state.TryGetValue(held, out var exact) ? exact.Literal : null);

            var decided = considered.All(constituent => Requirement.OfType(constituent) is not { Bounds.Length: > 0 });

            IMistType? spelled = null;
            if(decided
                ? RefinementDecision.Judge(value, target, known.Values, literal, known.Real, onConstraint is not null, matchLimit, plain, out spelled) is null
                : AnySatisfied(known, considered, value.Type, reading, measured, Length(state, measured), literal, value)
                    || PlainConstituent.Admits(target, value, plain, out spelled))
            {
                if(spelled is not null && value is ElementReadExpression && position is Expression optional)
                {
                    context.Refinements.EnterPresent(optional, spelled, target);
                }
                else if(spelled is not null)
                {
                    context.Refinements.Enter(position ?? value, spelled, target);
                }
                else
                {
                    EnterProven(state, value, target, considered, reading, measured, plain, position);
                }

                return;
            }

            if(LiteralPredicates.Applies(considered[reported]))
            {
                RefinementFindings.ReportLiteral(
                    context, value, considered[reported], DiagnosticSnapshot.Type(target), at,
                    Requirement.IsAnonymous(target) ? onConstraint : null, literal, matchLimit, proof);
            }
            else if(Requirement.OfType(considered[reported]) is { } required)
            {
                RefinementFindings.Report(
                    context, known.Values, value, Stated(Read(required, proving: false, reading), Length(state, measured)), DiagnosticSnapshot.Type(target), at,
                    onConstraint: Requirement.IsAnonymous(target) ? onConstraint : null, proof: proof);
            }
            else
            {
                RefinementFindings.ReportUnreadable(
                    context, value, considered[0], DiagnosticSnapshot.Type(target), at, Requirement.IsAnonymous(target) ? onConstraint : null);
            }
        }
    }
}