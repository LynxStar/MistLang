using System.Reflection;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "1")]
public sealed class TupleTargetTests
{
    private readonly ClassType a = HandBuiltModel.Class("A");
    private readonly ClassType b = HandBuiltModel.Class("B");
    private readonly ClassType c = HandBuiltModel.Class("C");
    private readonly ClassType d = HandBuiltModel.Class("D");
    private readonly ScriptedTupleFacts facts = new();

    [Fact]
    public void OnlyTheSelectedAssemblyProvidesTupleTargeting()
    {
        var target = typeof(TupleTargetTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "ProgramModelTarget").Value;
        var compiler = typeof(TupleLiteralConversion).Assembly;

        foreach(var type in new[] { typeof(TupleTargets), typeof(TupleArguments), typeof(ITupleFacts), typeof(ITupleTrials), typeof(ITupleElementRule) })
        {
            Assert.Equal(target, type.Assembly.GetName().Name);
            Assert.Equal(target == compiler.GetName().Name, compiler.GetType(type.FullName!) is not null);
        }
    }

    [Fact]
    public void SlotsAreTheElementsOfTheNormalizedTupleOfThatArityWithoutASpread()
    {
        var written = HandBuiltModel.Class("Written");
        var pair = new TupleType([a, b]);
        facts.Normal[written] = pair;
        var spread = new TupleType([a, c]);
        _ = facts.Spreads.Add(c);

        Assert.Same(pair.ElementTypes, TupleTargets.Slots(2, written, facts));
        Assert.Null(TupleTargets.Slots(1, written, facts));
        Assert.Null(TupleTargets.Slots(3, written, facts));
        Assert.Null(TupleTargets.Slots(2, spread, facts));
        Assert.Null(TupleTargets.Slots(2, a, facts));
        Assert.Null(TupleTargets.Slots(2, new UnionType([pair, a]), facts));
    }

    [Theory]
    [InlineData(2, true)]
    [InlineData(3, true)]
    [InlineData(4, false)]
    public void AUnionHasSlotsWhenAnyConstituentDoes(int arity, bool expected)
    {
        var written = HandBuiltModel.Class("Written");
        facts.Normal[written] = new UnionType([a, new TupleType([a, b]), new TupleType([a, b, c])]);

        Assert.Equal(expected, TupleTargets.HasSlots(arity, written, facts));
        Assert.Equal(arity == 2, TupleTargets.HasSlots(arity, new TupleType([a, b]), facts));
    }

    [Fact]
    public void ALoneTargetIsReturnedAsWrittenAndAUnionGivesItsOwnConstituent()
    {
        var written = HandBuiltModel.Class("Written");
        var member = HandBuiltModel.Class("Member");
        facts.Normal[written] = facts.Normal[member] = new TupleType([c, c]);
        facts.Kinds[(a, c)] = facts.Kinds[(b, c)] = ElementConversion.Implicit;
        var literal = Pair(Value(a), Value(b));

        Assert.Same(written, TupleTargets.Target(literal, written, facts, null, null));
        Assert.Same(member, TupleTargets.Target(literal, new UnionType([d, member]), facts, null, null));
        Assert.Null(TupleTargets.Target(literal, new UnionType([d, new TupleType([d, d])]), facts, null, null));
    }

    [Theory]
    [InlineData(nameof(ElementConversion.Identity), true)]
    [InlineData(nameof(ElementConversion.Implicit), true)]
    [InlineData(nameof(ElementConversion.Unclassified), true)]
    [InlineData(nameof(ElementConversion.Explicit), false)]
    [InlineData(nameof(ElementConversion.None), false)]
    public void AnElementFitsByItsConversionKind(string kind, bool expected)
    {
        facts.Kinds[(a, b)] = Enum.Parse<ElementConversion>(kind);

        Assert.Equal(expected, TupleTargets.FitsElement(Value(a), b, facts, null, null));
    }

