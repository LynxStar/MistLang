using Mist.ProgramAnalysis.Facts;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.RuntimeDependentValues;

/// <summary>
/// A conversion into a closing of an abstract with a dependent slot (runtime-dependent-values Requirement 11).
/// A capture's closings are counted in Stage 5, where the refinement it keeps is known.
/// </summary>
[Trait("Tier", "1")]
public sealed class AbstractClosingDecisionTests
{
    private readonly HandBuiltSlots slots = new();
    private readonly FlowGraphs graphs = new();
    private readonly FactReading reading;
    private readonly AbstractType sized;
    private readonly ClassType both;
    private readonly ClassType pair;
    private readonly SlotCapture first;
    private readonly Value n;

    public AbstractClosingDecisionTests()
    {
        reading = new FactReading(graphs);
        sized = (AbstractType)HandBuiltSlots.Generic(new AbstractType("ISized<>", "Probe", new Scope(null), null, null), "N", slots.Int);
        both = Implementing("Both", 1, 2);
        pair = Implementing("Pair", 12, 20);
        first = slots.Capture(new LocalVariable("n", slots.Int));
        n = graphs.FactValues.Create(slots.Int, "n", HandBuiltModel.Node());
    }

    private ClassType Implementing(string name, params long[] values)
    {
        var type = HandBuiltModel.Class(name);

        foreach(var value in values)
        {
            type.BaseAbstractTypes.Add(slots.Closed(sized, slots.Literal(value)));
        }

        return type;
    }

    private RefinementArgument Between(long low, long high, string name)
    {
        return new RefinementArgument(slots.Int, slots.Refinements.Between(slots.Int, low, high, name), null);
    }

    private FactState Kept(long low, long high)
    {
        return FactState.Empty with
        {
            Bindings = Bindings.Empty.Set(first, n),
            Kept = FactState.Empty.Kept.SetItem(first, new IntegralSet([new IntegralInterval(low, high)])),
        };
    }

    private static NewExpression Created(IMistType type)
    {
        return new NewExpression(HandBuiltModel.Node(), type, [], null, [], null);
    }

    private static string[] Closings(IEnumerable<IMistType> closings)
    {
        return [.. closings.Select(TypeDisplay.Mist)];
    }

    [Fact]
    public void ANewOfAClassWithTwoClosingsIsAmbiguousIntoAnUnknownSlotAndFitsALiteralOne()
    {
        var unknown = ConversionClassifier.IntoAbstract(both, slots.Closed(sized, new UnknownValueType(slots.Int)), created: true);
        var two = ConversionClassifier.IntoAbstract(both, slots.Closed(sized, slots.Literal(2)), created: true);

        Assert.Equal(AbstractConversionKind.Ambiguous, unknown?.Kind);
        Assert.Equal(["ISized<1>", "ISized<2>"], Closings(unknown!.Closings.Select(each => each.Closing)));
        Assert.Equal(AbstractConversionKind.Fits, two?.Kind);
        Assert.Equal(["ISized<2>"], Closings(two!.Closings.Select(each => each.Closing)));
    }

    [Fact]
    public void ARefinementThatAdmitsOneClosingFitsItAndOneThatAdmitsTwoIsAmbiguous()
    {
        var above = ConversionClassifier.IntoAbstract(both, slots.Closed(sized, Between(2, 9, "Above1")), created: true);
        var wide = ConversionClassifier.IntoAbstract(both, slots.Closed(sized, Between(0, 9, "Nat")), created: true);

        Assert.Equal(AbstractConversionKind.Fits, above?.Kind);
        Assert.Equal(["ISized<2>"], Closings(above!.Closings.Select(each => each.Closing)));
        Assert.Equal(AbstractConversionKind.Ambiguous, wide?.Kind);
    }

