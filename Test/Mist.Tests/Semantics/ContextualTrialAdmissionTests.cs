using System.Reflection;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Contracts.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "1")]
public sealed class ContextualTrialAdmissionTests
{
    private static readonly IMistType TargetType = HandBuiltModel.Class("Target");
    private static readonly IMistType Slot = HandBuiltModel.Class("Slot");

    [Fact]
    public void TheConsumerUsesOnlyTheSelectedAdmissionAssembly()
    {
        var selected = GetType().Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "ProgramModelTarget").Value;
        var consumer = typeof(ContextualExpressionTrials);
        var helper = typeof(ContextualTrialAdmission);

        Assert.Contains(consumer.GetFields(BindingFlags.NonPublic | BindingFlags.Instance), field => field.FieldType == helper);
        Assert.Equal(selected, helper.Assembly.GetName().Name);
        Assert.Equal(selected == "Mist.Core", consumer.Assembly.GetType(helper.FullName!) is not null);
    }

    [Theory]
    [InlineData(true, true, false, false, "attempt")]
    [InlineData(false, true, false, true, "attempt prior")]
    [InlineData(false, false, true, true, "attempt prior first final")]
    public void BothViewsReadOneOutcome(bool failed, bool earlier, bool strict, bool admitted, string expected)
    {
        var facts = new Facts { Failed = failed, Earlier = earlier };
        var trials = new ContextualTrialAdmission(facts);
        var expression = new Value();

        Assert.Equal(admitted, trials.Fits(expression, TargetType, true));
        Assert.Equal(strict, trials.Fits(expression, TargetType, false));
        Assert.Equal(expected, facts.Trace);
    }

    [Fact]
    public void ChangingEitherKeyOrTheSearchRequiresAnotherAttempt()
    {
        var facts = new Facts();
        var trials = new ContextualTrialAdmission(facts);
        var expression = new Value();

        Assert.True(trials.Fits(expression, TargetType, false));
        Assert.True(trials.Fits(new Value(), TargetType, false));
        Assert.True(trials.Fits(expression, HandBuiltModel.Class("Target"), false));
        Assert.True(trials.Fits(expression, TargetType, true));
        Assert.True(new ContextualTrialAdmission(facts).Fits(expression, TargetType, false));
        Assert.Equal(4, facts.Attempts);
    }

    [Theory]
    [InlineData("empty", true, "first final")]
    [InlineData("inferred", false, "await")]
    [InlineData("foreign", false, "await second")]
    [InlineData("error", false, "await second error")]
    [InlineData("nested", true, "await second implicit first final")]
    [InlineData("switch", false, "second")]
    [InlineData("retry", true, "second final")]
    public void ArrayAndFlagChecksStopAtTheFirstRefusal(string shape, bool fits, string checks)
    {
        var leaf = new Value { Error = shape == "error", Count = 1 };
        var facts = new Facts
        {
            Bound = new Value
            {
                Elements = shape switch
                {
                    "empty" => [],
                    "switch" or "retry" => null,
                    _ => [new Value { Elements = [leaf] }],
                },
            },
            Awaits = shape != "inferred",
            Foreign = shape is "foreign" or "switch",
            Switch = shape == "switch",
            SecondChoice = shape == "retry",
        };

        Assert.Equal(fits, new ContextualTrialAdmission(facts).Fits(new Value(), TargetType, false));
        Assert.Equal("attempt prior " + checks, facts.Trace);
    }

    [Theory]
    [InlineData(null, "none", true, "final")]
    [InlineData(2, "none", false, "")]
    [InlineData(1, "constant", true, "implicit constant final")]
    [InlineData(1, "tuple", true, "implicit constant tuple final")]
    [InlineData(1, "none", false, "implicit constant tuple")]
    [InlineData(1, "outer", false, "implicit final")]
    public void OnlyPairedArgumentsTryConversionsInOrder(int? count, string conversion, bool fits, string checks)
    {
        var facts = new Facts { Bound = new Value { Count = count }, Conversion = conversion };

        Assert.Equal(fits, new ContextualTrialAdmission(facts).Fits(new Value(), TargetType, false));
        Assert.Equal(("attempt prior first " + checks).TrimEnd(), facts.Trace);
    }

    private sealed class Value : IFailureValue
    {
        public IMistType Type => TargetType;
        public IReadOnlyList<IFailureValue>? Elements { get; init; }
        public bool Error { get; init; }
        public int? Count { get; init; }
    }

    private sealed class Facts : IContextualTrialFacts
    {
        private readonly List<string> events = [];

        public string Trace => string.Join(" ", events);
        public int Attempts { get; private set; }
        public Value Bound { get; init; } = new();
        public bool Failed { get; init; }
        public bool Earlier { get; init; }
        public bool Awaits { get; init; }
        public bool Foreign { get; init; }
        public bool Switch { get; init; }
        public bool SecondChoice { get; init; }
        public string Conversion { get; init; } = "implicit";

        public ContextualAttempt Attempt(IFailureValue expression, IMistType target)
        {
            Attempts++;
            events.Add("attempt");
            return new ContextualAttempt(Bound, Failed);
        }

        public bool FailedEarlier(IFailureValue value)
        {
            events.Add("prior");
            return Earlier;
        }

        public IReadOnlyList<IFailureValue>? Elements(IFailureValue value)
        {
            return ((Value)value).Elements;
        }

        public bool AwaitsElements(IFailureValue expression)
        {
            events.Add("await");
            return Awaits;
        }

        public bool IsSwitch(IFailureValue value)
        {
            return Switch;
        }

        public bool HoldsForeignElement(IFailureValue value, bool secondChoice)
        {
            events.Add(secondChoice ? "second" : "first");
            return Foreign;
        }

        public bool IsError(IFailureValue value)
        {
            if(((Value)value).Error)
            {
                events.Add("error");
                return true;
            }

            return false;
        }

        public bool HasConstructor(IFailureValue value)
        {
            return !((Value)value).Error && (value == Bound || ((Value)value).Count.HasValue);
        }

        public int? FormCount(IFailureValue value)
        {
            return ((Value)value).Count;
        }

        public IReadOnlyList<IFailureValue> Arguments(IFailureValue value)
        {
            return [new Value()];
        }

        public IMistType Target(IFailureValue value, int index)
        {
            return Slot;
        }

        public bool IsImplicit(IMistType source, IMistType target)
        {
            events.Add(target == Slot ? "implicit" : "final");
            return target == Slot ? Conversion is "implicit" or "outer" : Conversion != "outer";
        }

        public bool ConstantFits(IFailureValue value, IMistType target)
        {
            events.Add("constant");
            return Conversion == "constant";
        }

        public bool TupleFits(IFailureValue value, IMistType target)
        {
            events.Add("tuple");
            return Conversion == "tuple";
        }
    }
}