    [Theory]
    [InlineData(nameof(ElementConversion.None), true)]
    [InlineData(nameof(ElementConversion.Explicit), false)]
    public void AConstantNarrowsOnlyWhereNoConversionExists(string kind, bool expected)
    {
        var element = Value(a);
        facts.Kinds[(a, b)] = Enum.Parse<ElementConversion>(kind);
        _ = facts.Constants.Add((element, b));

        Assert.Equal(expected, TupleTargets.FitsElement(element, b, facts, null, null));
        Assert.False(TupleTargets.FitsElement(Value(a), b, facts, null, null));
    }

    [Fact]
    public void AConstantNarrowsIntoAConstituentOfAUnion()
    {
        var element = Value(a);
        _ = facts.Constants.Add((element, b));

        Assert.True(TupleTargets.FitsElement(element, new UnionType([c, b]), facts, null, null));
        Assert.False(TupleTargets.FitsElement(element, new UnionType([c, d]), facts, null, null));
    }

    [Theory]
    [InlineData(nameof(ElementConversion.Identity), false, true)]
    [InlineData(nameof(ElementConversion.Implicit), false, true)]
    [InlineData(nameof(ElementConversion.Unclassified), false, false)]
    [InlineData(nameof(ElementConversion.Explicit), false, false)]
    [InlineData(nameof(ElementConversion.None), false, false)]
    [InlineData(nameof(ElementConversion.None), true, true)]
    public void ARefinedSlotTakesAValueThatReachesItsBase(string toBase, bool constant, bool expected)
    {
        var refined = HandBuiltModel.Refined(b);
        var element = Value(a);
        facts.Kinds[(a, b)] = Enum.Parse<ElementConversion>(toBase);
        _ = constant && facts.Constants.Add((element, refined));

        foreach(var kind in new[] { ElementConversion.None, ElementConversion.Explicit })
        {
            foreach(var slot in new IMistType[] { refined, new UnionType([c, refined]) })
            {
                facts.Kinds[(a, slot)] = kind;

                Assert.Equal(expected, TupleTargets.FitsElement(element, slot, facts, null, null));
                Assert.Same(expected ? slot : null, TupleTargets.RefinementTarget(element, slot, facts));
            }
        }
    }

    [Fact]
    public void AnImplicitConversionOwesNoRefinementProofOutsideAUnion()
    {
        var written = HandBuiltModel.Class("Written");
        var refined = HandBuiltModel.Refined(b);
        var union = new UnionType([c, refined]);
        facts.Normal[written] = refined;
        facts.Kinds[(a, b)] = ElementConversion.Implicit;

        Assert.Same(refined, TupleTargets.RefinementTarget(Value(a), written, facts));

        facts.Kinds[(a, refined)] = facts.Kinds[(a, union)] = ElementConversion.Implicit;

        Assert.Null(TupleTargets.RefinementTarget(Value(a), written, facts));
        Assert.Same(union, TupleTargets.RefinementTarget(Value(a), union, facts));
    }

    [Theory]
    [InlineData(nameof(ElementConversion.None), true)]
    [InlineData(nameof(ElementConversion.Explicit), false)]
    public void ANestedLiteralIsTargetedOnlyWhereItsTypeHasNoConversion(string kind, bool expected)
    {
        var nested = Pair(Value(a), Value(b));
        var slot = new TupleType([c, c]);
        facts.Kinds[(a, c)] = facts.Kinds[(b, c)] = ElementConversion.Implicit;
        facts.Kinds[(nested.Type, slot)] = Enum.Parse<ElementConversion>(kind);

        Assert.Equal(expected, TupleTargets.FitsElement(nested, slot, facts, null, null));
        Assert.False(TupleTargets.FitsElement(Value(nested.Type), slot, facts, null, null));
    }