    [Fact]
    public void AClassWhoseExactClassIsUnknownConvertsOnlyToALiteralSlot()
    {
        var one = Implementing("One", 1);
        var sealedOne = Implementing("SealedOne", 1);
        sealedOne.Modifiers = new MemberModifiers { IsSealed = true };
        var unknown = slots.Closed(sized, new UnknownValueType(slots.Int));

        Assert.Equal(AbstractConversionKind.NeedsExactClass, ConversionClassifier.IntoAbstract(one, unknown, created: false)?.Kind);
        Assert.Equal(AbstractConversionKind.Fits, ConversionClassifier.IntoAbstract(one, slots.Closed(sized, slots.Literal(1)), created: false)?.Kind);
        Assert.Equal(AbstractConversionKind.Fits, ConversionClassifier.IntoAbstract(one, unknown, created: true)?.Kind);
        Assert.Equal(AbstractConversionKind.Fits, ConversionClassifier.IntoAbstract(sealedOne, unknown, created: false)?.Kind);
    }

    [Fact]
    public void ACaptureIsCountedInStageFiveAndAClosingOfTheSameAbstractIsJudgedThere()
    {
        var target = slots.Closed(sized, first.Value);

        Assert.Equal(AbstractConversionKind.Counted, ConversionClassifier.IntoAbstract(both, target, created: true)?.Kind);
        Assert.Equal(AbstractConversionKind.Same, ConversionClassifier.IntoAbstract(slots.Closed(sized, slots.Literal(3)), target, created: false)?.Kind);
        Assert.Null(ConversionClassifier.IntoAbstract(HandBuiltModel.Class("Plain"), target, created: true));
        Assert.Null(ConversionClassifier.IntoAbstract(both, both, created: true));
    }

    [Fact]
    public void TheClosingsACaptureKeepsAreCountedAndExactlyOneMustFit()
    {
        var target = slots.Closed(sized, first.Value);

        var ambiguous = SlotIdentity.Judge(Kept(11, 29), Created(pair), target, reading);
        var known = SlotIdentity.Judge(Kept(12, 12), Created(pair), target, reading);

        Assert.Equal(UnprovenKind.Ambiguous, ambiguous?.Kind);
        Assert.Equal(["ISized<12>", "ISized<20>"], Closings(ambiguous!.Closings));
        Assert.Null(known);
    }

    [Fact]
    public void AHeldClassWhoseExactClassIsUnknownNeedsTheCaptureToNameOneValue()
    {
        var unproven = SlotIdentity.Judge(Kept(11, 29), HandBuiltRefinements.Local(pair, "p"), slots.Closed(sized, first.Value), reading);

        Assert.Equal(UnprovenKind.NeedsExactClass, unproven?.Kind);
    }

    [Fact]
    public void AnEnumEntersAClosingAsTheClassItHolds()
    {
        var one = Implementing("One", 1);
        var sealedOne = Implementing("SealedOne", 1);
        sealedOne.Modifiers = new MemberModifiers { IsSealed = true };
        var unknown = slots.Closed(sized, new UnknownValueType(slots.Int));
        var open = EnumOver(one);
        var alternatives = slots.Refinements.Built.Interner.GetOrCreateUnionType([open, unknown]);

        Assert.Equal(UnprovenKind.NeedsExactClass, Entering(open, unknown)?.Kind);
        Assert.Equal(UnprovenKind.NeedsExactClass, Entering(EnumOver(open), unknown)?.Kind);
        Assert.Null(Entering(EnumOver(sealedOne), unknown));
        Assert.Null(Entering(open, slots.Closed(sized, slots.Literal(1))));
        Assert.Null(Entering(open, alternatives));
        Assert.True(SlotIdentity.Owes(open, unknown));
        Assert.False(SlotIdentity.Owes(open, open));
    }

    [Fact]
    public void ASlotOfTheClassAnEnumHoldsIsJudgedByItsRefinement()
    {
        var cell = (ClassType)HandBuiltSlots.Generic(HandBuiltModel.Class("Cell"), "N", slots.Int);
        var held = EnumOver(slots.Closed(cell, Between(1, 5, "Low")));

        Assert.Null(Entering(held, slots.Closed(cell, Between(0, 9, "Digit"))));
        Assert.Equal(UnprovenKind.Slot, Entering(held, slots.Closed(cell, slots.Literal(3)))?.Kind);
    }

