using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model.Members;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class QualifiedCallAmbiguityTests
{
    [Fact]
    public void ACallThatOnlyOneQualifiedMemberAnswers_RunsIt()
    {
        var shape = new QualifiedFixture(withDefault: true);
        _ = shape.Concrete.BaseAbstractTypes.Remove(shape.OfText);
        var qualified = QualifiedFixture.Qualified(shape.Concrete, shape.OfInt, "Pick", shape.Integer);

        var answer = Assert.Single(QualifiedAnswers.Call(shape.Concrete, shape.Slot)!);

        Assert.Same(qualified, answer.Member);
        Assert.Null(QualifiedMemberAnalyzer.Ambiguity(shape.Slot, shape.Concrete, HandBuiltModel.Node(50)));
    }

    [Fact]
    public void ACallThatAQualifiedMemberAndADefaultAnswer_IsAmbiguous()
    {
        var shape = new QualifiedFixture(withDefault: true);
        _ = QualifiedFixture.Qualified(shape.Concrete, shape.OfInt, "Pick", shape.Integer);

        var refused = QualifiedMemberAnalyzer.Ambiguity(shape.Slot, shape.Concrete, HandBuiltModel.Node(50));

        Assert.NotNull(refused);
        Assert.Equal("MIST0466", refused.Descriptor.Number.Value);
        Assert.Equal(new NameValue("Pick"), refused.Arguments[0]);
        Assert.Equal(["IG<int>", "IG<string>"], ((SequenceValue)refused.Arguments[2]).Items.Select(item => ((TypeValue)item).Spelling));
    }

    [Fact]
    public void ACallThatTwoQualifiedMembersAnswer_IsAmbiguous()
    {
        var shape = new QualifiedFixture();
        _ = QualifiedFixture.Qualified(shape.Concrete, shape.OfInt, "Pick", shape.Integer);
        _ = QualifiedFixture.Qualified(shape.Concrete, shape.OfText, "Pick", shape.Text);

        Assert.Equal(2, QualifiedAnswers.Call(shape.Concrete, shape.Slot)?.Count);
        Assert.NotNull(QualifiedMemberAnalyzer.Ambiguity(shape.Slot, shape.Concrete, HandBuiltModel.Node(50)));
    }

    [Fact]
    public void ACallOfAPlainMember_IsOrdinaryLookup()
    {
        var shape = new QualifiedFixture();
        var plain = DeclarationFragments.Method(shape.Concrete, "Pick", shape.Integer);
        _ = QualifiedFixture.Qualified(shape.Concrete, shape.OfText, "Pick", shape.Text);

        Assert.Null(QualifiedAnswers.Call(shape.Concrete, plain));
        Assert.Null(QualifiedMemberAnalyzer.Ambiguity(plain, shape.Concrete, HandBuiltModel.Node(50)));
    }

    [Fact]
    public void DefaultsAloneAreLeftToTheirOwnRule()
    {
        var shape = new QualifiedFixture(withDefault: true);

        Assert.Null(QualifiedAnswers.Call(shape.Concrete, shape.Slot));
    }

    [Fact]
    public void ACallThroughAClosing_IsNotACallOnTheType()
    {
        var shape = new QualifiedFixture(withDefault: true);
        _ = QualifiedFixture.Qualified(shape.Concrete, shape.OfInt, "Pick", shape.Integer);

        Assert.Null(QualifiedAnswers.Call(shape.OfInt, shape.Slot));
    }

    [Fact]
    public void APropertyThatTwoQualifiedMembersAnswer_IsAmbiguous()
    {
        var shape = new QualifiedFixture();
        var slot = new Property("Count", shape.Contract.TypeParametersList[0], DeclarationFragments.Public)
        {
            DeclaringType = shape.Contract,
            Getter = new PropertyAccessor(),
        };
        shape.Contract.PropertiesList.Add(slot);
        _ = QualifiedFixture.QualifiedProperty(shape.Concrete, shape.OfInt, "Count", shape.Integer);

        _ = Assert.Single(QualifiedAnswers.Call(shape.Concrete, slot)!);

        _ = QualifiedFixture.QualifiedProperty(shape.Concrete, shape.OfText, "Count", shape.Text);

        Assert.Equal("MIST0466", QualifiedMemberAnalyzer.Ambiguity(slot, shape.Concrete, HandBuiltModel.Node(50))?.Descriptor.Number.Value);
    }
}