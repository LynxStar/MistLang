using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class QualifiedSlotFillingTests
{
    [Fact]
    public void EachClosingIsAnsweredByTheMemberQualifiedByIt()
    {
        var shape = new QualifiedFixture();
        var forInt = QualifiedFixture.Qualified(shape.Concrete, shape.OfInt, "Pick", shape.Integer);
        var forText = QualifiedFixture.Qualified(shape.Concrete, shape.OfText, "Pick", shape.Text);

        Assert.Same(forInt, QualifiedAnswers.Method(CloneDerivation.Empty, shape.Concrete, shape.OfInt, shape.Slot, shape.SubstitutionAt(shape.Concrete, shape.OfInt), shape.Interner));
        Assert.Same(forText, QualifiedAnswers.Method(CloneDerivation.Empty, shape.Concrete, shape.OfText, shape.Slot, shape.SubstitutionAt(shape.Concrete, shape.OfText), shape.Interner));
        Assert.Empty(shape.Fragment.Run(new ConformanceAnalyzer()));
    }

    [Fact]
    public void AClosingReachedThroughAParentIsAnsweredByEachWithBlocksMappingOfTheSameSignature()
    {
        var shape = new QualifiedFixture(withDefault: true);
        shape.Slot.ParametersList.Add(new Parameter("value", shape.Slot.ReturnType));
        var text = QualifiedFixture.Default(shape.Contract, "Pick", shape.Integer);
        text.ParametersList.Add(new Parameter("value", shape.Text));
        var tock = QualifiedFixture.Default(shape.Contract, "Tock", shape.Integer);
        var child = shape.Fragment.Abstract("IChild");
        child.BaseAbstractTypes.Add(shape.OfInt);
        shape.Concrete.BaseAbstractTypes[0] = child;
        var next = DeclarationFragments.Method(shape.Concrete, "Next", shape.Integer, shape.Text);
        var last = DeclarationFragments.Method(shape.Concrete, "Last", shape.Integer);
        var closed = new Method("Pick", shape.Integer, [new Parameter("value", shape.Text)], DeclarationFragments.Public) { DeclaringType = shape.Contract };
        shape.Concrete.ConformancesList.Add(new ConformanceDeclaration(shape.Concrete, shape.Fragment.Abstract("IOther"), "Filling",
            [new MethodMapping(last, tock, shape.OfInt)], [], HandBuiltModel.Node(70)));
        shape.Concrete.ConformancesList.Add(new ConformanceDeclaration(shape.Concrete, shape.OfInt, "Filling",
            [new MethodMapping(next, closed, shape.OfInt)], [], HandBuiltModel.Node(80)));

        Assert.Same(next, QualifiedAnswers.At(CloneDerivation.Empty, shape.Concrete, shape.OfInt, text)?.Member);
        Assert.Same(last, QualifiedAnswers.At(CloneDerivation.Empty, shape.Concrete, shape.OfInt, tock)?.Member);
        Assert.Same(shape.Slot, QualifiedAnswers.At(CloneDerivation.Empty, shape.Concrete, shape.OfInt, shape.Slot)?.Member);
        Assert.Same(text, QualifiedAnswers.At(CloneDerivation.Empty, shape.Concrete, shape.OfText, text)?.Member);
    }

    [Fact]
    public void AQualifiedMemberFillsNoOtherClosing()
    {
        var shape = new QualifiedFixture();
        _ = QualifiedFixture.Qualified(shape.Concrete, shape.OfInt, "Pick", shape.Integer);

        Assert.Null(QualifiedAnswers.Method(CloneDerivation.Empty, shape.Concrete, shape.OfText, shape.Slot, shape.SubstitutionAt(shape.Concrete, shape.OfText), shape.Interner));
        var unfilled = Assert.Single(shape.Fragment.Run(new ConformanceAnalyzer()));
        Assert.Equal("MIST0183", unfilled.Number.Value);
        Assert.Contains("does not fill slot 'string Pick()'", unfilled.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ASlotOfTheSameSignatureAtEachClosing_IsAnsweredByTheClosingTheMemberNames()
    {
        var shape = new QualifiedFixture();
        var label = DeclarationFragments.Method(shape.Contract, "Label", shape.Text);
        var forInt = QualifiedFixture.Qualified(shape.Concrete, shape.OfInt, "Label", shape.Text);
        _ = QualifiedFixture.Qualified(shape.Concrete, shape.OfInt, "Pick", shape.Integer);
        _ = QualifiedFixture.Qualified(shape.Concrete, shape.OfText, "Pick", shape.Text);

        Assert.Same(forInt, QualifiedAnswers.Method(CloneDerivation.Empty, shape.Concrete, shape.OfInt, label, shape.SubstitutionAt(shape.Concrete, shape.OfInt), shape.Interner));
        Assert.Null(QualifiedAnswers.Method(CloneDerivation.Empty, shape.Concrete, shape.OfText, label, shape.SubstitutionAt(shape.Concrete, shape.OfText), shape.Interner));
        Assert.Contains("does not fill slot 'string Label()'", Assert.Single(shape.Fragment.Run(new ConformanceAnalyzer())).Message, StringComparison.Ordinal);

        var forText = QualifiedFixture.Qualified(shape.Concrete, shape.OfText, "Label", shape.Text);

        Assert.Same(forText, QualifiedAnswers.Method(CloneDerivation.Empty, shape.Concrete, shape.OfText, label, shape.SubstitutionAt(shape.Concrete, shape.OfText), shape.Interner));
        Assert.Same(forInt, QualifiedAnswers.Method(CloneDerivation.Empty, shape.Concrete, shape.OfInt, label, shape.SubstitutionAt(shape.Concrete, shape.OfInt), shape.Interner));
    }

    [Fact]
    public void AQualifiedMemberWinsItsClosingOverAPlainMemberThatAlsoAnswersIt()
    {
        var shape = new QualifiedFixture();
        var plain = DeclarationFragments.Method(shape.Concrete, "Pick", shape.Integer);
        var qualified = QualifiedFixture.Qualified(shape.Concrete, shape.OfInt, "Pick", shape.Integer);
        _ = QualifiedFixture.Qualified(shape.Concrete, shape.OfText, "Pick", shape.Text);
        var fillers = ConformanceAnalyzer.Fillers(shape.Concrete).ToList();
        var substitution = shape.SubstitutionAt(shape.Concrete, shape.OfInt);

        Assert.Same(qualified, ConformanceAnswers.Method(CloneDerivation.Empty, shape.Slot, substitution, fillers, null, shape.Interner, closing: shape.OfInt, conformer: shape.Concrete)?.Member);
        Assert.Same(plain, ConformanceAnswers.Method(CloneDerivation.Empty, shape.Slot, substitution, fillers, null, shape.Interner)?.Member);
    }

    [Fact]
    public void AQualifiedMemberIsNoFillerForAnyOtherSlot()
    {
        var shape = new QualifiedFixture();
        _ = QualifiedFixture.Qualified(shape.Concrete, shape.OfInt, "Pick", shape.Integer);
        _ = QualifiedFixture.Qualified(shape.Concrete, shape.OfText, "Pick", shape.Text);

        Assert.DoesNotContain(ConformanceAnalyzer.Fillers(shape.Concrete), filler => filler.Method?.ImplementedClosing is not null);
    }

    [Fact]
    public void AQualifiedMemberOnABaseClassAnswersForADerivedClass()
    {
        var shape = new QualifiedFixture();
        var inherited = QualifiedFixture.Qualified(shape.Concrete, shape.OfInt, "Pick", shape.Integer);
        var derived = shape.Fragment.Class("D");
        derived.BaseType = shape.Concrete;

        Assert.Same(inherited, QualifiedAnswers.Method(CloneDerivation.Empty, derived, shape.OfInt, shape.Slot, shape.SubstitutionAt(shape.Concrete, shape.OfInt), shape.Interner));
    }

    [Fact]
    public void AClosingAClassListsAgain_IsAnsweredByTheNearestClassThatFillsIt()
    {
        var shape = new QualifiedFixture();
        var inherited = QualifiedFixture.Qualified(shape.Concrete, shape.OfInt, "Pick", shape.Integer);
        var other = QualifiedFixture.Qualified(shape.Concrete, shape.OfText, "Pick", shape.Text);

        Assert.Null(answer(derived("Fills", lists: true, fills: true), shape.OfInt));
        Assert.Same(inherited, answer(derived("Lists", lists: true, fills: false), shape.OfInt));
        Assert.Same(inherited, answer(derived("Declares", lists: false, fills: true), shape.OfInt));
        Assert.Same(other, answer(derived("Other", lists: true, fills: true), shape.OfText));

        ClassType derived(string name, bool lists, bool fills)
        {
            var type = shape.Fragment.Class(name);
            type.BaseType = shape.Concrete;
            type.BaseAbstractTypes.AddRange(lists ? [shape.OfInt] : []);
            if(fills)
            {
                _ = DeclarationFragments.Method(type, "Pick", shape.Integer);
            }

            return type;
        }

        Method? answer(ClassType type, MistType closing)
        {
            return QualifiedAnswers.Method(CloneDerivation.Empty, type, closing, shape.Slot, shape.SubstitutionAt(shape.Concrete, closing), shape.Interner);
        }
    }

    [Fact]
    public void TheDefaultFillsOnlyTheClosingNoQualifiedMemberFills()
    {
        var shape = new QualifiedFixture(withDefault: true);
        _ = QualifiedFixture.Qualified(shape.Concrete, shape.OfInt, "Pick", shape.Integer);

        var answers = QualifiedAnswers.Call(CloneDerivation.Empty, shape.Concrete, shape.Slot);

        Assert.NotNull(answers);
        Assert.Equal([true, false], answers.Select(answer => answer.Qualified));
        Assert.Same(shape.Slot, answers[1].Member);
        Assert.Empty(shape.Fragment.Run(new ConformanceAnalyzer()));
    }

    [Fact]
    public void AMemberThatImplementsNoSlotOfItsClosing_ClaimsTheSlotItMeant()
    {
        var shape = new QualifiedFixture();
        _ = QualifiedFixture.Qualified(shape.Concrete, shape.OfInt, "Pick", shape.Text);
        _ = QualifiedFixture.Qualified(shape.Concrete, shape.OfText, "Pick", shape.Text);

        Assert.True(QualifiedAnswers.Claims(shape.Concrete, shape.OfInt, "Pick"));
        Assert.Empty(shape.Fragment.Run(new ConformanceAnalyzer()));
        Assert.Equal("MIST0635", Assert.Single(shape.Fragment.Run(new QualifiedMemberAnalyzer())).Number.Value);
    }

    [Fact]
    public void AMemberWhoseQualifierDidNotResolve_ClaimsTheSlotOfItsName()
    {
        var shape = new QualifiedFixture();
        _ = QualifiedFixture.Qualified(shape.Concrete, ErrorType.Instance, "Pick", shape.Integer);

        Assert.True(QualifiedAnswers.Claims(shape.Concrete, shape.OfText, "Pick"));
        Assert.False(QualifiedAnswers.Claims(shape.Concrete, shape.OfText, "Other"));
        Assert.Empty(shape.Fragment.Run(new ConformanceAnalyzer()));
        Assert.Empty(shape.Fragment.Run(new QualifiedMemberAnalyzer()));
    }

    [Fact]
    public void AQualifiedPropertyAnswersThePropertySlotOfItsClosing()
    {
        var shape = new QualifiedFixture();
        var parameter = shape.Contract.TypeParametersList[0];
        var slot = new Property("Count", parameter, DeclarationFragments.Public)
        {
            DeclaringType = shape.Contract,
            Getter = new PropertyAccessor(),
        };
        shape.Contract.PropertiesList.Add(slot);
        shape.Contract.MethodsList.Clear();
        var forInt = QualifiedFixture.QualifiedProperty(shape.Concrete, shape.OfInt, "Count", shape.Integer);
        _ = QualifiedFixture.QualifiedProperty(shape.Concrete, shape.OfText, "Count", shape.Text);
        var fillers = ConformanceAnalyzer.Fillers(shape.Concrete).ToList();

        Assert.Same(forInt, ConformanceAnswers.Property(CloneDerivation.Empty, slot, shape.SubstitutionAt(shape.Concrete, shape.OfInt), fillers, null, shape.Interner, shape.Concrete, shape.OfInt)?.Member);
        Assert.Empty(shape.Fragment.Run(new ConformanceAnalyzer()));
    }
}