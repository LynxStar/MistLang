using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Rules;

internal static partial class SlotIdentity
{
    private readonly record struct TupleElement(IMistType Source, IMistType Target, FitSite SourceSite, FitSite TargetSite);

    // A tuple value's elements are known by type. Each slot must fit in both directions under runtime-dependent-values Requirement 2.8.
    private static (ITupleType Source, ITupleType Target)? Entered(IMistType source, IMistType target, IMistType constituent)
    {
        return SlotReads.Plain(target) is UnionType union && ConversionClassifier.Normalized(source, null) is ITupleType tuple
            && ConversionClassifier.EnteredTuple(tuple, union) is { } expected && ReferenceEquals(expected, ConversionClassifier.Normalized(constituent, null))
                ? (tuple, expected)
                : null;
    }

    private static IEnumerable<TupleElement> Elements(ITupleType tuple, ITupleType expected, FitSite source = default, FitSite target = default)
    {
        foreach(var (index, (first, second)) in tuple.ElementTypes.Zip(expected.ElementTypes).Index())
        {
            var sourceSite = ElementSite(source, index);
            var targetSite = ElementSite(target, index);

            if((ConversionClassifier.Normalized(first, null), ConversionClassifier.Normalized(second, null)) is (ITupleType inner, ITupleType outer))
            {
                foreach(var element in Elements(inner, outer, sourceSite, targetSite))
                {
                    yield return element;
                }
            }
            else if(!ConversionRelation.IsWithin(first, second))
            {
                yield return new TupleElement(first, second, sourceSite, targetSite);
            }
        }
    }

    private static FitSite ElementSite(FitSite site, int index)
    {
        var declared = site.Declared is { } type && ConversionClassifier.Normalized(SlotReads.Receiving(type), null) is ITupleType tuple
            && index < tuple.ElementTypes.Count ? tuple.ElementTypes[index] : null;

        return site with { Declared = declared };
    }

    private static UnprovenSlot? Unwidened(FactState state, TupleElement element, Fitting fitting)
    {
        var forward = fitting with { Written = null, SourceSite = element.SourceSite, TargetSite = element.TargetSite };
        if(Judge(state, element.Source, element.Target, through: null, forward) is { } unfit)
        {
            return unfit;
        }

        var back = forward with
        {
            SourceSite = forward.TargetSite,
            TargetSite = forward.SourceSite,
            Meeting = SlotMeeting.Fit with { Values = fitting.Meeting.Values, WrittenRefusals = fitting.Meeting.WrittenRefusals },
        };

        return Judge(state, element.Target, element.Source, through: null, back) is { } wider
            ? wider with { Source = wider.Target, Target = wider.Source, Left = wider.Right, Right = wider.Left, Proof = null, Refinement = null, Holding = null }
            : null;
    }
}