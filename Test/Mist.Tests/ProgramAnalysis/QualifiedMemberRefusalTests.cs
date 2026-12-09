using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Members;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class QualifiedMemberRefusalTests
{
    [Fact]
    public void AMemberForEachListedClosing_IsNotRefused()
    {
        var shape = new QualifiedFixture();
        _ = QualifiedFixture.Qualified(shape.Concrete, shape.OfInt, "Pick", shape.Integer);
        _ = QualifiedFixture.Qualified(shape.Concrete, shape.OfText, "Pick", shape.Text);

        Assert.Empty(shape.Fragment.Run(new QualifiedMemberAnalyzer()));
    }

    [Fact]
    public void AClosingTheTypeDoesNotList_IsRefusedAsNotConformed()
    {
        var shape = new QualifiedFixture();
        var other = (ProgramModel.Model.Types.MistType)shape.Interner.GetOrCreateConstructedType(shape.Contract, [shape.Fragment.Built.Type("Boolean")]);
        _ = QualifiedFixture.Qualified(shape.Concrete, other, "Pick", shape.Fragment.Built.Type("Boolean"), offset: 44);

        var refused = Assert.Single(shape.Fragment.Run(new QualifiedMemberAnalyzer()));

        Assert.Equal("MIST0462", refused.Number.Value);
        Assert.Contains("'C' does not conform to 'IG<bool>'", refused.Message, StringComparison.Ordinal);
        Assert.Equal(45, refused.Position().Start.Column);
    }

    [Fact]
    public void AClosingReachedOnlyThroughABaseClass_IsRefusedAsNotConformed()
    {
        var shape = new QualifiedFixture();
        _ = QualifiedFixture.Qualified(shape.Concrete, shape.OfInt, "Pick", shape.Integer);
        _ = QualifiedFixture.Qualified(shape.Concrete, shape.OfText, "Pick", shape.Text);
        var derived = shape.Fragment.Class("D");
        derived.BaseType = shape.Concrete;
        _ = QualifiedFixture.Qualified(derived, shape.OfInt, "Pick", shape.Integer);

        Assert.Equal("MIST0462", Assert.Single(shape.Fragment.Run(new QualifiedMemberAnalyzer())).Number.Value);
    }

    [Fact]
    public void AQualifiedMemberOfAnAbstract_IsRefusedAsNotConformed()
    {
        var shape = new QualifiedFixture();
        var holder = shape.Fragment.Abstract("IHolder");
        holder.BaseAbstractTypes.Add(shape.OfInt);
        _ = QualifiedFixture.Qualified(holder, shape.OfInt, "Pick", shape.Integer);
        _ = QualifiedFixture.Qualified(shape.Concrete, shape.OfInt, "Pick", shape.Integer);
        _ = QualifiedFixture.Qualified(shape.Concrete, shape.OfText, "Pick", shape.Text);

        Assert.Equal("MIST0462", Assert.Single(shape.Fragment.Run(new QualifiedMemberAnalyzer())).Number.Value);
    }

    [Theory]
    [InlineData("return-differs", "method")]
    [InlineData("no-slot-of-that-name", "method")]
    [InlineData("slot-of-a-parent-abstract", "method")]
    [InlineData("property-adds-a-setter", "property")]
    public void AMemberThatImplementsNoSlotOfItsClosing_IsRefused(string name, string kind)
    {
        var shape = new QualifiedFixture();
        var (closing, owner) = (shape.OfInt, shape.Concrete);
        _ = QualifiedFixture.Qualified(owner, shape.OfText, "Pick", shape.Text);

        switch(name)
        {
            case "return-differs":
                _ = QualifiedFixture.Qualified(owner, closing, "Pick", shape.Text);
                break;
            case "no-slot-of-that-name":
                _ = QualifiedFixture.Qualified(owner, closing, "Pick", shape.Integer);
                _ = QualifiedFixture.Qualified(owner, closing, "Choose", shape.Integer);
                break;
            case "slot-of-a-parent-abstract":
                _ = QualifiedFixture.Qualified(owner, closing, "Pick", shape.Integer);
                var child = shape.Fragment.Abstract("IChild");
                child.BaseAbstractTypes.Add(shape.OfInt);
                owner.BaseAbstractTypes.Add(child);
                _ = QualifiedFixture.Qualified(owner, child, "Pick", shape.Integer);
                break;
            default:
                _ = QualifiedFixture.Qualified(owner, closing, "Pick", shape.Integer);
                shape.Contract.PropertiesList.Add(new Property("Count", shape.Integer, DeclarationFragments.Public) { DeclaringType = shape.Contract, Getter = new PropertyAccessor() });
                _ = QualifiedFixture.QualifiedProperty(owner, closing, "Count", shape.Integer, setter: true);
                break;
        }

        var refused = Assert.Single(shape.Fragment.Run(new QualifiedMemberAnalyzer()));

        Assert.Equal("MIST0463", refused.Number.Value);
        Assert.Contains($"no {kind} of that name", refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void TwoMembersQualifiedByOneClosingForOneSlot_AreRefusedOnce()
    {
        var shape = new QualifiedFixture();
        _ = QualifiedFixture.Qualified(shape.Concrete, shape.OfInt, "Pick", shape.Integer, offset: 30);
        _ = QualifiedFixture.Qualified(shape.Concrete, shape.OfInt, "Pick", shape.Integer, offset: 60);
        _ = QualifiedFixture.Qualified(shape.Concrete, shape.OfText, "Pick", shape.Text);

        var refused = Assert.Single(shape.Fragment.Run(new QualifiedMemberAnalyzer()));

        Assert.Equal("MIST0465", refused.Number.Value);
        Assert.Contains("by another member qualified by the same closing", refused.Message, StringComparison.Ordinal);
        Assert.Equal(61, refused.Position().Start.Column);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AWithMappingOfTheSameClosing_IsADoubleFillOnlyForTheSameSlot(bool sameSlot)
    {
        var shape = new QualifiedFixture();
        var other = DeclarationFragments.Method(shape.Contract, "Other", shape.Integer);
        var source = DeclarationFragments.Method(shape.Concrete, "PickOne", shape.Integer);
        _ = shape.Concrete.BaseAbstractTypes.Remove(shape.OfInt);
        shape.Concrete.ConformancesList.Add(new ConformanceDeclaration(
            shape.Concrete, shape.OfInt, "Refusal", [new MethodMapping(source, sameSlot ? shape.Slot : other, shape.OfInt)], [], HandBuiltModel.Node(70)));
        _ = QualifiedFixture.Qualified(shape.Concrete, shape.OfInt, "Pick", shape.Integer);
        _ = QualifiedFixture.Qualified(shape.Concrete, shape.OfText, "Pick", shape.Text);

        var refusals = shape.Fragment.Run(new QualifiedMemberAnalyzer());

        if(sameSlot)
        {
            var refused = Assert.Single(refusals);
            Assert.Equal("MIST0465", refused.Number.Value);
            Assert.Contains("by the 'with' mapping of 'PickOne'", refused.Message, StringComparison.Ordinal);
        }
        else
        {
            Assert.Empty(refusals);
        }
    }
}