    [Fact]
    public void AnEnumNestedInAGenericEntersAClosingAsTheClassItHolds()
    {
        var box = HandBuiltSlots.Generic(HandBuiltModel.Class("Box"), "N", slots.Int);
        var level = new EnumType("Level", "Probe", null, (ClassType)box, null) { UnderlyingType = Implementing("One", 1), Assembly = new MistAssembly("Probe", MistAssemblyKind.Self) };
        var closed = slots.Refinements.Built.Interner.GetOrCreateConstructedType(level, [], slots.Closed(box, slots.Literal(2)));

        Assert.Equal(UnprovenKind.NeedsExactClass, Entering(closed, slots.Closed(sized, new UnknownValueType(slots.Int)))?.Kind);
        Assert.Null(Entering(closed, slots.Closed(sized, slots.Literal(1))));
        Assert.Null(Entering(closed, closed));
    }

    private UnprovenSlot? Entering(IMistType source, IMistType target)
    {
        return SlotIdentity.Judge(FactState.Empty, HandBuiltRefinements.Local(source, "e"), target, reading);
    }

    private static EnumType EnumOver(IMistType underlying)
    {
        var type = HandBuiltModel.Enum("Named", underlying);
        type.Assembly = new MistAssembly("Probe", MistAssemblyKind.Self);
        return type;
    }

    [Fact]
    public void AValueHeldAsAClosingNeverWidensAndTheRefusalSuggestsTheMethodOverTheSlot()
    {
        var range = slots.Closed(sized, Between(11, 29, "Range"));

        var widened = SlotIdentity.Judge(FactState.Empty, HandBuiltRefinements.Local(slots.Closed(sized, slots.Literal(15)), "s"), range, reading);

        Assert.Equal(UnprovenKind.Widens, widened?.Kind);
        Assert.Equal("void Use<N:Range>(ISized<N> s)", widened?.Suggestion);
        Assert.Null(SlotIdentity.Judge(FactState.Empty, HandBuiltRefinements.Local(slots.Closed(sized, slots.Literal(15)), "s"), slots.Closed(sized, slots.Literal(15)), reading));
    }

    [Fact]
    public void ADefaultCalledOnAClassThatLeavesItToSeveralClosingsNamesThemAndOneTheClassAnswersOrAClosingNamesDoesNot()
    {
        var size = Default(sized);
        var answering = Implementing("Answering", 1, 2);
        answering.MethodsList.Add(Size(answering));
        var holding = new TypeParameter("T", 0, new Scope(null), HandBuiltModel.Class("Caller"));
        holding.ConstraintsList.Add(new TypeConstraint(both));

        Assert.Equal(["ISized<1>", "ISized<2>"], Closings(AbstractDefaultCallAnalyzer.Ambiguous(CloneDerivation.Empty, size, both)));
        Assert.Equal(["ISized<1>", "ISized<2>"], Closings(AbstractDefaultCallAnalyzer.Ambiguous(CloneDerivation.Empty, size, holding)));
        Assert.Empty(AbstractDefaultCallAnalyzer.Ambiguous(CloneDerivation.Empty, size, Implementing("One", 3)));
        Assert.Empty(AbstractDefaultCallAnalyzer.Ambiguous(CloneDerivation.Empty, size, answering));
        Assert.Empty(AbstractDefaultCallAnalyzer.Ambiguous(CloneDerivation.Empty, size, slots.Closed(sized, slots.Literal(1))));
    }

    [Theory]
    [InlineData("3")]
    [InlineData("Range")]
    [InlineData("unknown")]
    public void AnInheritingAbstractNamesBothClosingsUsingTheHeldArguments(string argument)
    {
        var size = Default(sized);
        var middle = (AbstractType)HandBuiltSlots.Generic(new AbstractType("IMiddle<>", "Probe", new Scope(null), null, null), "M", slots.Int);
        middle.BaseAbstractTypes.Add(slots.Closed(sized, middle.TypeParametersList[0]));
        var derived = (AbstractType)HandBuiltSlots.Generic(new AbstractType("IDerived<>", "Probe", new Scope(null), null, null), "D", slots.Int);
        derived.BaseAbstractTypes.Add(slots.Closed(middle, derived.TypeParametersList[0]));
        derived.BaseAbstractTypes.Add(slots.Closed(sized, slots.Literal(1)));
        var value = argument switch
        {
            "3" => (IMistType)slots.Literal(3),
            "Range" => Between(3, 9, "Range"),
            _ => UnknownType.Instance,
        };

        Assert.Equal([$"ISized<{argument}>", "ISized<1>"], Closings(AbstractDefaultCallAnalyzer.Ambiguous(CloneDerivation.Empty, size, slots.Closed(derived, value))));
        Assert.Empty(AbstractDefaultCallAnalyzer.Ambiguous(CloneDerivation.Empty, size, slots.Closed(derived, slots.Literal(1))));
        Assert.Empty(AbstractDefaultCallAnalyzer.Ambiguous(CloneDerivation.Empty, size, slots.Closed(middle, value)));
        Assert.Empty(AbstractDefaultCallAnalyzer.Ambiguous(CloneDerivation.Empty, Default(derived), slots.Closed(derived, value)));
    }

