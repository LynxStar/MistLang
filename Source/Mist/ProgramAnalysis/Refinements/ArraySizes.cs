using System.Numerics;
using Mist.ProgramAnalysis.Facts;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Refinements;

/// <summary>
/// The size of an array or a span of an integral type its length's domain does not widen from -- a <c>uint</c>,
/// <c>long</c> or <c>ulong</c>, each of which the emitted <c>new T[n]</c> or <c>stackalloc T[n]</c> accepts once the
/// value is proven inside <c>int</c>'s range. A CLR array or span keeps its own length, so no slot stores the value,
/// and the size fills the length of <c>Array</c>, <c>Span</c> or <c>ReadOnlySpan</c> by what is provable about it
/// rather than by its type: it owes the domain primitive's range and the slot's contract (runtime-dependent-values
/// Requirement 4.2), as a size the domain widens from owes the contract alone. Every other slot is filled by its
/// value's type (<see cref="Rules.RefinementAnalyzer.DomainFinding"/>).
/// </summary>
internal static class ArraySizes
{
    private static readonly HashSet<string> Sized =
    [
        WellKnownTypes.Array.FullyQualifiedName, WellKnownTypes.Span.FullyQualifiedName, WellKnownTypes.ReadOnlySpan.FullyQualifiedName,
    ];

    public static bool Fills(TypeParameter slot, IMistType size)
    {
        return slot is { IsDependent: true, IsPack: false, DeclaringType.FullyQualifiedName: var declaring, Domain: { } domain }
            && Sized.Contains(declaring)
            && DependentDomains.Primitive(domain) is { } primitive && DependentDomains.KindOf(primitive) == DependentKind.Integral
            && DependentDomains.Primitive(size) is { } own && DependentDomains.KindOf(own) == DependentKind.Integral;
    }

    public static Requirement? Owed(TypeParameter slot, IMistType size)
    {
        if(!Fills(slot, size) || DependentDomains.Forwards(size, slot.Domain!)
            || IntegralTypes.Range(DependentDomains.Primitive(slot.Domain!)!) is not { Low: { } low, High: { } high })
        {
            return null;
        }

        var range = new Requirement(Admitted.Between((long)BigInteger.Clamp(low, long.MinValue, long.MaxValue), (long)BigInteger.Clamp(high, long.MinValue, long.MaxValue)), []);

        return InstanceSlotRead.Contract(slot) is { } contract && Requirement.OfType(contract) is { } own ? own.And(range) : range;
    }
}