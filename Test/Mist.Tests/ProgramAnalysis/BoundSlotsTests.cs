using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class BoundSlotsTests
{
    private readonly DeclarationFragments fragment = new();
    private readonly AbstractType left;
    private readonly AbstractType right;
    private readonly IMistType number;

    public BoundSlotsTests()
    {
        left = fragment.Abstract("ILeft");
        right = fragment.Abstract("IRight");
        number = fragment.Built.Type("Int32");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TwoBoundsThatDeclareOneSignature_AreAmbiguousWithOrWithoutDefaults(bool defaults)
    {
        var slot = Slot(left, defaults);
        _ = Slot(right, defaults);
        var at = HandBuiltModel.Node(50);

        var refused = QualifiedMemberAnalyzer.Ambiguity(slot, Bounded(left, right), at);

        Assert.NotNull(refused);
        Assert.Same(at, refused.At);
        Assert.Equal("MIST0638", refused.Descriptor.Number.Value);
        Assert.Equal(["ILeft", "IRight"], ((SequenceValue)refused.Arguments[2]).Items.Select(item => ((TypeValue)item).Spelling));
    }

    [Fact]
    public void BoundsReachedThroughAnotherParameterOrOneInheritingAbstract_AreAmbiguous()
    {
        var slot = Slot(left);
        _ = Slot(right);
        var child = fragment.Abstract("IChild");
        child.BaseAbstractTypes.AddRange([left, right]);

        Assert.Equal([left, right], BoundSlots.CompetingBounds(Bounded(Bounded(left, right)), slot));
        Assert.Equal([left, right], BoundSlots.CompetingBounds(Bounded(child), slot));
    }

    [Fact]
    public void OneAbstractAtTwoClosings_IsAmbiguousOnlyWhereTheClosedSignaturesAgree()
    {
        var shape = new QualifiedFixture();
        var name = QualifiedFixture.Default(shape.Contract, "Name", shape.Text);
        var read = DeclarationFragments.Method(shape.Contract, "Read", shape.Text, shape.Contract.TypeParametersList[0]);
        var receiver = Bounded(shape.OfInt, shape.OfText);

        Assert.Equal([shape.OfInt, shape.OfText], BoundSlots.CompetingBounds(receiver, name));
        Assert.Empty(BoundSlots.CompetingBounds(receiver, read));
    }

    [Fact]
    public void ASlotBothBoundsInherit_IsOneSlot()
    {
        var root = fragment.Abstract("IRoot");
        var slot = Slot(root);
        left.BaseAbstractTypes.Add(root);
        right.BaseAbstractTypes.Add(root);

        Assert.Empty(BoundSlots.CompetingBounds(Bounded(left, right), slot));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ASlotAnInheritingBoundDeclaresAgain_IsHidden(bool ancestorFirst)
    {
        var inherited = Slot(left);
        var nearer = Slot(right);
        right.BaseAbstractTypes.Add(left);
        var receiver = ancestorFirst ? Bounded(left, right) : Bounded(right, left);

        Assert.Empty(BoundSlots.CompetingBounds(receiver, inherited));
        Assert.Empty(BoundSlots.CompetingBounds(receiver, nearer));
    }

    [Fact]
    public void AnotherSignature_DoesNotCompete()
    {
        var slot = Slot(left);
        _ = DeclarationFragments.Method(right, "Size", number, number);

        Assert.Empty(BoundSlots.CompetingBounds(Bounded(left, right), slot));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AClassBound_SettlesTheCallOnlyWhereItAnswersIt(bool answers)
    {
        var slot = Slot(left, defaults: true);
        _ = Slot(right, defaults: true);
        var bound = fragment.Class("Bound");

        if(answers)
        {
            _ = DeclarationFragments.Method(bound, "Size", number);
        }

        Assert.Equal(answers ? 0 : 2, BoundSlots.CompetingBounds(Bounded(bound, left, right), slot).Count);
    }

    [Fact]
    public void AClassBoundConformingToOneOfTheAbstracts_LeavesTheCallToTheClass()
    {
        var slot = Slot(left, defaults: true);
        _ = Slot(right, defaults: true);
        var bound = fragment.Class("Bound");
        bound.BaseAbstractTypes.Add(left);

        Assert.Empty(BoundSlots.CompetingBounds(Bounded(bound, right), slot));
    }

    private Method Slot(AbstractType owner, bool defaults = false)
    {
        return defaults ? QualifiedFixture.Default(owner, "Size", number) : DeclarationFragments.Method(owner, "Size", number);
    }

    private TypeParameter Bounded(params MistType[] bounds)
    {
        var parameter = new TypeParameter("T", 0, left.Scope, null);
        parameter.ConstraintsList.AddRange(bounds.Select(bound => new TypeConstraint(bound)));
        return parameter;
    }
}