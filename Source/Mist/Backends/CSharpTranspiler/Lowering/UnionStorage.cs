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
        return [.. UnionTypeKey.Ordered(union).GroupBy(member => UnionTypeKey.Of(member), StringComparer.Ordinal)
            .Select((members, index) => new Entry(members.First(), index + 1, [.. members]))];
    }

    public static bool Shared(UnionType union, IMistType constituent)
    {
        var key = UnionTypeKey.Of(constituent);
        return union.Constituents.Count(member => UnionTypeKey.Of(member) == key) > 1;
    }

    /// <summary>
    /// Which of the union's spellings of one type the constituent is, as a Standard type beside its CLR twin: zero for the first.
    /// Each is tested through an accessor of its own, because C# refuses a switch arm an earlier one on the same accessor covers.
    /// </summary>
    public static int SpellingIndex(UnionType union, IMistType constituent)
    {
        var key = UnionTypeKey.Of(constituent, keepsRoutedSlots: true);
        var spellings = union.Constituents.Where(member => UnionTypeKey.Of(member, keepsRoutedSlots: true) == key)
            .Select(UnionTypeKey.Spelling).Distinct(StringComparer.Ordinal).ToList();
        return Math.Max(0, spellings.IndexOf(UnionTypeKey.Spelling(constituent)));
    }

    public static bool DistinguishesPurity(UnionType union)
    {
        return Members(union).GroupBy(entry => UnionTypeKey.Of(entry.Member, keepsPurity: false), StringComparer.Ordinal)
            .Any(group => group.Skip(1).Any());
    }

    public static IReadOnlyList<Entry> AdmittedPurityVariants(UnionType union, IMistType tested)
    {
        return [.. Members(union).Where(entry => CanForgetPurity(entry.Member, tested))];
    }

    /// <summary>
    /// The other entries a test against a closing of an abstract reads. An object may implement several closings of one
    /// abstract and enters through the one its static type names, so the tag cannot answer the test and the object does
    /// (runtime-dependent-values Requirement 11.6). Closings of a value-routed abstract share one entry and have none.
    /// </summary>
    public static IReadOnlyList<Entry> SiblingClosings(UnionType union, IMistType tested)
    {
        if(AbstractFamily(tested) is not { } family)
        {
            return [];
        }

        var own = UnionTypeKey.Of(tested);
        return [.. Members(union).Where(entry => UnionTypeKey.Of(entry.Member) != own && AbstractFamily(entry.Member) == family)];
    }

    /// <summary>
    /// Whether a test against a closing that leaves a dependent slot open admits several of the union's entries, so that
    /// no entry's tag answers it and the object the union holds does (runtime-dependent-values Requirement 9.7).
    /// </summary>
    public static bool AsksObject(UnionType union, IMistType tested)
    {
        return BodyEmitter.Unaliased(TypeNameEmitter.Closed(tested)) is ConstructedType { Definition: MemberType definition } closing
            && closing.TypeArguments.Zip(definition.TypeParametersList).Any(pair => pair.Second.IsDependent && pair.First is UnknownType or UnknownValueType)
            && Members(union).Where(entry => entry.Constituents.Any(member => ConversionClassifier.AgreesUpToProof(closing, TypeNameEmitter.Closed(member)))).Skip(1).Any();
    }

    public static bool HasSiblingClosings(UnionType union)
    {
        return Members(union).Any(entry => SiblingClosings(union, entry.Member).Count > 0);
    }

    private static string? AbstractFamily(IMistType type)
    {
        if(BodyEmitter.Unaliased(TypeNameEmitter.Closed(type)) is not ConstructedType { Definition: AbstractType definition } closing
            || !definition.TypeParametersList.Any(parameter => parameter.IsDependent))
        {
            return null;
        }

        var arguments = closing.TypeArguments.Select((argument, ordinal) =>
            definition.TypeParametersList[ordinal].IsDependent ? "slot" : UnionTypeKey.Of(argument, keepsRoutedSlots: true));
        var enclosing = closing.Enclosing is { } outer ? UnionTypeKey.Of(outer, keepsRoutedSlots: true) : "";
        return $"{enclosing}+{UnionTypeKey.Of(definition)}<{string.Join(",", arguments)}>";
    }

    public static bool CanForgetPurity(IMistType source, IMistType target)
    {
        if(UnionTypeKey.Of(source) == UnionTypeKey.Of(target)
            || UnionTypeKey.Of(source, keepsPurity: false) != UnionTypeKey.Of(target, keepsPurity: false)
            || !ConversionClassifier.IsFree(source, target, interner: null))
        {
            return false;
        }

        using var unannotated = TypeNameEmitter.Oblivious();
        return TypeNameEmitter.EmitErased(source) == TypeNameEmitter.EmitErased(target);
    }
}