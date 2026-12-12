using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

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

    [Fact]
    public void AnAbstractTestReadsTheHeldObject()
    {
        var first = new AbstractType("First", "Probe", null, null, null);
        var second = new AbstractType("Second", "Probe", null, null, null);
        var union = new UnionType([first, second]);

        Assert.Equal("_value is First matched ? matched : null", UnionCarrierEmitter.NarrowingValue(union, first, 1));
    }

    [Fact]
    public void FunctionPurityUsesTheEntryTagForASharedDelegateShape()
    {
        var result = new HandBuiltModel().Type("Int32");
        var pure = new FunctionType([], result, isPure: true);
        var impure = new FunctionType([], result);
        var union = new UnionType([impure, pure]);

        Assert.Equal("_tag == 2 ? (System.Func<int>)_value : null", UnionCarrierEmitter.NarrowingValue(union, pure, 2));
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
}