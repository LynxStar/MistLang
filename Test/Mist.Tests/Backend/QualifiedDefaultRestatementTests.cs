using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class QualifiedDefaultRestatementTests
{
    [Fact]
    public void AnAbstractQualifiedAtOneOfTwoClosings_HasNoDefaultRestated()
    {
        var shape = new QualifiedFixture(withDefault: true);
        _ = QualifiedFixture.Default(shape.Contract, "Twice", shape.Integer);
        _ = QualifiedFixture.Qualified(shape.Concrete, shape.OfInt, "Pick", shape.Integer);

        Assert.Empty(DefaultMemberDuplication.For(shape.Concrete, shape.Concrete.MethodsList));
    }

    [Fact]
    public void AClosingAWithBlockEstablishes_CountsTowardTwo()
    {
        var shape = new QualifiedFixture(withDefault: true);
        _ = shape.Concrete.BaseAbstractTypes.Remove(shape.OfText);
        _ = QualifiedFixture.Default(shape.Contract, "Twice", shape.Integer);
        _ = QualifiedFixture.Qualified(shape.Concrete, shape.OfInt, "Pick", shape.Integer);
        shape.Concrete.ConformancesList.Add(new ConformanceDeclaration(shape.Concrete, shape.OfText, "Restatement", [], [], HandBuiltModel.Node(70)));

        Assert.Empty(DefaultMemberDuplication.For(shape.Concrete, shape.Concrete.MethodsList));
    }

    [Fact]
    public void AnAbstractQualifiedAtItsOnlyClosing_HasItsOtherDefaultsRestated()
    {
        var shape = new QualifiedFixture(withDefault: true);
        _ = shape.Concrete.BaseAbstractTypes.Remove(shape.OfText);
        var twice = QualifiedFixture.Default(shape.Contract, "Twice", shape.Integer);
        _ = QualifiedFixture.Qualified(shape.Concrete, shape.OfInt, "Pick", shape.Integer);

        var restated = Assert.Single(DefaultMemberDuplication.For(shape.Concrete, shape.Concrete.MethodsList));

        Assert.Same(twice, restated.Method);
    }

    [Fact]
    public void ADerivedClassRelistingAClosingItsBaseQualified_HasThatSlotsDefaultNotRestated()
    {
        var shape = new QualifiedFixture(withDefault: true);
        _ = shape.Concrete.BaseAbstractTypes.Remove(shape.OfText);
        var twice = QualifiedFixture.Default(shape.Contract, "Twice", shape.Integer);
        _ = QualifiedFixture.Qualified(shape.Concrete, shape.OfInt, "Pick", shape.Integer);
        var derived = shape.Fragment.Class("D");
        derived.BaseType = shape.Concrete;
        derived.BaseAbstractTypes.Add(shape.OfInt);

        var restated = Assert.Single(DefaultMemberDuplication.For(derived, derived.MethodsList));

        Assert.Same(twice, restated.Method);
    }

    [Fact]
    public void ADerivedClassRelistingAClosingNoBaseQualifies_HasTheDefaultRestated()
    {
        var shape = new QualifiedFixture(withDefault: true);
        _ = shape.Concrete.BaseAbstractTypes.Remove(shape.OfText);
        var derived = shape.Fragment.Class("D");
        derived.BaseType = shape.Concrete;
        derived.BaseAbstractTypes.Add(shape.OfInt);

        var restated = Assert.Single(DefaultMemberDuplication.For(derived, derived.MethodsList));

        Assert.Same(shape.Slot, restated.Method);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AnInheritedMemberSuppressesTheDefaultOnlyWhenItsClosedSignatureMatches(bool matches)
    {
        var shape = new QualifiedFixture(withDefault: true);
        _ = shape.Concrete.BaseAbstractTypes.Remove(shape.OfText);
        var baseType = shape.Fragment.Class("Parent");
        var parameter = DeclarationFragments.Parameter(baseType, baseType.Scope, "U");
        _ = DeclarationFragments.Method(baseType, "Pick", parameter);
        var middle = shape.Fragment.Class("Middle");
        middle.BaseType = new ConstructedType(baseType, [matches ? shape.Integer : shape.Text]);
        shape.Concrete.BaseType = middle;

        var restated = DefaultMemberDuplication.For(shape.Concrete, shape.Concrete.MethodsList);

        Assert.Equal(matches ? 0 : 1, restated.Count);
    }

    [Fact]
    public void ANewClosingKeepsItsDefaultWhenACompetingDefaultWasRestatedOnTheBase()
    {
        var shape = new QualifiedFixture();
        var name = QualifiedFixture.Default(shape.Contract, "Name", shape.Text);
        _ = shape.Concrete.BaseAbstractTypes.Remove(shape.OfText);
        var derived = shape.Fragment.Class("Derived");
        derived.BaseType = shape.Concrete;
        derived.BaseAbstractTypes.Add(shape.OfText);

        var restated = Assert.Single(DefaultMemberDuplication.For(derived, derived.MethodsList));

        Assert.True(restated.Explicit);
        Assert.Equal(shape.OfText.FullyQualifiedName, restated.Closing.FullyQualifiedName);
        Assert.Same(name, restated.Method);
    }

    [Fact]
    public void ARestatedDefaultsCallOfASplitSlot_RunsTheQualifiedMemberAtTheClosingItReaches()
    {
        var (shape, shout) = Child();
        var qualified = QualifiedFixture.Qualified(shape.Concrete, shape.OfInt, "Pick", shape.Integer);

        Assert.Null(QualifiedCall.Name(shape.Concrete, shape.Slot));

        using(QualifiedCall.Restating(shape.Concrete, shout, []))
        {
            Assert.Equal(QualifiedCall.HiddenName(qualified), QualifiedCall.Name(shape.Concrete, shape.Slot));
            Assert.Null(QualifiedCall.Through(shape.Concrete, shape.Slot));
        }
    }

    [Fact]
    public void ARestatedDefaultsCallOfASplitSlot_GoesThroughTheClosingItReachesWhereTheDefaultAnswers()
    {
        var (shape, shout) = Child();
        _ = QualifiedFixture.Qualified(shape.Concrete, shape.OfText, "Pick", shape.Text);

        using(QualifiedCall.Restating(shape.Concrete, shout, []))
        {
            Assert.Null(QualifiedCall.Name(shape.Concrete, shape.Slot));
            Assert.Same(shape.OfInt, QualifiedCall.Through(shape.Concrete, shape.Slot));
        }

        Assert.Null(QualifiedCall.Through(shape.Concrete, shape.Slot));
    }

    private static (QualifiedFixture Shape, Method Shout) Child()
    {
        var shape = new QualifiedFixture(withDefault: true);
        var child = shape.Fragment.Abstract("IChild");
        child.BaseAbstractTypes.Add(shape.OfInt);
        var shout = QualifiedFixture.Default(child, "Shout", shape.Integer);
        _ = shape.Concrete.BaseAbstractTypes.Remove(shape.OfInt);
        shape.Concrete.BaseAbstractTypes.Insert(0, child);
        return (shape, shout);
    }
}