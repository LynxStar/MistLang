using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Backend.SizedSequenceTypes;

namespace Mist.Tests.Backend;

[Trait("Tier", "1")]
public sealed class UnionNarrowingTests
{
    [Fact]
    public void ABaseTestReadsTheHeldObject()
    {
        var parent = HandBuiltModel.Class("Parent");
        var child = HandBuiltModel.Class("Child", parent);
        var union = new UnionType([parent, child]);

        Assert.Equal("_value is Parent matched ? matched : null", UnionCarrierEmitter.NarrowingValue(union, parent, 1));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void NominalAndRefinedTestsReadTheHeldObjectWhenTheyShareASpelling(bool testsRefinement)
    {
        var parent = HandBuiltModel.Class("Parent");
        var child = HandBuiltModel.Class("Child", parent);
        var refined = HandBuiltModel.Refined(parent, "ProvenParent");
        var union = new UnionType([parent, child, refined]);

        Assert.Equal("_value is Parent matched ? matched : null",
            testsRefinement ? UnionCarrierEmitter.NarrowingValue(union, refined, 3) : UnionCarrierEmitter.NarrowingValue(union, parent, 1));
    }

    [Fact]
    public void AnAbsentStructIsSpelledAsItsNullableSoNoUserConversionReachesIt()
    {
        var error = HandBuiltModel.Struct("Error");
        var token = HandBuiltModel.Class("Token");
        var union = new UnionType([token, error]);

        Assert.EndsWith(" : (Error?)null", UnionCarrierEmitter.NarrowingValue(union, error, 2));
        Assert.EndsWith(" : null", UnionCarrierEmitter.NarrowingValue(union, token, 1));
    }

    [Fact]
    public void AnAbstractTestReadsTheHeldObject()
    {
        var first = new AbstractType("First", "Probe", null, null, null);
        var second = new AbstractType("Second", "Probe", null, null, null);
        var union = new UnionType([first, second]);

        Assert.Equal("_value is First matched ? matched : null", UnionCarrierEmitter.NarrowingValue(union, first, 1));
    }

    [Fact]
    public void SharedArraySpellingsTestTheHeldArrayAndAnyRequiredLength()
    {
        var unsized = ArrayOf(IntegerType, null);
        var sized = ArrayOf(IntegerType, 3);
        var union = new UnionType([unsized, sized]);

        Assert.Equal("_value is int[] matched ? matched : null", UnionCarrierEmitter.NarrowingValue(union, unsized, 1));
        Assert.Equal("_value is int[] { Length: 3 } matched ? matched : null", UnionCarrierEmitter.NarrowingValue(union, sized, 2));
    }

    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 2)]
    public void FunctionPurityUsesTheEntryTagForASharedDelegateShape(bool isPure, int tag)
    {
        var result = new HandBuiltModel().Type("Int32");
        var pure = new FunctionType([], result, isPure: true);
        var impure = new FunctionType([], result);
        var union = new UnionType([impure, pure]);

        Assert.Equal($"_tag == {tag} ? (System.Func<int>)_value : null", UnionCarrierEmitter.NarrowingValue(union, isPure ? pure : impure, tag));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AnAbstractConjunctMayTestAnotherAbstractMemberOfItsUnion(bool isMember)
    {
        var first = new AbstractType("First", "Probe", null, null, null);
        var second = new AbstractType("Second", "Probe", null, null, null);
        var union = new UnionType([first, second]);
        var target = isMember ? second : new AbstractType("Other", "Probe", null, null, null);
        var test = new TypeTestPattern(HandBuiltModel.Node(), target, null);

        Assert.Same(isMember ? union : first, PatternAnalyzer.TestInput(test, first, union));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnAbstractConjunctMayTestARefinedClassThatCanShareTheHeldObject(bool isSealed)
    {
        var marker = new AbstractType("Marker", "Probe", null, null, null);
        var parent = HandBuiltModel.Class("Parent");
        parent.Modifiers = new MemberModifiers { IsSealed = isSealed };
        var refined = HandBuiltModel.Refined(parent, "ProvenParent");
        var union = new UnionType([marker, refined]);
        var test = new TypeTestPattern(HandBuiltModel.Node(), refined, null);

        Assert.Same(isSealed ? marker : union, PatternAnalyzer.TestInput(test, marker, union));
    }
}