using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Rules;

/// <summary>
/// A value converted into a closing of an abstract holds one of its object's closings of that abstract
/// (runtime-dependent-values Requirement 11), so the fit is proven for the closing the conversion keeps, chosen
/// among those <see cref="ConversionClassifier.IntoAbstract"/> lists. A slot the source's declaration fills with its
/// own dependent parameter is read through the source's own holder. Where the target names a capture standing for
/// its refinement, the closings that refinement admits are counted and exactly one must fit; a source whose exact
/// class is not known converts only where that refinement holds one value. A value held as a closing of the same
/// abstract never widens: the target's refinement, as written, lies inside the source's, and only then is the
/// source's slot proven inside the target's.
/// </summary>
internal static partial class SlotIdentity
{
    private static UnprovenSlot? Abstract(ref FactState state, AbstractConversion into, IMistType constituent, Fitting fitting)
    {
        switch(into.Kind)
        {
            case AbstractConversionKind.Ambiguous:
                return Refusal(state, UnprovenKind.Ambiguous, constituent, fitting) with { Closings = [.. into.Closings.Select(each => each.Closing)] };

            case AbstractConversionKind.NeedsExactClass:
                return Refusal(state, UnprovenKind.NeedsExactClass, into.Target.Definition, fitting);

            case AbstractConversionKind.Same:
                return Widened(state, into, fitting) is { } suggestion
                    ? Refusal(state, UnprovenKind.Widens, constituent, fitting) with { Suggestion = suggestion }
                    : Fit(ref state, into.Closings[0].Closing, into.Target, open: null, constituent, fitting);
        }

        if(into.Closings.Count == 0)
        {
            return SlotReads.Closing(fitting.Held, into.Target.Definition) is { } reaching && reaching.TypeArguments.Count == into.Target.TypeArguments.Count
                ? Fit(ref state, reaching, into.Target, open: null, constituent, fitting)
                : null;
        }

        var candidates = into.Closings;

        if(into.Kind == AbstractConversionKind.Counted && !NamesOneValue(state, into.Target, fitting.Meeting))
        {
            if(!into.Exact)
            {
                return Refusal(state, UnprovenKind.NeedsExactClass, into.Target.Definition, fitting);
            }

            var kept = state;
            var admitted = candidates.Where(each => Admitted(kept, each.Closing, into.Target)).ToList();

            if(admitted.Count > 1)
            {
                return Refusal(state, UnprovenKind.Ambiguous, constituent, fitting) with { Closings = [.. admitted.Select(each => each.Closing)] };
            }

            candidates = admitted.Count == 0 ? [candidates[0]] : admitted;
        }

        var failures = new List<UnprovenSlot>();

        foreach(var candidate in candidates)
        {
            var trial = state;

            if(Fit(ref trial, candidate.Closing, into.Target, candidate.Open, constituent, fitting) is not { } unproven)
            {
                state = trial;
                return null;
            }

            failures.Add(unproven);
        }

        return failures[0];
    }

    private static bool OwesAbstract(IMistType source, ConstructedType closing, AbstractConversion into)
    {
        if(into.Kind != AbstractConversionKind.Fits)
        {
            return true;
        }

        return into.Closings.Count == 0
            ? SlotReads.Closing(source, closing.Definition) is { } reaching && reaching.TypeArguments.Count == closing.TypeArguments.Count && Pairs(reaching, closing).Any()
            : into.Closings.Count > 1 || Pairs(into.Closings[0].Closing, closing).Any();
    }

    private static UnprovenSlot Refusal(FactState state, UnprovenKind kind, IMistType target, Fitting fitting)
    {
        return new UnprovenSlot(Spelled(state, fitting.Held), target, "", "") { Kind = kind };
    }

    private static TypeParameter? OwnSlot(ConstructedType? open, int ordinal)
    {
        return open is not null && ordinal < open.TypeArguments.Count
            && open.TypeArguments[ordinal] is TypeParameter { IsDependent: true, IsPack: false, DeclaringType: ClassType or StructType } own
                ? own
                : null;
    }

    private static IEnumerable<TypeParameter> DependentSlots(ConstructedType closing)
    {
        return ((IHasTypeParameters)closing.Definition).TypeParametersList
            .Where(parameter => parameter is { IsDependent: true, IsPack: false } && parameter.Ordinal < closing.TypeArguments.Count);
    }

    private static bool NamesOneValue(FactState state, ConstructedType target, SlotMeeting meeting)
    {
        return DependentSlots(target).All(parameter => target.TypeArguments[parameter.Ordinal] switch
        {
            CapturedValue captured => meeting.IsExact(captured) || meeting.OneValue(captured) || SlotReads.Known(state, captured) is not null,
            var slot => SlotReads.StandsForOneValue(slot),
        });
    }

    private static bool Admitted(FactState state, ConstructedType closing, ConstructedType target)
    {
        return DependentSlots(target).All(parameter =>
            closing.TypeArguments[parameter.Ordinal] is not LiftedType lifted
            || SlotReads.Constant(lifted) is not { } constant
            || constant < long.MinValue || constant > long.MaxValue
            || Admits(state, target.TypeArguments[parameter.Ordinal], parameter).Contains((long)constant));
    }

    private static string? Widened(FactState state, AbstractConversion into, Fitting fitting)
    {
        var source = into.Closings[0].Closing;
        var target = into.Target;
        var meeting = fitting.Meeting;

        foreach(var parameter in DependentSlots(target))
        {
            var (argument, slot) = (source.TypeArguments[parameter.Ordinal], target.TypeArguments[parameter.Ordinal]);

            if(Same(argument, slot) || SlotReads.StandsForOneValue(slot)
                || (slot is CapturedValue captured && (meeting.IsExact(captured) || meeting.OneValue(captured) || SlotReads.Known(state, captured) is not null
                    || ReceiverRead(state, captured, fitting.Written, parameter.Ordinal) is not null)))
            {
                continue;
            }

            var wanted = Admits(state, slot, parameter);
            var widens = argument is LiftedType or CapturedValue or UnknownType or UnknownValueType
                ? !wanted.IsSubsetOf(Admits(state, argument, parameter))
                : wanted.Intervals is not [var only] || only.Low != only.High;

            if(widens)
            {
                return Suggestion(target);
            }
        }

        return null;
    }

    private static string Suggestion(ConstructedType target)
    {
        var definition = (IHasTypeParameters)target.Definition;
        var parameters = new List<string>();
        var arguments = new List<string>();

        foreach(var parameter in definition.TypeParametersList)
        {
            var argument = parameter.Ordinal < target.TypeArguments.Count ? target.TypeArguments[parameter.Ordinal] : parameter;

            if(parameter is not { IsDependent: true, IsPack: false })
            {
                arguments.Add(TypeDisplay.Mist(argument));
                continue;
            }

            var domain = argument switch
            {
                RefinementArgument refinement => TypeDisplay.Mist(refinement.Refinement),
                CapturedValue captured => TypeDisplay.Mist(captured.Capture.Type),
                _ => TypeDisplay.Mist(parameter.Domain ?? argument),
            };
            parameters.Add($"{parameter.Name}:{domain}");
            arguments.Add(parameter.Name);
        }

        var name = target.Definition.Name;
        var arity = name.IndexOf('<', StringComparison.Ordinal);
        return $"void Use<{string.Join(", ", parameters)}>({(arity < 0 ? name : name[..arity])}<{string.Join(", ", arguments)}> s)";
    }
}