    [Fact]
    public void TheRuleDecidesFirstAndTheFirstRefusedElementEndsTheTest()
    {
        var first = Value(a);
        var second = Value(a);
        var third = Value(a);
        var literal = new ScriptedElement(new TupleType([a, a, a])) { Elements = [first, second, third] };
        facts.Kinds[(a, b)] = ElementConversion.Implicit;
        var rule = new Rule { Answers = { [second] = false } };

        Assert.Null(TupleTargets.Target(literal, new TupleType([b, b, b]), facts, rule, null));
        Assert.Equal([first, second], rule.Asked);

        rule.Answers[second] = true;
        facts.Kinds[(a, c)] = ElementConversion.None;

        Assert.NotNull(TupleTargets.Target(literal, new TupleType([b, c, b]), facts, rule, null));
        Assert.NotNull(TupleTargets.Target(Pair(literal, first), new TupleType([new TupleType([b, c, b]), b]), facts, rule, null));
    }

    [Fact]
    public void TheFirstIdenticalConstituentWinsWithoutARanking()
    {
        var literal = Pair(Value(a), Value(b));
        var wider = new TupleType([c, c]);
        var respelled = new TupleType([a, b]);
        facts.Kinds[(a, c)] = facts.Kinds[(b, c)] = facts.Kinds[(a, a)] = facts.Kinds[(b, b)] = ElementConversion.Implicit;
        facts.Relation.Same.UnionWith([(literal.Type, respelled)]);

        Assert.Same(respelled, TupleTargets.Target(literal, new UnionType([wider, respelled, literal.Type]), facts, null, null));
    }

    [Theory]
    [InlineData(true, true, 1)]
    [InlineData(true, false, -1)]
    [InlineData(false, true, -1)]
    [InlineData(false, false, -1)]
    public void AConstituentWinsOnlyAgainstEveryRival(bool beatsFirst, bool beatsLast, int chosen)
    {
        var literal = Pair(Value(a), Value(a));
        var parts = new[] { new TupleType([b, b]), new TupleType([c, c]), new TupleType([d, d]) };
        facts.Kinds[(a, b)] = facts.Kinds[(a, c)] = facts.Kinds[(a, d)] = ElementConversion.Implicit;
        _ = beatsFirst && facts.Relation.Narrower.Add((c, b));
        _ = beatsLast && facts.Relation.Narrower.Add((c, d));

        Assert.Same(chosen < 0 ? null : parts[chosen], TupleTargets.Target(literal, new UnionType([.. parts]), facts, null, null));
    }

    [Theory]
    [InlineData("", "", 0)]
    [InlineData("left", "", -1)]
    [InlineData("", "left", -1)]
    [InlineData("left", "left", -1)]
    [InlineData("right", "", 1)]
    [InlineData("", "right", 1)]
    [InlineData("left", "right", 0)]
    [InlineData("right", "left", 0)]
    public void ElementPreferencesMustAgree(string first, string second, int expected)
    {
        var left = new[] { HandBuiltModel.Class("L1"), HandBuiltModel.Class("L2") };
        var right = new[] { HandBuiltModel.Class("R1"), HandBuiltModel.Class("R2") };
        foreach(var (preference, i) in new[] { (first, 0), (second, 1) })
        {
            _ = preference == "left" && facts.Relation.Narrower.Add((left[i], right[i]));
            _ = preference == "right" && facts.Relation.Narrower.Add((right[i], left[i]));
        }

        var literal = Pair(Value(a), Value(b));

        Assert.Equal(expected, TupleTargets.Compare(literal, new TupleType([.. left]), new TupleType([.. right]), facts, null));
        Assert.Equal(expected, TupleTargets.Compare(
            Pair(Value(c), literal), new TupleType([c, new TupleType([.. left])]), new TupleType([c, new TupleType([.. right])]), facts, null));
    }

    [Fact]
    public void AnIdenticalOrSlotlessTargetIsRankedByTheWholeTupleType()
    {
        var literal = Pair(Value(a), Value(b));
        var other = new TupleType([c, c]);
        var withLambda = Pair(new ScriptedElement(a) { Form = "lambda" }, Value(b));
        _ = facts.Relation.Narrower.Add((other, d));

        Assert.Equal(-1, TupleTargets.Compare(withLambda, withLambda.Type, other, facts, new PreferringLambdas(c)));
        Assert.Equal(1, TupleTargets.Compare(withLambda, other, withLambda.Type, facts, new PreferringLambdas(c)));
        Assert.Equal(-1, TupleTargets.Compare(literal, other, d, facts, null));
        Assert.Equal(1, TupleTargets.Compare(literal, d, other, facts, null));
    }

