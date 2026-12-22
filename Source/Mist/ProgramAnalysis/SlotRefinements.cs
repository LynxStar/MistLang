using System.Numerics;
using Mist.ProgramAnalysis.Facts;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis;

/// <summary>
/// What Stage 5 hands the backend with the model: the refinement each capture stands for where it is declared,
/// which is where the test, creation or type argument that wrote it runs (runtime-dependent-values design,
/// <em>Testing against a closing</em>), and what a refinement slot argument's predicate admits. The backend
/// emits a test's slot check from it and works out no fact itself. Each answer lies inside the slot's domain,
/// with an end the domain already imposes left open unless the answer there is one value, which a bool slot can only
/// be compared with. A capture whose body was never solved has nothing kept,
/// and the backend refuses to guess one. Beside them, the unrefined constituent an unproven value enters a union as,
/// where C# would convert the value to a refined one.
/// </summary>
internal sealed class SlotRefinements
{
    private readonly Dictionary<SlotCapture, IntegralSet> kept = new(ReferenceEqualityComparer.Instance);

    private readonly Dictionary<object, (IMistType Constituent, IMistType Slot)> entered = new(ReferenceEqualityComparer.Instance);

    public void Enter(object position, IMistType constituent, IMistType slot)
    {
        entered[position] = (constituent, slot);
    }

    public (IMistType Constituent, IMistType Slot)? EnteredAs(object position)
    {
        return entered.TryGetValue(position, out var entry) ? entry : null;
    }

    public void Keep(SlotCapture capture, IntegralSet values)
    {
        kept[capture] = kept.TryGetValue(capture, out var earlier) ? earlier.Or(values) : values;
    }

    public IntegralSet? Of(IMistType argument, TypeParameter slot)
    {
        var values = argument switch
        {
            CapturedValue captured => kept.GetValueOrDefault(captured.Capture),
            RefinementArgument refinement => SlotReads.Refinement(FactState.Empty, refinement) is { } admitted ? IntegralSet.Of(admitted) : null,
            _ => null,
        };

        return values is not null && Domain(slot) is { } domain ? Within(values, domain) : null;
    }

    public static IntegralInterval? Domain(IMistType slot)
    {
        if(IntegralTypes.Range(slot) is { } range)
        {
            return range;
        }

        return slot is TypeParameter { Domain: { } domain } && DependentDomains.Primitive(domain) is { } primitive
            && DependentDomains.KindOf(primitive) == DependentKind.Bool
                ? new IntegralInterval(BigInteger.Zero, BigInteger.One)
                : null;
    }

    private static IntegralSet Within(IntegralSet values, IntegralInterval domain)
    {
        return new IntegralSet(values.And(new IntegralSet([domain])).Intervals.Select(interval => interval.Low is { } low && low == interval.High
            ? interval
            : new IntegralInterval(interval.Low == domain.Low ? null : interval.Low, interval.High == domain.High ? null : interval.High)));
    }
}