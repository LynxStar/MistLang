using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

/// <summary>
/// Which type tests <see cref="AncestorPatterns"/> answers as a test of a struct the value's own struct inherits, and the
/// ancestor's closing the rest of the pattern tests, over hand-built declarations (struct-inheritance Requirement 4).
/// </summary>
[Trait("Tier", "1")]
public sealed class AncestorPatternDecisionTests
{
    private readonly HandBuiltSlots slots = new();
    private readonly StructType root = HandBuiltModel.Struct("Root");
    private readonly StructType middle = HandBuiltModel.Struct("Middle");
    private readonly StructType leaf = HandBuiltModel.Struct("Leaf");

    public AncestorPatternDecisionTests()
    {
        middle.BaseType = root;
        leaf.BaseType = middle;
    }

    private static TypeTestPattern Test(IMistType tested, IMistType? constituent = null)
    {
        return new TypeTestPattern(HandBuiltModel.Node(), tested, new LocalVariable("b", tested), constituent);
    }

    [Fact]
    public void AStructTestedAgainstEachOfItsAncestorsConvertsToThatAncestor()
    {
        var toRoot = AncestorPatterns.Tested(Test(root), leaf);
        var toMiddle = AncestorPatterns.Tested(Test(middle), leaf);

        Assert.Same(root, toRoot?.Closing);
        Assert.Same(leaf, toRoot?.Held);
        Assert.Same(middle, toMiddle?.Closing);
    }

    [Fact]
    public void AGenericStructConvertsToTheAncestorsClosingItsOwnArgumentsFix()
    {
        var generic = HandBuiltModel.Struct("GBase<>");
        generic.TypeParametersList.Add(new TypeParameter("T", 0, generic.Scope, generic));
        var derived = HandBuiltModel.Struct("GDer<>");
        derived.TypeParametersList.Add(new TypeParameter("U", 0, derived.Scope, derived));
        derived.BaseType = slots.Closed(generic, derived.TypeParametersList[0]);

        var tested = AncestorPatterns.Tested(Test(slots.Closed(generic, slots.Int)), slots.Closed(derived, slots.Int));

        Assert.Equal(slots.Closed(generic, slots.Int).FullyQualifiedName, tested?.Closing.FullyQualifiedName);
    }

    [Fact]
    public void AClosingHoldingUnknownConvertsToTheAncestorsClosingOfUnknownWhateverClosingTheTestNames()
    {
        var tag = (StructType)HandBuiltSlots.Generic(HandBuiltModel.Struct("Tag<>"), "N", slots.Int);
        var sub = (StructType)HandBuiltSlots.Generic(HandBuiltModel.Struct("Sub<>"), "M", slots.Int);
        sub.BaseType = slots.Closed(tag, sub.TypeParametersList[0]);

        var tested = AncestorPatterns.Tested(Test(slots.Closed(tag, slots.Literal(4))), slots.Closed(sub, UnknownType.Instance));

        Assert.Equal(slots.Closed(tag, UnknownType.Instance).FullyQualifiedName, tested?.Closing.FullyQualifiedName);
    }

    [Fact]
    public void APropertyPatternHeadedByAnAncestorIsAnsweredAndOneWithNoTypeIsNot()
    {
        var headed = new PropertyPattern(HandBuiltModel.Node(), root, [], null, Test(root));
        var bare = new PropertyPattern(HandBuiltModel.Node(), leaf, []);

        Assert.Same(root, AncestorPatterns.Tested(headed, leaf)?.Closing);
        Assert.Null(AncestorPatterns.Tested(bare, leaf));
    }

    [Fact]
    public void AnOptionalValueIsHeldAtItsPresentStructAndAUnionsConstituentStandsForTheSubject()
    {
        var optional = new UnionType([leaf, new HandBuiltModel().Type("Void")]);
        var union = new UnionType([leaf, slots.Int]);

        Assert.Same(leaf, AncestorPatterns.Tested(Test(root), optional)?.Held);
        Assert.Same(leaf, AncestorPatterns.Tested(Test(root, constituent: leaf), union)?.Held);
        Assert.Null(AncestorPatterns.Tested(Test(root), union));
    }

    [Fact]
    public void ATestOfTheValuesOwnStructOfADerivedOneOrOfAnUnrelatedOneIsNotAnAncestorTest()
    {
        var other = HandBuiltModel.Struct("Other");

        Assert.Null(AncestorPatterns.Tested(Test(leaf), leaf));
        Assert.Null(AncestorPatterns.Tested(Test(leaf), root));
        Assert.Null(AncestorPatterns.Tested(Test(other), leaf));
        Assert.Null(AncestorPatterns.Tested(Test(root), null));
        Assert.Null(AncestorPatterns.Tested(new TypeTestPattern(HandBuiltModel.Node(), root, null) { TestsAbsence = true }, leaf));
    }

    [Fact]
    public void AClassTestedAgainstItsBaseClassIsLeftToTheCSharpTypeTest()
    {
        var baseClass = HandBuiltModel.Class("CBase");
        var derivedClass = HandBuiltModel.Class("CDer", baseClass);

        Assert.Null(AncestorPatterns.Tested(Test(baseClass), derivedClass));
    }
}