    [Theory]
    [InlineData(true, false, false, 0)]
    [InlineData(false, true, false, 0)]
    [InlineData(true, true, false, -1)]
    [InlineData(true, true, true, 0)]
    public void AFreeConversionBreaksATieOnlyAtATypeParameter(bool leftReachesRight, bool parameter, bool rightReachesLeft, int expected)
    {
        IMistType slot = parameter ? new TypeParameter("T", 0, a.Scope, a) : c;
        _ = leftReachesRight && facts.Free.Add((slot, d));
        _ = rightReachesLeft && facts.Free.Add((d, slot));
        var literal = Pair(Value(a), Value(b));
        var left = new TupleType([slot, b]);
        var right = new TupleType([d, b]);

        Assert.Equal(expected, TupleTargets.Compare(literal, left, right, facts, null));
        Assert.Equal(-expected, TupleTargets.Compare(literal, right, left, facts, null));
    }

    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, -1)]
    public void ALambdaElementIsRankedByItsTrialsWhenThereAreAny(bool trials, int expected)
    {
        var lambda = new ScriptedElement(a) { Form = "lambda" };
        facts.Relation.Narrower.UnionWith([(c, d)]);
        var lambdas = new PreferringLambdas(d);

        Assert.Equal(expected, TupleTargets.Compare(
            Pair(lambda, Value(b)), new TupleType([c, b]), new TupleType([d, b]), facts, trials ? lambdas : null));
        Assert.Equal(-1, TupleTargets.Compare(Pair(Value(a), Value(b)), new TupleType([c, b]), new TupleType([d, b]), facts, lambdas));
    }

    [Fact]
    public void LambdaTrialsReachNestedLiteralsAndUnionRivals()
    {
        var lambda = new ScriptedElement(a) { Form = "lambda" };
        var literal = Pair(Value(b), Pair(lambda, Value(b)));
        var first = new TupleType([b, new TupleType([c, b])]);
        var second = new TupleType([b, new TupleType([d, b])]);
        facts.Kinds[(b, b)] = facts.Kinds[(a, c)] = facts.Kinds[(a, d)] = ElementConversion.Implicit;

        Assert.Null(TupleTargets.Target(literal, new UnionType([first, second]), facts, null, null));
        Assert.Same(first, TupleTargets.Target(literal, new UnionType([first, second]), facts, null, new ScriptedLambdas { Order = -1 }));

        var nested = new UnionType([new TupleType([c, b]), new TupleType([d, b])]);

        Assert.Null(TupleTargets.Target(literal, new TupleType([b, nested]), facts, null, null));
        Assert.NotNull(TupleTargets.Target(literal, new TupleType([b, nested]), facts, null, new PreferringLambdas(c)));
    }

    private static ScriptedElement Value(IMistType type)
    {
        return new ScriptedElement(type);
    }

    private static ScriptedElement Pair(ScriptedElement first, ScriptedElement second)
    {
        return new ScriptedElement(new TupleType([first.Type, second.Type])) { Elements = [first, second] };
    }

    private sealed class Rule : ITupleElementRule
    {
        public Dictionary<IFailureValue, bool> Answers { get; } = [];
        public List<IFailureValue> Asked { get; } = [];

        public bool? Decide(IFailureValue element, IMistType slot)
        {
            Asked.Add(element);
            return Answers.TryGetValue(element, out var answer) ? answer : null;
        }
    }

    private sealed class PreferringLambdas(IMistType preferred) : ITupleLambdas
    {
        public bool Fits(IFailureValue lambda, IMistType slot)
        {
            return true;
        }

        public int Compare(IFailureValue lambda, IMistType left, IMistType right)
        {
            return ReferenceEquals(left, preferred) ? -1 : 1;
        }
    }
}