    [Fact]
    public void AnOptionalOrConstraintKeepsTheInheritedAbstractsClosings()
    {
        var size = Default(sized);
        var derived = new AbstractType("IBoth", "Probe", new Scope(null), null, null);
        derived.BaseAbstractTypes.AddRange([slots.Closed(sized, slots.Literal(1)), slots.Closed(sized, slots.Literal(2))]);
        var holding = new TypeParameter("T", 0, new Scope(null), HandBuiltModel.Class("Caller"));
        holding.ConstraintsList.Add(new TypeConstraint(HandBuiltModel.Class("UnrelatedBase")));
        holding.ConstraintsList.Add(new TypeConstraint(derived));
        var optional = slots.Refinements.Built.Interner.GetOrCreateUnionType([derived, slots.Refinements.Built.Type("Void")]);

        Assert.Equal(["ISized<1>", "ISized<2>"], Closings(AbstractDefaultCallAnalyzer.Ambiguous(CloneDerivation.Empty, size, optional)));
        Assert.Equal(["ISized<1>", "ISized<2>"], Closings(AbstractDefaultCallAnalyzer.Ambiguous(CloneDerivation.Empty, size, holding)));
    }

    [Fact]
    public void ConstraintsCollectEveryDistinctClosingOfTheCalledAbstract()
    {
        var size = Default(sized);
        var firstClosing = slots.Closed(sized, slots.Literal(1));
        var firstBranch = new AbstractType("IFirst", "Probe", new Scope(null), null, null);
        firstBranch.BaseAbstractTypes.Add(firstClosing);
        var secondBranch = new AbstractType("ISecond", "Probe", new Scope(null), null, null);
        secondBranch.BaseAbstractTypes.Add(slots.Closed(sized, slots.Literal(2)));
        var thirdBranch = new AbstractType("IThird", "Probe", new Scope(null), null, null);
        thirdBranch.BaseAbstractTypes.AddRange([slots.Closed(sized, slots.Literal(3)), firstClosing]);
        var holding = new TypeParameter("T", 0, new Scope(null), HandBuiltModel.Class("Caller"));
        holding.ConstraintsList.AddRange([new TypeConstraint(firstBranch), new TypeConstraint(firstClosing)]);

        Assert.Empty(AbstractDefaultCallAnalyzer.Ambiguous(CloneDerivation.Empty, size, holding));
        holding.ConstraintsList.Add(new TypeConstraint(secondBranch));
        Assert.Equal(["ISized<1>", "ISized<2>"], Closings(AbstractDefaultCallAnalyzer.Ambiguous(CloneDerivation.Empty, size, holding)));
        holding.ConstraintsList.Add(new TypeConstraint(thirdBranch));
        Assert.Equal(["ISized<1>", "ISized<2>", "ISized<3>"], Closings(AbstractDefaultCallAnalyzer.Ambiguous(CloneDerivation.Empty, size, holding)));
    }

