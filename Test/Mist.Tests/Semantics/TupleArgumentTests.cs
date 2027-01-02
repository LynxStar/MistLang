using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "1")]
public sealed class TupleArgumentTests
{
    private readonly ClassType a = HandBuiltModel.Class("A");
    private readonly ClassType slot = HandBuiltModel.Class("Slot");
    private readonly ClassType unbound = HandBuiltModel.Class("Unbound");
    private readonly ScriptedTupleFacts facts = new();
    private readonly Trials trials = new();

    public TupleArgumentTests()
    {
        facts.Kinds[(a, a)] = ElementConversion.Identity;
        _ = facts.Deferred.Add(unbound);
        _ = trials.Unbound.Add(unbound);
    }

    [Theory]
    [InlineData("value", false)]
    [InlineData("lambda", true)]
    [InlineData("nested lambda", true)]
    [InlineData("nested value", false)]
    [InlineData("deferred type", true)]
    [InlineData("deferred tuple type", true)]
    public void AnElementIsDeferredByItsFormOrItsType(string form, bool expected)
    {
        var deferredTuple = new TupleType([a, new TupleType([a, unbound])]);
        var element = form switch
        {
            "lambda" => Lambda(a),
            "nested lambda" => Pair(Value(a), Pair(Value(a), Lambda(a))),
            "nested value" => new ScriptedElement(deferredTuple) { Elements = [Value(a), Value(a)] },
            "deferred type" => Value(unbound),
            "deferred tuple type" => Value(deferredTuple),
            _ => Value(a),
        };

        Assert.Equal(expected, TupleArguments.IsDeferred(element, facts));
        Assert.Equal(form is "deferred type" or "deferred tuple type" or "nested value", TupleArguments.HasDeferredType(element.Type, facts));
    }

    [Theory]
    [InlineData(true, false, false, "", true)]
    [InlineData(false, true, false, "result", true)]
    [InlineData(false, false, true, "result,cast", true)]
    [InlineData(false, false, false, "result,cast", false)]
    public void TheElementsThenAResultCaseThenACastAcceptATuple(bool direct, bool result, bool cast, string asked, bool expected)
    {
        var target = new TupleType([direct ? a : slot, a]);
        trials.Result = result ? target : null;
        trials.Cast = cast ? target : null;

        Assert.Equal(expected, TupleArguments.Accepts(Pair(Value(a), Value(a)), target, facts, trials, false));
        Assert.Equal(asked, string.Join(",", trials.Asked));
    }

