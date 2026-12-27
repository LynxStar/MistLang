using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class QualifiedCallAmbiguityTests
{
    [Fact]
    public void AFailedOverloadReportsOnlyTheClosingsThatTied()
    {
        var shape = new QualifiedFixture();
        var third = shape.Interner.GetOrCreateConstructedType(shape.Contract, [shape.Fragment.Built.Type("Int64")]);
        shape.Concrete.BaseAbstractTypes.Add(third);
        var failure = new ErrorExpression(HandBuiltModel.Node(50))
        {
            ClosingAmbiguity = new ClosingAmbiguity("Pick", shape.Concrete, [shape.OfInt, third]),
        };
        var analyzer = new QualifiedMemberAnalyzer();
        var finding = QualifiedMemberAnalyzer.Ambiguity(shape.Fragment.Built.Context(analyzer, new DiagnosticBag(), root: failure), failure);

        Assert.NotNull(finding);
        Assert.Same(failure.Node, finding.At);
        Assert.Equal("MIST0638", finding.Descriptor.Number.Value);
        Assert.Equal(["IG<int>", "IG<long>"], ((SequenceValue)finding.Arguments[2]).Items.Select(item => ((TypeValue)item).Spelling));
    }

    [Fact]
    public void AResolvedDefaultOverloadDoesNotCountADifferentSignature()
    {
        var shape = new QualifiedFixture(withDefault: true);
        shape.Slot.ParametersList.Add(new("value", shape.Slot.ReturnType));
        var site = HandBuiltModel.Node(50);
        var access = new MemberAccessExpression(site, HandBuiltModel.Literal(shape.Concrete), "Pick", shape.Integer);
        var call = new InvocationExpression(site, access, [HandBuiltModel.Literal(shape.Integer)], shape.Integer, shape.Slot, [shape.Integer])
        {
            DefaultClosing = shape.OfInt,
        };

        Assert.Empty(shape.Fragment.Built.Analyze(new QualifiedMemberAnalyzer(), root: call));
    }

    [Fact]
    public void ACallThatOnlyOneQualifiedMemberAnswers_RunsIt()
    {
        var shape = new QualifiedFixture(withDefault: true);
        _ = shape.Concrete.BaseAbstractTypes.Remove(shape.OfText);
        var qualified = QualifiedFixture.Qualified(shape.Concrete, shape.OfInt, "Pick", shape.Integer);

        var answer = Assert.Single(QualifiedAnswers.Call(CloneDerivation.Empty, shape.Concrete, shape.Slot)!);

        Assert.Same(qualified, answer.Member);
        Assert.Null(QualifiedMemberAnalyzer.Ambiguity(CloneDerivation.Empty, shape.Slot, shape.Concrete, HandBuiltModel.Node(50)));
    }

    [Fact]
    public void ACallThatAQualifiedMemberAndADefaultAnswer_IsAmbiguous()
    {
        var shape = new QualifiedFixture(withDefault: true);
        _ = QualifiedFixture.Qualified(shape.Concrete, shape.OfInt, "Pick", shape.Integer);

        var refused = QualifiedMemberAnalyzer.Ambiguity(CloneDerivation.Empty, shape.Slot, shape.Concrete, HandBuiltModel.Node(50));

        Assert.NotNull(refused);
        Assert.Equal("MIST0638", refused.Descriptor.Number.Value);
        Assert.Equal(new NameValue("Pick"), refused.Arguments[0]);
        Assert.Equal(["IG<int>", "IG<string>"], ((SequenceValue)refused.Arguments[2]).Items.Select(item => ((TypeValue)item).Spelling));
    }

    [Fact]
    public void ACallThatTwoQualifiedMembersAnswer_IsAmbiguous()
    {
        var shape = new QualifiedFixture();
        _ = QualifiedFixture.Qualified(shape.Concrete, shape.OfInt, "Pick", shape.Integer);
        _ = QualifiedFixture.Qualified(shape.Concrete, shape.OfText, "Pick", shape.Text);

        Assert.Equal(2, QualifiedAnswers.Call(CloneDerivation.Empty, shape.Concrete, shape.Slot)?.Count);
        Assert.NotNull(QualifiedMemberAnalyzer.Ambiguity(CloneDerivation.Empty, shape.Slot, shape.Concrete, HandBuiltModel.Node(50)));
    }

    [Fact]
    public void ACallThatAQualifiedMemberAndAWithMappingAnswer_IsAmbiguous()
    {
        var shape = new QualifiedFixture();
        _ = shape.Concrete.BaseAbstractTypes.Remove(shape.OfText);
        var qualified = QualifiedFixture.Qualified(shape.Concrete, shape.OfInt, "Pick", shape.Integer);
        var mapped = DeclarationFragments.Method(shape.Concrete, "PickText", shape.Text);
        shape.Concrete.ConformancesList.Add(new ConformanceDeclaration(
            shape.Concrete, shape.OfText, "Ambiguity", [new MethodMapping(mapped, shape.Slot, shape.OfText)], [], HandBuiltModel.Node(70)));

        var answers = QualifiedAnswers.Call(CloneDerivation.Empty, shape.Concrete, shape.Slot);

        Assert.NotNull(answers);
        Assert.Equal([qualified, mapped], answers.Select(answer => answer.Member));
        Assert.Equal("MIST0638", QualifiedMemberAnalyzer.Ambiguity(CloneDerivation.Empty, shape.Slot, shape.Concrete, HandBuiltModel.Node(50))?.Descriptor.Number.Value);
    }

    [Fact]
    public void ADefaultOfAnAbstractWhoseOtherSlotIsQualified_IsAmbiguousAtTwoClosings()
    {
        var shape = new QualifiedFixture();
        var twice = QualifiedFixture.Default(shape.Contract, "Twice", shape.Integer);
        _ = QualifiedFixture.Qualified(shape.Concrete, shape.OfInt, "Pick", shape.Integer);

        var answers = QualifiedAnswers.Call(CloneDerivation.Empty, shape.Concrete, twice);

        Assert.NotNull(answers);
        Assert.All(answers, answer => Assert.Same(twice, answer.Member));
        Assert.Equal(2, answers.Count);
        Assert.Equal("MIST0638", QualifiedMemberAnalyzer.Ambiguity(CloneDerivation.Empty, twice, shape.Concrete, HandBuiltModel.Node(50))?.Descriptor.Number.Value);
    }

    [Fact]
    public void ADefaultOfAnAbstractWhoseOtherSlotIsQualified_RunsAtOneClosing()
    {
        var shape = new QualifiedFixture();
        _ = shape.Concrete.BaseAbstractTypes.Remove(shape.OfText);
        var twice = QualifiedFixture.Default(shape.Contract, "Twice", shape.Integer);
        _ = QualifiedFixture.Qualified(shape.Concrete, shape.OfInt, "Pick", shape.Integer);

        var answer = Assert.Single(QualifiedAnswers.Call(CloneDerivation.Empty, shape.Concrete, twice)!);

        Assert.False(answer.Qualified);
        Assert.Null(QualifiedMemberAnalyzer.Ambiguity(CloneDerivation.Empty, twice, shape.Concrete, HandBuiltModel.Node(50)));
    }

    [Fact]
    public void ACallOfAPlainMember_IsOrdinaryLookup()
    {
        var shape = new QualifiedFixture();
        var plain = DeclarationFragments.Method(shape.Concrete, "Pick", shape.Integer);
        _ = QualifiedFixture.Qualified(shape.Concrete, shape.OfText, "Pick", shape.Text);

        Assert.Null(QualifiedAnswers.Call(CloneDerivation.Empty, shape.Concrete, plain));
        Assert.Null(QualifiedMemberAnalyzer.Ambiguity(CloneDerivation.Empty, plain, shape.Concrete, HandBuiltModel.Node(50)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ADefaultReachedAtTwoClosings_IsAmbiguousOnConcreteAndConstrainedReceivers(bool constrained)
    {
        var shape = new QualifiedFixture();
        var name = QualifiedFixture.Default(shape.Contract, "Name", shape.Text);
        var parameter = new TypeParameter("T", 0, shape.Concrete.Scope, null);
        parameter.ConstraintsList.Add(new TypeConstraint(shape.Concrete));
        var receiver = constrained ? (MistType)parameter : shape.Concrete;
        var at = HandBuiltModel.Node(50);

        var refused = QualifiedMemberAnalyzer.Ambiguity(CloneDerivation.Empty, name, receiver, at);

        Assert.NotNull(refused);
        Assert.Same(at, refused.At);
        Assert.Equal("MIST0638", refused.Descriptor.Number.Value);
        Assert.Equal(["IG<int>", "IG<string>"], ((SequenceValue)refused.Arguments[2]).Items.Select(item => ((TypeValue)item).Spelling));
        Assert.Null(QualifiedMemberAnalyzer.Ambiguity(CloneDerivation.Empty, name, shape.OfInt, at));
    }

    [Fact]
    public void MatchingDefaultsFromDifferentAbstracts_CompeteUntilAnInheritedMemberAnswersBoth()
    {
        var shape = new QualifiedFixture();
        _ = shape.Concrete.BaseAbstractTypes.Remove(shape.OfText);
        var name = QualifiedFixture.Default(shape.Contract, "Name", shape.Text);
        var other = shape.Fragment.Abstract("INamed");
        _ = QualifiedFixture.Default(other, "Name", shape.Text);
        shape.Concrete.BaseAbstractTypes.Add(other);
        var at = HandBuiltModel.Node(50);

        var refused = QualifiedMemberAnalyzer.Ambiguity(CloneDerivation.Empty, name, shape.Concrete, at);

        Assert.NotNull(refused);
        Assert.Equal(["IG<int>", "INamed"], ((SequenceValue)refused.Arguments[2]).Items.Select(item => ((TypeValue)item).Spelling));

        var parent = shape.Fragment.Class("Parent");
        _ = DeclarationFragments.Method(parent, "Name", shape.Text);
        shape.Concrete.BaseType = parent;

        Assert.Null(QualifiedMemberAnalyzer.Ambiguity(CloneDerivation.Empty, name, shape.Concrete, at));
    }

    [Fact]
    public void ACallThroughAClosing_IsNotACallOnTheType()
    {
        var shape = new QualifiedFixture(withDefault: true);
        _ = QualifiedFixture.Qualified(shape.Concrete, shape.OfInt, "Pick", shape.Integer);

        Assert.Null(QualifiedAnswers.Call(CloneDerivation.Empty, shape.OfInt, shape.Slot));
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

        _ = Assert.Single(QualifiedAnswers.Call(CloneDerivation.Empty, shape.Concrete, slot)!);

        _ = QualifiedFixture.QualifiedProperty(shape.Concrete, shape.OfText, "Count", shape.Text);

        Assert.Equal("MIST0638", QualifiedMemberAnalyzer.Ambiguity(CloneDerivation.Empty, slot, shape.Concrete, HandBuiltModel.Node(50))?.Descriptor.Number.Value);
    }
}