using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

internal static class UnionStorage
{
    internal sealed record Entry(IMistType Member, int Tag, IReadOnlyList<IMistType> Constituents);

    public static IReadOnlyList<Entry> Members(UnionType union)
    {
        return [.. union.Constituents.GroupBy(member => UnionTypeKey.Of(member), StringComparer.Ordinal)
            .Select((members, index) => new Entry(members.First(), index + 1, [.. members]))];
    }

    public static bool Shared(UnionType union, IMistType constituent)
    {
        var key = UnionTypeKey.Of(constituent);
        return union.Constituents.Count(member => UnionTypeKey.Of(member) == key) > 1;
    }

    public static bool DistinguishesPurity(UnionType union)
    {
        return Members(union).GroupBy(entry => UnionTypeKey.Of(entry.Member, keepsPurity: false), StringComparer.Ordinal)
            .Any(group => group.Skip(1).Any());
    }

    public static IReadOnlyList<Entry> AdmittedPurityVariants(UnionType union, IMistType tested)
    {
        var key = UnionTypeKey.Of(tested);
        var shape = UnionTypeKey.Of(tested, keepsPurity: false);
        using var unannotated = TypeNameEmitter.Oblivious();
        return [.. Members(union).Where(entry => UnionTypeKey.Of(entry.Member) != key
            && UnionTypeKey.Of(entry.Member, keepsPurity: false) == shape
            && ConversionClassifier.IsFree(entry.Member, tested, interner: null)
            && TypeNameEmitter.EmitErased(entry.Member) == TypeNameEmitter.EmitErased(tested))];
    }
}