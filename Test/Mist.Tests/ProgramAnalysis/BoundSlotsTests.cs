using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Backend;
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

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TwoGenericAbstractsClosedAlike_AreAmbiguousAtTheClosingTheCallSelects(bool text)
    {
        var shape = new QualifiedFixture();
        var read = DeclarationFragments.Method(shape.Contract, "Read", shape.Text, shape.Contract.TypeParametersList[0]);
        var rival = Generic(shape, "IH");
        _ = DeclarationFragments.Method(rival, "Read", shape.Text, rival.TypeParametersList[0]);
        var rivalOfInt = Closed(shape, rival);
        var selected = (ConstructedType)(text ? shape.OfText : shape.OfInt);
        var receiver = HandBuiltModel.Literal(Bounded(shape.OfInt, shape.OfText, rivalOfInt));
        var call = new InvocationExpression(
            HandBuiltModel.Node(40), new MemberAccessExpression(HandBuiltModel.Node(), receiver, "Read", shape.Text),
            [HandBuiltModel.Literal(text ? shape.Text : shape.Integer)], shape.Text, read, [])
        {
            ReceiverPath = [selected],
        };

        var refused = QualifiedMemberAnalyzer.Ambiguity(
            shape.Fragment.Built.Context(new QualifiedMemberAnalyzer(), new DiagnosticBag(), root: call), call);

        Assert.Equal(text ? null : "MIST0638", refused?.Descriptor.Number.Value);
        Assert.Equal([shape.OfInt, rivalOfInt], BoundSlots.CompetingBounds(Bounded(shape.OfInt, rivalOfInt), read));
    }

    [Fact]
    public void AParameterFixedAtTheDeclaration_IsPreferredToOneTheBoundSupplies()
    {
        var shape = new QualifiedFixture();
        var open = DeclarationFragments.Method(shape.Contract, "Read", shape.Text, shape.Contract.TypeParametersList[0]);
        var fixedBound = shape.Fragment.Abstract("IFixed");
        var closed = DeclarationFragments.Method(fixedBound, "Read", shape.Text, shape.Integer);
        var receiver = Bounded(shape.OfInt, fixedBound);

        Assert.Empty(BoundSlots.CompetingBounds(receiver, closed));
        Assert.Empty(BoundSlots.CompetingBounds(receiver, open));
    }

    [Fact]
    public void AGenericSlotAnInheritingBoundDeclaresAgain_IsHidden()
    {
        var shape = new QualifiedFixture();
        _ = DeclarationFragments.Method(shape.Contract, "Read", shape.Text, shape.Contract.TypeParametersList[0]);
        var child = Generic(shape, "IChild");
        var nearer = DeclarationFragments.Method(child, "Read", shape.Text, child.TypeParametersList[0]);
        child.BaseAbstractTypes.Add(shape.Interner.GetOrCreateConstructedType(shape.Contract, [child.TypeParametersList[0]]));

        Assert.Empty(BoundSlots.CompetingBounds(Bounded(shape.OfInt, Closed(shape, child)), nearer));
    }

    [Fact]
    public void ASlotThatCannotTakeTheArgumentsInTheSameForm_DoesNotCompete()
    {
        var array = SizedSequenceTypes.ArrayOf(number, null);
        var slot = DeclarationFragments.Method(left, "Read", number, array);
        slot.ParametersList[0].IsFlattened = true;
        _ = DeclarationFragments.Method(right, "Read", number, array);
        var receiver = Bounded(left, right);

        Assert.Empty(BoundSlots.CompetingBounds(receiver, slot, arguments: [HandBuiltModel.Literal(number), HandBuiltModel.Literal(number)]));
        Assert.Empty(BoundSlots.CompetingBounds(receiver, slot, arguments: [HandBuiltModel.Literal(number)]));
        Assert.Equal([left, right], BoundSlots.CompetingBounds(receiver, slot, arguments: [HandBuiltModel.Literal(array)]));
    }

    private static AbstractType Generic(QualifiedFixture shape, string name)
    {
        var type = shape.Fragment.Abstract(name);
        type.TypeParametersList.Add(new TypeParameter("T", 0, type.Scope, type));
        return type;
    }

    private static MistType Closed(QualifiedFixture shape, AbstractType definition)
    {
        return shape.Interner.GetOrCreateConstructedType(definition, [shape.Integer]);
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