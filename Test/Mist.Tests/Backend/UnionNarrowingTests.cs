using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "1")]
public sealed class UnionNarrowingTests
{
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