    [Theory]
    [InlineData(true, null)]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, null)]
    public void AnUnboundLambdaFitsByItsTrialsOrElseByTheShapeOfItsSlot(bool shape, bool? fits)
    {
        var lambdas = new ScriptedLambdas();
        _ = fits == true && lambdas.Fitting.Add(slot);
        _ = shape && trials.Shapes.Add(slot);
        trials.Lambdas = fits is null ? null : lambdas;
        facts.Kinds[(unbound, slot)] = ElementConversion.Implicit;

        Assert.Equal(fits ?? shape, Accepts(Lambda(unbound), slot));
        Assert.Equal(fits is null ? [] : [slot], lambdas.Tried);
    }

    [Theory]
    [InlineData(true, true, false, true)]
    [InlineData(true, true, true, false)]
    [InlineData(true, false, false, false)]
    [InlineData(false, true, false, false)]
    public void ALambdaWithATypeIsTriedOnlyAgainstAnotherShape(bool withTrials, bool shape, bool converts, bool tried)
    {
        var lambdas = new ScriptedLambdas { Fitting = { slot } };
        trials.Lambdas = withTrials ? lambdas : null;
        _ = shape && trials.Shapes.Add(slot);
        facts.Kinds[(a, slot)] = converts ? ElementConversion.Implicit : ElementConversion.None;
        var lambda = Lambda(a);

        Assert.Equal(tried || converts, Accepts(lambda, slot));
        Assert.Equal(tried ? [slot] : [], lambdas.Tried);
        Assert.Equal(shape && !converts, TupleArguments.NeedsLambdaTarget(lambda, slot, facts, trials));
        Assert.False(TupleArguments.NeedsLambdaTarget(lambda, null, facts, trials));
        Assert.True(TupleArguments.NeedsLambdaTarget(Lambda(unbound), null, facts, trials));
    }

    [Theory]
    [InlineData(true, true, true)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    public void AFailedSlotTakesALambdaOnlyOfAFailedTarget(bool targetIsFailed, bool slotIsFailed, bool expected)
    {
        var lambdas = new ScriptedLambdas();
        trials.Lambdas = lambdas;
        _ = slotIsFailed && trials.Failed.Add(slot);

        foreach(var (element, target) in new (ScriptedElement, IMistType)[]
        {
            (Lambda(unbound), slot),
            (Pair(Value(a), Lambda(unbound)), new TupleType([a, slot])),
        })
        {
            Assert.Equal(expected, TupleArguments.Accepts(Pair(element, Value(a)), new TupleType([target, a]), facts, trials, targetIsFailed));
        }

        Assert.Equal(expected, lambdas.Tried.Count == 0);
    }

    [Theory]
    [InlineData("contextual", null, true)]
    [InlineData("contextual", true, true)]
    [InlineData("contextual", false, false)]
    [InlineData("group", true, true)]
    [InlineData("group", false, false)]
    public void AContextualValueAndAMethodGroupAreDecidedByTheirOwnTrial(string form, bool? answer, bool expected)
    {
        trials.Answer = answer;
        facts.Kinds[(a, slot)] = expected ? ElementConversion.None : ElementConversion.Implicit;

        Assert.Equal(expected, Accepts(new ScriptedElement(a) { Form = form }, slot));
    }

    [Theory]
    [InlineData("none", false, false)]
    [InlineData("result", false, true)]
    [InlineData("cast", false, true)]
    [InlineData("conversion", false, true)]
    [InlineData("conversion", true, false)]
    public void ANestedTupleTakesEveryRouteAndOnlyASettledOneItsTypeConversion(string route, bool deferred, bool expected)
    {
        var nested = new ScriptedElement(new TupleType([a, deferred ? unbound : a])) { Elements = [Value(a), Value(a)] };
        trials.Result = route == "result" ? slot : null;
        trials.Cast = route == "cast" ? slot : null;
        facts.Kinds[(nested.Type, slot)] = route == "conversion" ? ElementConversion.Implicit : ElementConversion.None;

        Assert.Equal(expected, Accepts(nested, slot));
    }

    [Fact]
    public void AValueRuleReplacesTheConversionsOfEveryElement()
    {
        var number = Value(a);
        var nested = Pair(number, number);
        var rule = new ValueRule();
        facts.Kinds[(a, slot)] = ElementConversion.Implicit;
        trials.Result = trials.Cast = slot;
        var target = new TupleType([slot, a]);

        Assert.Null(Target(Pair(number, number), target, rule));
        Assert.Null(Target(Pair(nested, number), target, rule));

        _ = rule.Fitting.Add((number, a));

        Assert.Null(Target(Pair(nested, number), new TupleType([new TupleType([slot, a]), a]), rule));

        _ = rule.Fitting.Add((number, slot));

        Assert.Same(target, Target(Pair(number, number), target, rule));
        Assert.Null(Target(Pair(nested, number), target, rule));
        Assert.NotNull(Target(Pair(nested, number), new TupleType([new TupleType([slot, a]), a]), rule));

        _ = rule.Fitting.Add((nested, slot));

        Assert.Same(target, Target(Pair(nested, number), target, rule));
        Assert.Empty(trials.Asked);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AValueRuleDecidesALambdaThatNeedsNoTarget(bool fits)
    {
        var lambda = Lambda(a);
        var second = Value(a);
        var rule = new ValueRule { Fitting = { (second, a) } };
        _ = fits && rule.Fitting.Add((lambda, slot));
        facts.Kinds[(a, slot)] = ElementConversion.Implicit;

        Assert.Equal(fits, Target(Pair(lambda, second), new TupleType([slot, a]), rule) is not null);
    }

    [Fact]
    public void UnionRivalsAreRankedByTheLambdaTrials()
    {
        var other = HandBuiltModel.Class("Other");
        trials.Lambdas = new ScriptedLambdas { Order = -1, Fitting = { slot, other } };
        var first = new TupleType([slot, a]);
        var target = new UnionType([first]);
        var rivals = new UnionType([first, new TupleType([other, a])]);
        var literal = Pair(Lambda(unbound), Value(a));

        Assert.Same(first, Target(literal, target, null));
        Assert.Same(first, Target(literal, rivals, null));

        trials.Lambdas = new ScriptedLambdas { Fitting = { slot, other } };

        Assert.Null(Target(literal, rivals, null));
    }

    private bool Accepts(ScriptedElement element, IMistType expected)
    {
        return TupleArguments.Accepts(Pair(element, Value(a)), new TupleType([expected, a]), facts, trials, false);
    }

    private IMistType? Target(ScriptedElement tuple, IMistType target, ValueRule? rule)
    {
        return TupleArguments.Target(tuple, target, facts, trials, rule, false);
    }

    private static ScriptedElement Value(IMistType type)
    {
        return new ScriptedElement(type);
    }

    private static ScriptedElement Lambda(IMistType type)
    {
        return new ScriptedElement(type) { Form = "lambda" };
    }

    private static ScriptedElement Pair(ScriptedElement first, ScriptedElement second)
    {
        return new ScriptedElement(new TupleType([first.Type, second.Type])) { Elements = [first, second] };
    }

    private sealed class ValueRule : ITupleValueRule
    {
        public HashSet<(IFailureValue, IMistType)> Fitting { get; } = [];

        public bool Fits(IFailureValue element, IMistType slot)
        {
            return Fitting.Contains((element, slot));
        }
    }

    private sealed class Trials : ITupleTrials
    {
        public ITupleLambdas? Lambdas { get; set; }
        public HashSet<IMistType> Unbound { get; } = [];
        public HashSet<IMistType> Failed { get; } = [];
        public HashSet<IMistType> Shapes { get; } = [];
        public bool? Answer { get; set; }
        public IMistType? Result { get; set; }
        public IMistType? Cast { get; set; }
        public List<string> Asked { get; } = [];

        public bool IsUnbound(IMistType lambda)
        {
            return Unbound.Contains(lambda);
        }

        public bool IsFailed(IMistType slot)
        {
            return Failed.Contains(slot);
        }

        public bool HasLambdaShape(IMistType slot)
        {
            return Shapes.Contains(slot);
        }

        public bool IsContextual(IFailureValue value)
        {
            return ((ScriptedElement)value).Form == "contextual";
        }

        public bool IsMethodGroup(IFailureValue value)
        {
            return ((ScriptedElement)value).Form == "group";
        }

        public bool? ContextualFits(IFailureValue value, IMistType slot)
        {
            return Answer;
        }

        public bool GroupFits(IFailureValue group, IMistType slot)
        {
            return Answer == true;
        }

        public bool ResultAccepts(IFailureValue tuple, IMistType target)
        {
            Asked.Add("result");
            return ReferenceEquals(target, Result);
        }

        public bool CastAccepts(IFailureValue tuple, IMistType target)
        {
            Asked.Add("cast");
            return ReferenceEquals(target, Cast);
        }
    }
}