    [Fact]
    public void ClassAndAbstractConstraintsContributeClosingsToTheSameDecision()
    {
        var size = Default(sized);
        var firstClass = HandBuiltModel.Class("First");
        firstClass.BaseType = Implementing("Base", 1);
        var secondBranch = new AbstractType("ISecond", "Probe", new Scope(null), null, null);
        secondBranch.BaseAbstractTypes.Add(slots.Closed(sized, slots.Literal(2)));
        var holding = new TypeParameter("T", 0, new Scope(null), HandBuiltModel.Class("Caller"));
        holding.ConstraintsList.AddRange([new TypeConstraint(firstClass), new TypeConstraint(secondBranch)]);

        Assert.Equal(["ISized<1>", "ISized<2>"], Closings(AbstractDefaultCallAnalyzer.Ambiguous(CloneDerivation.Empty, size, holding)));

        secondBranch.BaseAbstractTypes.Add(slots.Closed(sized, slots.Literal(3)));
        Assert.Equal(["ISized<1>", "ISized<2>", "ISized<3>"], Closings(AbstractDefaultCallAnalyzer.Ambiguous(CloneDerivation.Empty, size, holding)));

        firstClass.MethodsList.Add(Size(firstClass));
        Assert.Empty(AbstractDefaultCallAnalyzer.Ambiguous(CloneDerivation.Empty, size, holding));
    }

    [Fact]
    public void AClosingReachedThroughADiamondAndDirectlyStillHasOneDefault()
    {
        var size = Default(sized);
        var left = new AbstractType("ILeft", "Probe", new Scope(null), null, null);
        var right = new AbstractType("IRight", "Probe", new Scope(null), null, null);
        left.BaseAbstractTypes.Add(slots.Closed(sized, slots.Literal(1)));
        right.BaseAbstractTypes.Add(slots.Closed(sized, slots.Literal(1)));
        var derived = new AbstractType("IDerived", "Probe", new Scope(null), null, null);
        derived.BaseAbstractTypes.AddRange([left, right, slots.Closed(sized, slots.Literal(1))]);

        Assert.Null(AbstractClosingCalls.Judge(CloneDerivation.Empty, size, derived));
        right.BaseAbstractTypes.Add(slots.Closed(sized, slots.Literal(2)));
        var ambiguity = Assert.NotNull(AbstractClosingCalls.Judge(CloneDerivation.Empty, size, derived));
        Assert.Equal(["ISized<1>", "ISized<2>"], Closings(ambiguity.Closings));
    }

    [Fact]
    public void RefinementsOfTheSameDomainKeepTheirOwnClosingIdentity()
    {
        var size = Default(sized);
        var low = Between(1, 5, "Low");
        var high = Between(6, 10, "High");
        var derived = new AbstractType("IDerived", "Probe", new Scope(null), null, null);
        derived.BaseAbstractTypes.AddRange([
            slots.Closed(sized, low),
            slots.Closed(sized, new RefinementArgument(slots.Int, low.Refinement, null)),
            slots.Closed(sized, high),
            slots.Closed(sized, new UnknownValueType(slots.Int)),
        ]);

        var ambiguity = Assert.NotNull(AbstractClosingCalls.Judge(CloneDerivation.Empty, size, derived));
        Assert.Equal(["ISized<Low>", "ISized<High>"], Closings(ambiguity.Closings.Take(2)));
        var unknown = Assert.Single(ambiguity.Closings.Skip(2));
        _ = Assert.IsType<UnknownValueType>(Assert.Single(unknown.TypeArguments));
    }

    [Fact]
    public void AnInheritedAnswerCoversBothClosingsEvenWhenOneIsAlsoReachedDirectly()
    {
        var size = Default(sized);
        var shared = new AbstractType("IShared", "Probe", new Scope(null), null, null);
        shared.BaseAbstractTypes.AddRange([slots.Closed(sized, slots.Literal(1)), slots.Closed(sized, slots.Literal(2))]);
        var answer = Default(shared);
        var left = new AbstractType("ILeft", "Probe", new Scope(null), null, null);
        var right = new AbstractType("IRight", "Probe", new Scope(null), null, null);
        left.BaseAbstractTypes.Add(shared);
        right.BaseAbstractTypes.Add(shared);
        var derived = new AbstractType("IDerived", "Probe", new Scope(null), null, null);
        derived.BaseAbstractTypes.AddRange([left, right, slots.Closed(sized, slots.Literal(1))]);

        Assert.Null(AbstractClosingCalls.Judge(CloneDerivation.Empty, size, derived));
        Assert.Null(AbstractClosingCalls.Judge(CloneDerivation.Empty, answer, derived));

        derived.BaseAbstractTypes.Add(slots.Closed(sized, slots.Literal(3)));
        var ambiguity = Assert.NotNull(AbstractClosingCalls.Judge(CloneDerivation.Empty, size, derived));
        Assert.Equal(["ISized<1>", "ISized<2>", "ISized<3>"], Closings(ambiguity.Closings));
    }

