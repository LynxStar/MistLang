using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class UnionCarrierEmitter
{
    /// <summary>
    /// Several Mist unions share a carrier, as <c>Adult | string</c> and <c>int | string</c> do, and only one of them
    /// may be within a wider union. The one the carrier is emitted from answers first; another answers only where every
    /// pair that converts does so alike, because C# takes one operator per pair of carriers.
    /// </summary>
    private static (UnionType Narrow, UnionType Wide, List<string> Arms)? Widening(UnionCarriers.Carrier source, UnionCarriers.Carrier destination)
    {
        if(WideningArms(destination.Name, source.Union, destination.Union, UnionStorage.Members(destination.Union)) is { } own)
        {
            return (source.Union, destination.Union, own);
        }

        if(source.Spelled.Count == 1 && destination.Spelled.Count == 1)
        {
            return null;
        }

        var spelled = source.Spelled.SelectMany(narrow => destination.Spelled.Select(wide =>
                (Narrow: narrow, Wide: wide, Arms: WideningArms(destination.Name, narrow, wide, Entries(destination, wide)))))
            .Where(pair => pair.Arms is not null).DistinctBy(pair => string.Concat(pair.Arms!), StringComparer.Ordinal).ToList();
        return spelled is [var only] ? (only.Narrow, only.Wide, only.Arms!) : null;
    }

    private static IReadOnlyList<UnionStorage.Entry> Entries(UnionCarriers.Carrier carrier, UnionType spelled)
    {
        var tags = UnionStorage.Members(carrier.Union).ToDictionary(entry => UnionCarrierNames.ConstituentName(entry.Member, carrier.Union), entry => entry.Tag, StringComparer.Ordinal);
        return [.. UnionStorage.Members(spelled).Select(entry => entry with { Tag = tags[UnionCarrierNames.ConstituentName(entry.Member, spelled)] })];
    }
}