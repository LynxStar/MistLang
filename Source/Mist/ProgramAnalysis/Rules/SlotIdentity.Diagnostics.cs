using Mist.ProgramAnalysis.Facts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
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

        return result.Refinement is null ? NameValues(state, pair, refusal, result, fitting, constituent, via) : refusal;
    }

    private static UnprovenSlot NameValues(FactState state, Pair pair, UnprovenSlot refusal, SlotProof result, Fitting fitting, IMistType constituent, Expression? via)
    {
        var left = SingleValue(result.Left);
        var right = SingleValue(result.Right);
        var refuted = refusal.Proof as Refuted;
        var owner = fitting.TupleElement ?? (fitting.Written is { } sourceRead
            ? SingleValue(state.Results.GetValueOrDefault(sourceRead) ?? Terms.Read(sourceRead, state.Bindings)) : null);
        var sourceIsCallValue = pair.Nested && CallsOwn(fitting.Meeting, pair.Argument) is not null;
        var targetIsCallValue = pair.Nested && CallsOwn(fitting.Meeting, pair.Slot) is not null;
        var sourceRefinements = !sourceIsCallValue && targetIsCallValue ? NestedRefinementNames(fitting.Meeting, refusal.Source, constituent) : null;
        var targetRefinements = sourceIsCallValue && !targetIsCallValue ? NestedRefinementNames(fitting.Meeting, refusal.Target, fitting.Held) : null;
        var sourceSlots = CapturedSlots(state, refusal.Source, owner, sourceRefinements);
        var targetSlots = CapturedSlots(state, refusal.Target, owner: null, targetRefinements);
        var captures = sourceSlots.Values.Concat(targetSlots.Values).ToArray();
        var values = new[] { left, right }.OfType<Value>()
            .Concat(refuted?.FailingCase.Facts.SelectMany(fact => fact.Term.Variables) ?? [])
            .Concat(captures.Select(capture => capture.Value)).Distinct().ToArray();
        var names = HeldNames.ForSlot(state.Bindings, values, right,
            via is null ? [] : [RefinementFindings.Display(SlotReads.Read(via, pair.Read ?? pair.Parameter))]);
        var leftName = sourceRefinements?.GetValueOrDefault(pair.Argument) ?? Spelling(left, refusal.Left, names);
        var rightName = targetRefinements?.GetValueOrDefault(pair.Slot) ?? Spelling(right, refusal.Right, names);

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

        var ambiguous = captures.Concat(values.Select(value => new DisplayedCapture(value, value.DisplayName)))
            .GroupBy(capture => capture.WrittenName)
            .Where(group => group.Select(capture => capture.Value).Distinct().Skip(1).Any())
            .Select(group => group.Key).ToHashSet();

        return refusal with
        {
            Left = leftName,
            Right = rightName,
            SourceSpelling = TypeSpelling(refusal.Source, pair.Argument, (pair.Read ?? pair.Parameter).Ordinal, left, refusal.Left, leftName, sourceSlots, names, ambiguous, sourceRefinements),
            TargetSpelling = TypeSpelling(refusal.Target, pair.Slot, pair.Parameter.Ordinal, right, refusal.Right, rightName, targetSlots, names, ambiguous, targetRefinements),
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

    private static Dictionary<IMistType, string> NestedRefinementNames(SlotMeeting meeting, IMistType written, IMistType exact)
    {
        var callNames = new HashSet<string>();
        _ = TypeDisplay.Mist(exact, (closing, ordinal) =>
        {
            if(CallsOwn(meeting, closing.TypeArguments[ordinal]) is { } capture)
            {
                _ = callNames.Add(capture.Name);
            }

            return null;
        });

        var refinements = new Dictionary<IMistType, string>(ReferenceEqualityComparer.Instance);
        _ = TypeDisplay.Mist(written, (closing, ordinal) =>
        {
            var argument = closing.TypeArguments[ordinal];
            var name = argument is CapturedValue capture ? capture.WrittenName : TypeDisplay.Mist(argument);
            if(WrittenRefinement(meeting, argument) is { } refinement)
            {
                if(callNames.Contains(name))
                {
                    name = callNames.Contains(refinement) ? $"refinement of {refinement}" : refinement;
                }

                refinements[argument] = name;
            }

            return null;
        });

        return refinements;
    }

    private readonly record struct DisplayedCapture(Value Value, string WrittenName);

    private static Dictionary<(ConstructedType Closing, int Ordinal), DisplayedCapture> CapturedSlots(
        FactState state, IMistType type, Value? owner, IReadOnlyDictionary<IMistType, string>? refinements)
    {
        var slots = new Dictionary<(ConstructedType, int), DisplayedCapture>();
        _ = TypeDisplay.Mist(type, (closing, ordinal) =>
        {
            if(closing.TypeArguments[ordinal] is CapturedValue captured && refinements?.ContainsKey(captured) != true)
            {
                var held = owner is not null && ReferenceEquals(SlotReads.Plain(type), closing)
                    && closing.Definition is IHasTypeParameters declared
                    && declared.TypeParametersList.Find(parameter => parameter.Ordinal == ordinal) is { } parameter
                    ? SingleValue(SlotReads.Value(state, owner, parameter)) : null;
                if((held ?? state.Bindings.Get(captured.Capture)) is { } value)
                {
                    slots[(closing, ordinal)] = new DisplayedCapture(value, captured.WrittenName);
                }
            }

            return null;
        });

        return slots;
    }

    private static string? TypeSpelling(
        IMistType type, IMistType slot, int position, Value? compared, string written, string name,
        Dictionary<(ConstructedType Closing, int Ordinal), DisplayedCapture> slots, IReadOnlyDictionary<Value, string> names, IReadOnlySet<string> ambiguous,
        IReadOnlyDictionary<IMistType, string>? refinements)
    {
        var changed = false;
        var spelling = TypeDisplay.Mist(type, (closing, ordinal) =>
        {
            var argument = closing.TypeArguments[ordinal];
            var hasCapture = slots.TryGetValue((closing, ordinal), out var capture);
            if(written != name && ReferenceEquals(argument, slot)
                && (ordinal == position || !hasCapture || compared == capture.Value))
            {
                changed = true;
                return name;
            }

            if(refinements?.GetValueOrDefault(argument) is { } refinement)
            {
                changed = true;
                return refinement;
            }

            if(hasCapture && (capture.Value.DisplayName == capture.WrittenName || ambiguous.Contains(capture.WrittenName)))
            {
                var sibling = names.GetValueOrDefault(capture.Value) ?? capture.Value.DisplayName;
                if(sibling != capture.WrittenName)
                {
                    changed = true;
                    return sibling;
                }
            }

            return null;
        });

        return changed ? spelling : null;
    }
}