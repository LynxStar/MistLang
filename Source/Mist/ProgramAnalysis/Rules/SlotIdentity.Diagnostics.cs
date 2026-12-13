using Mist.ProgramAnalysis.Facts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Rules;

internal static partial class SlotIdentity
{
    private static UnprovenSlot Explain(
        FactState state, Pair pair, IMistType constituent, ConstructedType closing, Fitting fitting, Expression? via, SlotProof result)
    {
        var meeting = fitting.Meeting;
        var left = Shown(state, pair.Argument, pair.Parameter, via);
        var right = meeting.ReadReceiverSlot(pair.Slot) is { } own ? RefinementFindings.Display(own) : Shown(state, pair.Slot, pair.Parameter, null);
        // A stamped value has no ordering in the flow facts, so the chain's failing case would describe one it does not have.
        var proof = SlotReads.IsStamped(pair.Parameter) ? null : result.Proof;
        var refusal = new UnprovenSlot(Spelled(state, fitting.Held), Spelled(state, constituent), left, right, proof, result.Refinement)
        {
            Holding = Holding(pair, meeting, closing),
        };

        return result.Refinement is null ? NameValues(state, pair, refusal, result, via) : refusal;
    }

    private static UnprovenSlot NameValues(FactState state, Pair pair, UnprovenSlot refusal, SlotProof result, Expression? via)
    {
        var left = SingleValue(result.Left);
        var right = SingleValue(result.Right);
        var refuted = refusal.Proof as Refuted;
        var values = new[] { left, right }.OfType<Value>()
            .Concat(refuted?.FailingCase.Facts.SelectMany(fact => fact.Term.Variables) ?? []).Distinct().ToArray();
        var names = HeldNames.ForSlot(state.Bindings, values, right,
            via is null ? [] : [RefinementFindings.Display(SlotReads.Read(via, pair.Read ?? pair.Parameter))]);
        var leftName = Spelling(left, refusal.Left, names);
        var rightName = Spelling(right, refusal.Right, names);

        if(leftName == rightName)
        {
            leftName = left is null ? leftName : names.GetValueOrDefault(left) ?? left.DisplayName;
            rightName = right is null ? rightName : names.GetValueOrDefault(right) ?? right.DisplayName;
        }

        if(leftName == rightName && refusal.Holding is { } holding)
        {
            if(holding.Returned)
            {
                rightName = holding.Refinement == leftName ? $"refinement of {rightName}" : holding.Refinement;
            }
            else
            {
                leftName = holding.Refinement == rightName ? $"refinement of {leftName}" : holding.Refinement;
            }
        }

        if(leftName == rightName)
        {
            leftName = $"held value of {leftName}";
        }

        return refusal with
        {
            Left = leftName,
            Right = rightName,
            SourceSpelling = TypeSpelling(refusal.Source, pair.Argument, refusal.Left, leftName),
            TargetSpelling = TypeSpelling(refusal.Target, pair.Slot, refusal.Right, rightName),
            Proof = refuted is not null && names.Count > 0 ? refuted with { Names = names } : refusal.Proof,
        };
    }

    private static Value? SingleValue(Term? term)
    {
        return term is { Constant.IsZero: true, Variables: [var value] } && term.Multipliers[0].IsOne ? value : null;
    }

    private static string Spelling(Value? value, string written, IReadOnlyDictionary<Value, string> names)
    {
        return value?.DisplayName == written ? names.GetValueOrDefault(value) ?? written : written;
    }

    private static string? TypeSpelling(IMistType type, IMistType slot, string written, string name)
    {
        return written == name ? null : TypeDisplay.Mist(type, argument => ReferenceEquals(argument, slot) ? name : null);
    }
}