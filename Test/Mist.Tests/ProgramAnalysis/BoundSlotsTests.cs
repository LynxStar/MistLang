using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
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

        var refused = QualifiedMemberAnalyzer.Ambiguity(CloneDerivation.Empty, slot, Bounded(left, right), at);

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

        Assert.Equal([left, right], BoundSlots.CompetingBounds(CloneDerivation.Empty, Bounded(Bounded(left, right)), slot));
        Assert.Equal([left, right], BoundSlots.CompetingBounds(CloneDerivation.Empty, Bounded(child), slot));
    }

    [Theory]
    [InlineData(false, "MIST0638")]
    [InlineData(true, null)]
    public void AValueHeldAsAnAbstract_IsAmbiguousOnlyWhereItDeclaresNoNearerSlot(bool nearer, string? expected)
    {
        var slot = Slot(left, defaults: true);
        _ = Slot(right, defaults: true);
        var child = fragment.Abstract("IChild");
        child.BaseAbstractTypes.AddRange([left, right]);
        var called = nearer ? Slot(child) : slot;
        var access = new MemberAccessExpression(HandBuiltModel.Node(), HandBuiltModel.Literal(child), "Size", number);

        Assert.Equal(expected, Refusal(new InvocationExpression(HandBuiltModel.Node(40), access, [], number, called, [])));
        Assert.Empty(BoundSlots.CompetingBounds(CloneDerivation.Empty, left, slot));
    }

    [Fact]
    public void AGenericAbstractInheritingOneAbstractAtTwoClosings_IsAmbiguousWhenHeld()
    {
        var shape = new QualifiedFixture();
        var name = QualifiedFixture.Default(shape.Contract, "Name", shape.Text);
        var child = Generic(shape, "IChild");
        child.BaseAbstractTypes.AddRange([shape.OfInt, shape.OfText]);

        Assert.Equal([shape.OfInt, shape.OfText], BoundSlots.CompetingBounds(CloneDerivation.Empty, Closed(shape, child), name));
    }

    [Fact]
    public void OneAbstractAtTwoClosings_IsAmbiguousOnlyWhereTheClosedSignaturesAgree()
    {
        var shape = new QualifiedFixture();
        var name = QualifiedFixture.Default(shape.Contract, "Name", shape.Text);
        var read = DeclarationFragments.Method(shape.Contract, "Read", shape.Text, shape.Contract.TypeParametersList[0]);
        var receiver = Bounded(shape.OfInt, shape.OfText);

        Assert.Equal([shape.OfInt, shape.OfText], BoundSlots.CompetingBounds(CloneDerivation.Empty, receiver, name));
        Assert.Empty(BoundSlots.CompetingBounds(CloneDerivation.Empty, receiver, read));
    }

    [Fact]
    public void ASlotBothBoundsInherit_IsOneSlot()
    {
        var root = fragment.Abstract("IRoot");
        var slot = Slot(root);
        left.BaseAbstractTypes.Add(root);
        right.BaseAbstractTypes.Add(root);

        Assert.Empty(BoundSlots.CompetingBounds(CloneDerivation.Empty, Bounded(left, right), slot));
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

        Assert.Empty(BoundSlots.CompetingBounds(CloneDerivation.Empty, receiver, inherited));
        Assert.Empty(BoundSlots.CompetingBounds(CloneDerivation.Empty, receiver, nearer));
    }

    [Fact]
    public void AnotherSignature_DoesNotCompete()
    {
        var slot = Slot(left);
        _ = DeclarationFragments.Method(right, "Size", number, number);

        Assert.Empty(BoundSlots.CompetingBounds(CloneDerivation.Empty, Bounded(left, right), slot));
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

        Assert.Equal(answers ? 0 : 2, BoundSlots.CompetingBounds(CloneDerivation.Empty, Bounded(bound, left, right), slot).Count);
    }

    [Fact]
    public void AClassBoundConformingToOneOfTheAbstracts_LeavesTheCallToTheClass()
    {
        var slot = Slot(left, defaults: true);
        _ = Slot(right, defaults: true);
        var bound = fragment.Class("Bound");
        bound.BaseAbstractTypes.Add(left);

        Assert.Empty(BoundSlots.CompetingBounds(CloneDerivation.Empty, Bounded(bound, right), slot));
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
        Assert.Equal([shape.OfInt, rivalOfInt], BoundSlots.CompetingBounds(CloneDerivation.Empty, Bounded(shape.OfInt, rivalOfInt), read));
    }

    [Fact]
    public void AParameterFixedAtTheDeclaration_IsPreferredToOneTheBoundSupplies()
    {
        var shape = new QualifiedFixture();
        var open = DeclarationFragments.Method(shape.Contract, "Read", shape.Text, shape.Contract.TypeParametersList[0]);
        var fixedBound = shape.Fragment.Abstract("IFixed");
        var closed = DeclarationFragments.Method(fixedBound, "Read", shape.Text, shape.Integer);
        var receiver = Bounded(shape.OfInt, fixedBound);

        Assert.Empty(BoundSlots.CompetingBounds(CloneDerivation.Empty, receiver, closed));
        Assert.Empty(BoundSlots.CompetingBounds(CloneDerivation.Empty, receiver, open));
    }

    [Fact]
    public void AGenericSlotAnInheritingBoundDeclaresAgain_IsHidden()
    {
        var shape = new QualifiedFixture();
        _ = DeclarationFragments.Method(shape.Contract, "Read", shape.Text, shape.Contract.TypeParametersList[0]);
        var child = Generic(shape, "IChild");
        var nearer = DeclarationFragments.Method(child, "Read", shape.Text, child.TypeParametersList[0]);
        child.BaseAbstractTypes.Add(shape.Interner.GetOrCreateConstructedType(shape.Contract, [child.TypeParametersList[0]]));

        Assert.Empty(BoundSlots.CompetingBounds(CloneDerivation.Empty, Bounded(shape.OfInt, Closed(shape, child)), nearer));
    }

    [Fact]
    public void ASlotThatCannotTakeTheArgumentsInTheSameForm_DoesNotCompete()
    {
        var array = SizedSequenceTypes.ArrayOf(number, null);
        var slot = DeclarationFragments.Method(left, "Read", number, array);
        slot.ParametersList[0].IsFlattened = true;
        _ = DeclarationFragments.Method(right, "Read", number, array);
        var receiver = Bounded(left, right);

        Assert.Empty(BoundSlots.CompetingBounds(CloneDerivation.Empty, receiver, slot, arguments: [HandBuiltModel.Literal(number), HandBuiltModel.Literal(number)]));
        Assert.Empty(BoundSlots.CompetingBounds(CloneDerivation.Empty, receiver, slot, arguments: [HandBuiltModel.Literal(number)]));
        Assert.Equal([left, right], BoundSlots.CompetingBounds(CloneDerivation.Empty, receiver, slot, arguments: [HandBuiltModel.Literal(array)]));
    }

    [Theory]
    [InlineData(TypeParameterConstraintKind.Struct, null)]
    [InlineData(TypeParameterConstraintKind.Class, "MIST0638")]
    public void ASlotWhoseConstraintTheCallsTypeArgumentFails_DoesNotCompete(TypeParameterConstraintKind rival, string? expected)
    {
        var word = fragment.Class("Word");
        var slot = Constrained(left, TypeParameterConstraintKind.Class);
        _ = Constrained(right, rival);
        var receiver = HandBuiltModel.Literal(Bounded(left, right));
        var call = new InvocationExpression(
            HandBuiltModel.Node(40), new MemberAccessExpression(HandBuiltModel.Node(), receiver, "Take", number, [word]),
            [HandBuiltModel.Literal(word)], number, slot, []);
        var group = new FunctionReferenceExpression(HandBuiltModel.Node(41), receiver, slot, number) { TypeArguments = [word] };

        Assert.Equal(expected, Refusal(call));
        Assert.Equal(expected, Refusal(group));
    }

    [Fact]
    public void ACallTheSelectedSlotsConstraintRefuses_IsNoTie()
    {
        var slot = Constrained(left, TypeParameterConstraintKind.Struct);
        _ = Constrained(right, TypeParameterConstraintKind.Class);

        Assert.Empty(BoundSlots.CompetingBounds(CloneDerivation.Empty, Bounded(left, right), slot, typeArguments: [fragment.Class("Word")]));
    }

    [Theory]
    [InlineData(TypeParameterConstraintKind.Struct, 0)]
    [InlineData(TypeParameterConstraintKind.Class, 2)]
    public void ASlotWhoseConditionTheBoundsClosingFails_DoesNotCompete(TypeParameterConstraintKind rivalCondition, int competing)
    {
        var shape = new QualifiedFixture();
        var word = shape.Fragment.Class("Word");
        var rival = Generic(shape, "IH");
        var slot = Conditional(shape.Contract, TypeParameterConstraintKind.Class);
        _ = Conditional(rival, rivalCondition);
        var receiver = Bounded(
            shape.Interner.GetOrCreateConstructedType(shape.Contract, [word]), shape.Interner.GetOrCreateConstructedType(rival, [word]));

        Assert.Equal(competing, BoundSlots.CompetingBounds(CloneDerivation.Empty, receiver, slot).Count);
    }

    [Theory]
    [InlineData(TypeParameterConstraintKind.Struct, 0)]
    [InlineData(TypeParameterConstraintKind.Class, 2)]
    public void APacksConstraint_IsReadOnEachElement(TypeParameterConstraintKind rival, int competing)
    {
        var word = fragment.Class("Word");
        var slot = Constrained(left, TypeParameterConstraintKind.Class, isPack: true);
        _ = Constrained(right, rival, isPack: true);
        var pack = new LiftedType(word, new TypePackValue([word, word]));

        Assert.Equal(competing, BoundSlots.CompetingBounds(CloneDerivation.Empty, Bounded(left, right), slot, typeArguments: [pack]).Count);
    }

    [Theory]
    [InlineData(2, 3, 0)]
    [InlineData(null, 3, 0)]
    [InlineData(3, 2, 0)]
    [InlineData(2, 2, 2)]
    [InlineData(null, 2, 2)]
    public void APackWhoseDeclaredLengthTheCallDoesNotFill_DoesNotCompete(int? selected, int rival, int competing)
    {
        var word = fragment.Class("Word");
        var slot = Constrained(left, TypeParameterConstraintKind.Class, isPack: true);
        slot.TypeParametersList[0].PackLength = selected;
        Constrained(right, TypeParameterConstraintKind.Class, isPack: true).TypeParametersList[0].PackLength = rival;
        var pack = new LiftedType(word, new TypePackValue([word, word]));

        Assert.Equal(competing, BoundSlots.CompetingBounds(CloneDerivation.Empty, Bounded(left, right), slot, typeArguments: [pack]).Count);
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void AParameterlessConstructorConstraintBesideStruct_RulesNoStructOut(bool selected, bool rival)
    {
        var point = new StructType("Point", "Refusal", new Scope(null), null, null);
        point.ConstructorsList.Add(new Constructor("Point", point, [], new MemberModifiers { Accessibility = Accessibility.Private }));
        var slot = Creatable(left, selected);
        _ = Creatable(right, rival);

        Assert.Equal([left, right], BoundSlots.CompetingBounds(CloneDerivation.Empty, Bounded(left, right), slot, typeArguments: [point]));
    }

    private string? Refusal(Expression node)
    {
        return QualifiedMemberAnalyzer.Ambiguity(
            fragment.Built.Context(new QualifiedMemberAnalyzer(), new DiagnosticBag(), root: node), node)?.Descriptor.Number.Value;
    }

    private Method Constrained(AbstractType owner, TypeParameterConstraintKind constraint, bool isPack = false)
    {
        var method = DeclarationFragments.Method(owner, "Take", number);
        var parameter = new TypeParameter("U", 0, method.Scope, null) { PackKind = isPack ? TypePackKind.Unbracketed : TypePackKind.None };
        method.TypeParametersList.Add(parameter);
        parameter.ConstraintsList.Add(new KeywordConstraint(constraint));
        method.ParametersList.Add(new Parameter("u", parameter));
        return method;
    }

    private Method Creatable(AbstractType owner, bool restated)
    {
        var method = Constrained(owner, TypeParameterConstraintKind.Struct);

        if(restated)
        {
            method.TypeParametersList[0].ConstraintsList.Add(new ConstructorConstraint([]));
        }

        return method;
    }

    private Method Conditional(AbstractType owner, TypeParameterConstraintKind condition)
    {
        var enclosing = owner.TypeParametersList[0];
        var method = DeclarationFragments.Method(owner, "Name", number);
        var assumption = new TypeParameter(enclosing.Name, 0, method.Scope, owner) { EnclosingParameter = enclosing };
        assumption.ConstraintsList.Add(new KeywordConstraint(condition));
        method.EnclosingConditions.Add(assumption);
        return method;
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