    [Fact]
    public void TwoUnrelatedDeclarationsThatEachAnswerBothClosingsAreStillDifferentAnswers()
    {
        var size = Default(sized);
        var first = slots.Closed(sized, slots.Literal(1));
        var second = slots.Closed(sized, slots.Literal(2));
        var left = new AbstractType("ILeft", "Probe", new Scope(null), null, null);
        var right = new AbstractType("IRight", "Probe", new Scope(null), null, null);
        left.BaseAbstractTypes.AddRange([first, second]);
        right.BaseAbstractTypes.AddRange([first, second]);
        _ = Default(left);
        _ = Default(right);
        var derived = new AbstractType("IDerived", "Probe", new Scope(null), null, null);
        derived.BaseAbstractTypes.AddRange([left, right]);

        var ambiguity = Assert.NotNull(AbstractClosingCalls.Judge(CloneDerivation.Empty, size, derived));
        Assert.Equal(["ISized<1>", "ISized<2>"], Closings(ambiguity.Closings));
    }

    [Fact]
    public void AnInheritedDeclarationThatAnswersOneBranchLeavesTheOtherClosing()
    {
        _ = Default(sized);
        var firstClosing = slots.Closed(sized, slots.Literal(1));
        var secondClosing = slots.Closed(sized, slots.Literal(2));
        var left = new AbstractType("ILeft", "Probe", new Scope(null), null, null);
        left.BaseAbstractTypes.Add(firstClosing);
        var leftAnswer = Default(left);
        var derived = new AbstractType("IBoth", "Probe", new Scope(null), null, null);
        derived.BaseAbstractTypes.AddRange([left, secondClosing]);
        var overload = Generic(left, "Size", 1);

        var ambiguity = Assert.NotNull(AbstractClosingCalls.Judge(CloneDerivation.Empty, leftAnswer, derived));

        Assert.Same(sized, ambiguity.Definition);
        Assert.Equal(["ISized<1>", "ISized<2>"], Closings(ambiguity.Closings));
        Assert.Null(AbstractClosingCalls.Judge(CloneDerivation.Empty, overload, derived));
        derived.BaseAbstractTypes[1] = firstClosing;
        Assert.Null(AbstractClosingCalls.Judge(CloneDerivation.Empty, leftAnswer, derived));

        derived.BaseAbstractTypes[1] = secondClosing;
        Assert.Null(AbstractClosingCalls.Judge(CloneDerivation.Empty, Default(derived), derived));
        Assert.Null(AbstractClosingCalls.Judge(CloneDerivation.Empty, leftAnswer, derived));
    }

    [Fact]
    public void AGenericBranchCanGiveDifferentAnswersAtDifferentClosingsOfItsDeclaration()
    {
        sized.TypeParametersList.Add(new TypeParameter("T", 1, sized.Scope, sized));
        _ = Default(sized);
        var branch = new AbstractType("IBranch<>", "Probe", new Scope(null), null, null);
        var element = new TypeParameter("T", 0, branch.Scope, branch);
        branch.TypeParametersList.Add(element);
        branch.BaseAbstractTypes.Add(new ConstructedType(sized, [slots.Literal(1), element]));
        var answer = Default(branch);
        var derived = new AbstractType("IBoth", "Probe", new Scope(null), null, null);
        derived.BaseAbstractTypes.AddRange([slots.Closed(branch, slots.Int), slots.Closed(branch, slots.Refinements.Built.Type("String"))]);

        var ambiguity = Assert.NotNull(AbstractClosingCalls.Judge(CloneDerivation.Empty, answer, derived));

        Assert.Same(sized, ambiguity.Definition);
        Assert.Equal(["ISized<1, int>", "ISized<1, string>"], Closings(ambiguity.Closings));
    }

