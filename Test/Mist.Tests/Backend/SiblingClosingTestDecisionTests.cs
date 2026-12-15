using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Generated;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "1")]
public sealed class SiblingClosingTestDecisionTests
{
    private readonly HandBuiltSlots slots = new();
    private readonly AbstractType sized;
    private readonly ConstructedType one;
    private readonly ConstructedType two;

    public SiblingClosingTestDecisionTests()
    {
        sized = (AbstractType)HandBuiltSlots.Generic(Abstract("ISized<>"), "N", slots.Int);
        one = slots.Closed(sized, slots.Literal(1));
        two = slots.Closed(sized, slots.Literal(2));
    }

    [Fact]
    public void ATestAgainstAnAbstractsClosingReadsItsOtherClosingsEntries()
    {
        var three = slots.Closed(sized, slots.Literal(3));
        var union = new UnionType([one, two, slots.Int, three]);

        Assert.Equal([two, three], Siblings(union, one));
        Assert.Equal([one, three], Siblings(union, two));
        Assert.Equal([one, two], Siblings(union, three));
        Assert.Empty(Siblings(union, slots.Int));
        Assert.True(UnionStorage.HasSiblingClosings(union));
    }

    [Fact]
    public void AnAliasedClosingIsStillASibling()
    {
        var alias = new TypeAlias("Pair", "Probe", new Scope(null), null, new TypeAliasDeclarationNode()) { AliasedType = two };

        Assert.Equal([alias], Siblings(new UnionType([one, alias]), one));
    }

    [Fact]
    public void ALoneClosingKeepsItsTag()
    {
        var union = new UnionType([one, slots.Int]);

        Assert.Empty(Siblings(union, one));
        Assert.False(UnionStorage.HasSiblingClosings(union));
        Assert.Equal(UnionCarrierNames.NarrowingAccessor(one, union), UnionCarrierNames.TestAccessor(one, union));
    }

    [Fact]
    public void ClosingsOfAClassKeepTheirTags()
    {
        var ring = HandBuiltSlots.Generic(HandBuiltModel.Class("Ring<>"), "N", slots.Int);
        var five = slots.Closed(ring, slots.Literal(5));
        var union = new UnionType([five, slots.Closed(ring, slots.Literal(7))]);

        Assert.Empty(Siblings(union, five));
        Assert.False(UnionStorage.HasSiblingClosings(union));
    }

    [Fact]
    public void ClosingsOfDifferentAbstractsKeepTheirTags()
    {
        var counted = HandBuiltSlots.Generic(Abstract("ICounted<>"), "N", slots.Int);
        var union = new UnionType([one, slots.Closed(counted, slots.Literal(2))]);

        Assert.Empty(Siblings(union, one));
        Assert.False(UnionStorage.HasSiblingClosings(union));
    }

    [Fact]
    public void AbstractsWithoutASlotKeepTheirTags()
    {
        var convert = Abstract("IConvert<>");
        convert.TypeParametersList.Add(new TypeParameter("T", 0, convert.Scope, convert));
        var toInt = slots.Closed(convert, slots.Int);
        var union = new UnionType([toInt, slots.Closed(convert, HandBuiltModel.Class("Text"))]);

        Assert.Empty(Siblings(union, toInt));
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public void ClosingsThatDifferInATypeArgumentAreNotSiblings(bool sameArgument, bool siblings)
    {
        var take = Abstract("ITake<,>");
        take.TypeParametersList.Add(new TypeParameter("T", 0, take.Scope, take));
        take.TypeParametersList.Add(new TypeParameter("N", 1, take.Scope, take) { IsDependent = true, Domain = (MistType)slots.Int });
        var first = slots.Closed(take, slots.Int, slots.Literal(1));
        var second = slots.Closed(take, sameArgument ? slots.Int : HandBuiltModel.Class("Text"), slots.Literal(2));

        Assert.Equal(siblings ? [second] : [], Siblings(new UnionType([first, second]), first));
    }

    [Fact]
    public void ClosingsOfAValueRoutedAbstractShareOneEntryAndHaveNoSiblings()
    {
        using var routes = SlotRoutes.Enter(sized.TypeParametersList);
        var union = new UnionType([one, two]);

        Assert.Empty(Siblings(union, one));
        Assert.False(UnionStorage.HasSiblingClosings(union));
    }

    [Fact]
    public void TheTestAccessorAsksTheObjectUnderEitherTag()
    {
        var union = new UnionType([one, two]);
        var writer = new CSharpWriter();

        UnionCarrierEmitter.Emit("Carrier", union, new Dictionary<string, UnionType>(), writer);

        var tests = writer.ToString().Split('\n').Where(line => line.Contains("ForTest", StringComparison.Ordinal)).Select(line => line.Trim()).ToList();
        Assert.Equal(2, tests.Count);
        Assert.StartsWith($"public {TypeNameEmitter.EmitOptionalErased(one)} {UnionCarrierNames.TestAccessor(one, union)} => _tag is 1 or 2 ? _value as ", tests[0]);
        Assert.StartsWith($"public {TypeNameEmitter.EmitOptionalErased(two)} {UnionCarrierNames.TestAccessor(two, union)} => _tag is 2 or 1 ? _value as ", tests[1]);
        Assert.EndsWith("ForTest", UnionCarrierNames.TestAccessor(one, union));
        Assert.NotEqual(UnionCarrierNames.TestAccessor(one, union), UnionCarrierNames.TestAccessor(two, union));
    }

    private static IEnumerable<IMistType> Siblings(UnionType union, IMistType tested)
    {
        return UnionStorage.SiblingClosings(union, tested).Select(entry => entry.Member);
    }

    private static AbstractType Abstract(string name)
    {
        return new AbstractType(name, "Probe", new Scope(null), null, null);
    }
}