    [Fact]
    public void AnotherAbstractsDefaultOfTheSameSignatureRivalsADefaultUnlessNeitherHasADependentSlot()
    {
        var size = Default(sized);
        var told = new AbstractType("ITold", "Probe", new Scope(null), null, null);
        var tell = Default(told);
        var plain = new AbstractType("IPlain", "Probe", new Scope(null), null, null);
        var plainSize = Default(plain);
        var rivalled = Implementing("Rivalled", 2);
        rivalled.BaseAbstractTypes.Insert(0, told);
        var answering = Implementing("Answering", 2);
        answering.BaseAbstractTypes.Insert(0, told);
        answering.MethodsList.Add(Size(answering));
        var typeRouted = HandBuiltModel.Class("TypeRouted");
        typeRouted.BaseAbstractTypes.Add(told);
        typeRouted.BaseAbstractTypes.Add(plain);

        Assert.Equal(["ISized<2>", "ITold"], Closings(AbstractDefaultCallAnalyzer.Rivals(CloneDerivation.Empty, size, rivalled)));
        Assert.Equal(["ITold", "ISized<2>"], Closings(AbstractDefaultCallAnalyzer.Rivals(CloneDerivation.Empty, tell, rivalled)));
        Assert.Empty(AbstractDefaultCallAnalyzer.Rivals(CloneDerivation.Empty, size, Implementing("Alone", 2)));
        Assert.Empty(AbstractDefaultCallAnalyzer.Rivals(CloneDerivation.Empty, tell, answering));
        Assert.Empty(AbstractDefaultCallAnalyzer.Rivals(CloneDerivation.Empty, plainSize, typeRouted));
        Assert.Empty(AbstractDefaultCallAnalyzer.Ambiguous(CloneDerivation.Empty, size, rivalled));
    }

    [Fact]
    public void AGenericDefaultRivalsAnotherOfTheSameParametersByTheirTypeParametersPositionsAndNotOfAnotherArity()
    {
        var picked = Generic(sized, "Pick", 1);
        var told = new AbstractType("ITold", "Probe", new Scope(null), null, null);
        var tell = Generic(told, "Pick", 1);
        var wide = new AbstractType("IWide", "Probe", new Scope(null), null, null);
        _ = Generic(wide, "Pick", 2);
        var rivalled = Implementing("Rivalled", 2);
        rivalled.BaseAbstractTypes.Insert(0, told);
        var widened = Implementing("Widened", 2);
        widened.BaseAbstractTypes.Insert(0, wide);

        Assert.Equal(["ISized<2>", "ITold"], Closings(AbstractDefaultCallAnalyzer.Rivals(CloneDerivation.Empty, picked, rivalled)));
        Assert.Equal(["ITold", "ISized<2>"], Closings(AbstractDefaultCallAnalyzer.Rivals(CloneDerivation.Empty, tell, rivalled)));
        Assert.Empty(AbstractDefaultCallAnalyzer.Rivals(CloneDerivation.Empty, picked, widened));
    }

    private Method Generic(MemberType owner, string name, int arity)
    {
        var method = new Method(name, slots.Int, [], new MemberModifiers { Accessibility = Accessibility.Public })
        {
            DeclaringType = owner,
            Scope = owner.Scope,
            Body = HandBuiltModel.Block(new ReturnStatement(HandBuiltModel.Literal(slots.Int, 1L), slots.Int)),
        };

        for(var i = 0; i < arity; i++)
        {
            var parameter = new TypeParameter($"T{i}", i, owner.Scope, null) { DeclaringMethod = method };
            method.TypeParametersList.Add(parameter);
            method.ParametersList.Add(new Parameter($"x{i}", parameter));
        }

        owner.MethodsList.Add(method);
        return method;
    }

    private Method Default(MemberType owner)
    {
        var method = Size(owner);
        owner.MethodsList.Add(method);
        return method;
    }

    private Method Size(MemberType owner)
    {
        return new Method("Size", slots.Int, [], new MemberModifiers { Accessibility = Accessibility.Public })
        {
            DeclaringType = owner,
            Scope = owner.Scope,
            Body = HandBuiltModel.Block(new ReturnStatement(HandBuiltModel.Literal(slots.Int, 1L), slots.Int)),
        };
    }
}