using System.Reflection;
using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "1")]
public sealed class ArrayLiteralDecisionTests
{
    private static readonly ClassType Row = HandBuiltModel.Class("Row");
    private static readonly ClassType Any = HandBuiltModel.Class("any");
    private static readonly ClassType Small = HandBuiltModel.Class("Small");
    private static readonly ClassType Wide = HandBuiltModel.Class("Wide");
    private static readonly ClassType Lent = HandBuiltModel.Class("Lent");

    private readonly List<string> events = [];

    private string Events => string.Join(" ", events);

    [Fact]
    public void OnlyTheSelectedAssemblyProvidesTheDecisionsAndTheirContracts()
    {
        var target = typeof(ArrayLiteralDecisionTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "ProgramModelTarget").Value;

        foreach(var type in new[]
        {
            typeof(ArrayLiteralTargeting), typeof(ArrayLiteralTrials), typeof(ArrayLiteralRecovery), typeof(IArrayLiteralFacts),
            typeof(IArrayLiteralBuilder), typeof(IArrayLiteralSyntax), typeof(IArrayLiteralCall),
        })
        {
            Assert.Equal(target, type.Assembly.GetName().Name);
            Assert.Equal(target == "Mist.Core", typeof(ArrayArguments).Assembly.GetType(type.FullName!) is not null);
        }
    }

    [Theory]
    [InlineData("none", false, "a b c")]
    [InlineData("a", true, "a")]
    [InlineData("b", true, "a b")]
    [InlineData("c", true, "a b c")]
    public void ALiteralWaitsForItsFirstElementThatNeedsATarget(string waiting, bool waits, string asked)
    {
        var whole = ParsedSyntax.Expression("whole");
        var literal = Assert.IsType<ArrayLiteralExpressionPrimaryNode>(ParsedSyntax.Primary("[a, b, c]"));
        var elements = literal.GetElements();
        var syntax = new Syntax(whole, literal, element => "abc"[elements.IndexOf(element)].ToString(), waiting, events);

        Assert.Equal(waits, ArrayLiteralTrials.AwaitsElementType(whole, syntax));
        Assert.Equal(asked, Events);
    }

    [Theory]
    [InlineData("literal", "answered", "first", "")]
    [InlineData("literal", "ambiguous", "first", "")]
    [InlineData("number", "unanswered", "first", "")]
    [InlineData("empty", "unanswered", "first", "")]
    [InlineData("literal beside a failure", "unanswered", "first", "failed?literal failed?bad")]
    [InlineData("literal", "unanswered", "unanswered", "failed?literal retype")]
    [InlineData("literal", "unanswered", "selected", "failed?literal retype")]
    [InlineData("literal", "unanswered", "ambiguous", "failed?literal retype")]
    public void OnlyAnUnansweredCallWithASoundNonEmptyLiteralIsChosenAgain(string arguments, string first, string second, string expected)
    {
        IReadOnlyList<Value> values = arguments switch
        {
            "number" => [Number("number")],
            "empty" => [Literal("empty", Small)],
            "literal" => [Literal("literal", Small, Number("a"))],
            _ => [Literal("literal", Small, Number("a")), new Value("bad", Small) { Failed = true }, Number("after")],
        };
        var again = new Call(values, second == "selected", second == "ambiguous", events);
        var call = new Call(values, first == "answered", first == "ambiguous", events) { Again = again };

        var chosen = ArrayLiteralTrials.Choose(call, new Facts(events));

        Assert.Equal(expected, Events);
        Assert.Same(second is "selected" or "ambiguous" ? again : call, chosen);
    }

    [Theory]
    [InlineData(true, false, 0, "Keep", "")]
    [InlineData(false, false, 0, "Type", "")]
    [InlineData(false, true, 0, "Type", "")]
    [InlineData(false, false, 1, "Bind", "awaits?1")]
    [InlineData(false, true, 1, "Keep", "")]
    [InlineData(false, false, 2, "Keep", "awaits?2")]
    public void ARefusedCallSettlesItsLiteralsAndAnUnansweredOneItsWaitingLiterals(
        bool selected, bool ambiguous, int argument, string expected, string asked)
    {
        var call = new Call([Literal("literal", Small, Number("a")), Number("waiting"), Number("number")], selected, ambiguous, events) { Waiting = 1 };

        Assert.Equal(expected, ArrayLiteralTrials.Recovery(call, argument, new Facts(events)).ToString());
        Assert.Equal(asked, Events);
    }

    [Theory]
    [InlineData("typed", false, false)]
    [InlineData("typed", true, true)]
    [InlineData("mixed", false, true)]
    [InlineData("mixed", true, true)]
    [InlineData("number", true, false)]
    public void AFirstReadingTakesElementsOnlyFromALiteralWithoutAType(string form, bool retypes, bool takes)
    {
        var argument = form switch
        {
            "number" => Number("number"),
            "mixed" => Mixed("mixed", Number("a")),
            _ => Literal("typed", Small, Number("a")),
        };

        Assert.Equal(takes, ArrayLiteralTargeting.Takes(argument, Array(Wide, Any), retypes, new Facts(events)));
        Assert.Equal(takes ? "convert:Row<Wide, 1>:Row<Wide, any> fit:a:Wide" : "", Events);
    }

    [Theory]
    [InlineData(false, false, "")]
    [InlineData(true, false, "convert:Row<Wide, 1>:Row<Wide, any> fit:a:Wide length")]
    [InlineData(true, true, "convert:Row<Wide, 1>:Row<Wide, any> fit:a:Wide")]
    public void ALengthIsProbedOnlyInTheSecondReadingOfElementsThatDoNotFit(bool retypes, bool fits, string expected)
    {
        var facts = new Facts(events) { Refused = fits ? "" : "fit:a:Wide" };

        var whole = ArrayLiteralTargeting.TakesWhole(Literal("literal", Small, Number("a")), Array(Wide, Any), retypes, erasesLength, facts);

        Assert.Equal(retypes, whole);
        Assert.Equal(expected, Events);

        bool erasesLength()
        {
            events.Add("length");
            return true;
        }
    }

    [Theory]
    [InlineData("not an array", "", false, "")]
    [InlineData("failed slot", "", false, "")]
    [InlineData("wide", "", true, "convert:Row<Wide, 2>:Row<Wide, any> fit:a:Wide fit:b:Wide")]
    [InlineData("wide", "convert:Row<Wide, 2>:Row<Wide, any>", false, "convert:Row<Wide, 2>:Row<Wide, any>")]
    [InlineData("wide", "fit:a:Wide", false, "convert:Row<Wide, 2>:Row<Wide, any> fit:a:Wide")]
    [InlineData("lent", "", true, "convert:Row<Lent, 2>:Row<Lent, any> fit:a:Small fit:b:Small")]
    public void TheClosedArrayConvertsBeforeEachElementFitsItsEntry(string form, string refused, bool fits, string expected)
    {
        IMistType target = form switch
        {
            "not an array" => Wide,
            "failed slot" => Array(ErrorType.Instance, Any),
            "lent" => Array(Lent, Any),
            _ => Array(Wide, Any),
        };

        Assert.Equal(fits, ArrayLiteralTargeting.Fits(Literal("pair", Small, Number("a"), Number("b")), target, new Facts(events) { Refused = refused }));
        Assert.Equal(expected, Events);
    }

    [Theory]
    [InlineData(false, "", "convert:Row<Small, 1>:Row<Wide, any>")]
    [InlineData(false, "convert:Row<Small, 1>:Row<Wide, any>",
        "convert:Row<Small, 1>:Row<Wide, any> convert:Row<Wide, 1>:Row<Wide, any> fit:a:Wide")]
    [InlineData(true, "", "convert:Row<Wide, 1>:Row<Wide, any> fit:a:Wide")]
    public void ANestedLiteralConvertsAsTypedOrFitsInTurn(bool mixed, string refused, string expected)
    {
        var inner = mixed ? Mixed("inner", Number("a")) : Literal("inner", Small, Number("a"));
        var outer = Literal("outer", inner.Type, inner);

        Assert.True(ArrayLiteralTargeting.Fits(outer, Array(Array(Wide, Any), Any), new Facts(events) { Refused = refused }));
        Assert.Equal($"convert:Row<Row<Wide, any>, 1>:Row<Row<Wide, any>, any> {expected}", Events);
    }

    [Theory]
    [InlineData("mixed", true)]
    [InlineData("refused", true)]
    [InlineData("converting", false)]
    [InlineData("nested of the slot's type", false)]
    [InlineData("nested of another type", true)]
    [InlineData("nested beside a number", false)]
    public void ALiteralIsRetypedOnlyWhereItsOwnTypeDoesNotServe(string form, bool needed)
    {
        var slot = Array(Small, Any);
        var inner = Literal("inner", Small, Number("a"));
        var (literal, target) = form switch
        {
            "mixed" => (Mixed("literal", Number("a")), Array(Wide, Any)),
            "nested of the slot's type" => (Literal("literal", slot, inner), Array(slot, Any)),
            "nested of another type" => (Literal("literal", inner.Type, inner), Array(slot, Any)),
            "nested beside a number" => (Literal("literal", inner.Type, inner, Number("b")), Array(slot, Any)),
            _ => (Literal("literal", Small, Number("a")), Array(Wide, Any)),
        };
        var facts = new Facts(events) { Refused = form == "refused" ? "convert:Row<Small, 1>:Row<Wide, any>" : "" };

        Assert.Equal(needed, ArrayLiteralTargeting.IsNeeded(literal, target, facts));
        Assert.Equal(form == "mixed" ? 0 : 1, events.Count);
    }

    [Theory]
    [InlineData(false, "failed?x report:inner fail:inner failed?first failed?inner fail:outer")]
    [InlineData(true, "failed?x report:inner fail:inner failed?first fail:outer")]
    public void EveryChildIsRecoveredBeforeTheParentAsksWhetherOneFailed(bool firstFailed, string expected)
    {
        var first = new Value("first", Small) { Failed = firstFailed };
        var typed = Literal("typed", Small, Number("y"));
        var outer = Mixed("outer", first, Mixed("inner", Number("x")), typed);

        var failed = Assert.IsType<Value>(ArrayLiteralTargeting.Typed(outer, new Facts(events), new Builder(events)));

        Assert.Equal(expected, Events);
        Assert.True(failed.Failed);
        Assert.Equal(3, failed.Children.Count);
        Assert.Same(first, failed.Children[0]);
        Assert.Equal("inner", Assert.IsType<Value>(failed.Children[1]).Name);
        Assert.Same(typed, failed.Children[2]);
    }

    [Theory]
    [InlineData("no target", "")]
    [InlineData("serves", "convert:Row<Small, 1>:Row<Wide, any>")]
    [InlineData("does not fit", "convert:Row<Small, 1>:Row<Wide, any> convert:Row<Wide, 1>:Row<Wide, any> fit:a:Wide")]
    public void ATypedLiteralThatIsNotRetypedIsReturnedItself(string form, string expected)
    {
        var literal = Literal("literal", Small, Number("a"));
        var facts = new Facts(events) { Refused = form == "does not fit" ? "convert:Row<Small, 1>:Row<Wide, any> fit:a:Wide" : "" };

        Assert.Same(literal, ArrayLiteralTargeting.Settle(literal, form == "no target" ? null : Array(Wide, Any), facts, new Builder(events)));
        Assert.Equal(expected, Events);
    }

    [Fact]
    public void RetargetingBuildsEveryElementBeforeItsArrayAndKeepsTheRestOfTheType()
    {
        var outer = Mixed("outer", Mixed("inner", Number("a")), Mixed("empty"));
        var builder = new Builder(events);

        _ = ArrayLiteralTargeting.Settle(outer, Array(Array(Wide, Any), Any), new Facts([]), builder);

        Assert.Equal(
            "enter:a:Wide retarget:inner:Wide:Row<Wide, 1> retarget:empty:Wide:Row<Wide, 0> "
            + "retarget:outer:Row<Wide, any>:Row<Row<Wide, any>, 2>", Events);
    }

    private static ConstructedType Array(IMistType element, IMistType length)
    {
        return new ConstructedType(Row, [element, length]);
    }

    private static Value Number(string name)
    {
        return new Value(name, Small);
    }

    private static Value Literal(string name, IMistType element, params Value[] elements)
    {
        return new Value(name, Array(element, HandBuiltModel.Class($"{elements.Length}"))) { Elements = elements };
    }

    private static Value Mixed(string name, params Value[] elements)
    {
        return new Value(name, Literal(name, ErrorType.Instance, elements).Type) { Elements = elements, LacksType = true };
    }

    private sealed class Value(string name, IMistType type) : IFailureValue
    {
        public string Name { get; } = name;

        public IMistType Type { get; } = type;

        public IReadOnlyList<Value>? Elements { get; init; }

        public IReadOnlyList<IFailureValue> Children { get; init; } = [];

        public bool LacksType { get; init; }

        public bool Failed { get; init; }
    }

    private sealed class Facts(List<string> events) : IArrayLiteralFacts
    {
        public string Refused { get; init; } = "";

        public IReadOnlyList<IFailureValue>? Elements(IFailureValue value)
        {
            return ((Value)value).Elements;
        }

        public IConstructedType Array(IFailureValue literal)
        {
            return (ConstructedType)literal.Type;
        }

        public IMistType ElementType(IFailureValue literal)
        {
            return ((ConstructedType)literal.Type).TypeArguments[0];
        }

        public bool LacksType(IFailureValue literal)
        {
            return ((Value)literal).LacksType;
        }

        public bool IsFailed(IFailureValue value)
        {
            events.Add($"failed?{((Value)value).Name}");
            return ((Value)value).Failed;
        }

        public bool IsFailedType(IMistType entity)
        {
            return ReferenceEquals(entity, ErrorType.Instance);
        }

        public IMistType? Slot(IMistType target)
        {
            return (target as ConstructedType)?.TypeArguments[0];
        }

        public IMistType Entry(IMistType slot, IFailureValue element)
        {
            return ReferenceEquals(slot, Lent) ? Small : slot;
        }

        public IMistType Close(IConstructedType array, IReadOnlyList<IMistType> arguments)
        {
            return new ConstructedType(array.Definition, arguments);
        }

        public bool Converts(IMistType source, IMistType target)
        {
            return Answer($"convert:{source.Name}:{target.Name}");
        }

        public bool Same(IMistType left, IMistType right)
        {
            return ReferenceEquals(left, right);
        }

        public bool FitsElement(IFailureValue element, IMistType entry)
        {
            return Answer($"fit:{((Value)element).Name}:{entry.Name}");
        }

        private bool Answer(string question)
        {
            events.Add(question);
            return !Refused.Contains(question, StringComparison.Ordinal);
        }
    }

    private sealed class Builder(List<string> events) : IArrayLiteralBuilder
    {
        public IFailureValue Retarget(IFailureValue literal, IMistType slot, IReadOnlyList<IFailureValue> elements, IMistType array)
        {
            events.Add($"retarget:{((Value)literal).Name}:{slot.Name}:{array.Name}");
            return new Value(((Value)literal).Name, array) { Children = elements };
        }

        public IFailureValue Convert(IFailureValue element, IMistType entry)
        {
            events.Add($"enter:{((Value)element).Name}:{entry.Name}");
            return element;
        }

        public void Report(IFailureValue literal, IReadOnlyList<IFailureValue> elements)
        {
            events.Add($"report:{((Value)literal).Name}");
        }

        public IFailureValue Fail(IFailureValue literal, IReadOnlyList<IFailureValue> elements)
        {
            events.Add($"fail:{((Value)literal).Name}");
            return new Value(((Value)literal).Name, ErrorType.Instance) { Children = elements, Failed = true };
        }
    }

    private sealed class Syntax(
        ExpressionNode whole, ArrayLiteralExpressionPrimaryNode literal, Func<ExpressionNode, string> name, string waiting,
        List<string> events) : IArrayLiteralSyntax
    {
        public ArrayLiteralExpressionPrimaryNode? Literal(ExpressionNode expression)
        {
            return ReferenceEquals(expression, whole) ? literal : null;
        }

        public bool NeedsTarget(ExpressionNode expression)
        {
            events.Add(name(expression));
            return name(expression) == waiting;
        }

        public bool NeedsParameterTypes(LambdaExpressionNode lambda)
        {
            return false;
        }
    }

    private sealed class Call(IReadOnlyList<Value> arguments, bool selected, bool ambiguous, List<string> events) : IArrayLiteralCall
    {
        public bool Selected => selected;

        public bool Ambiguous => ambiguous;

        public IReadOnlyList<IFailureValue> Arguments => arguments;

        public Call? Again { get; init; }

        public int Waiting { get; init; } = -1;

        public bool AwaitsElements(int argument)
        {
            events.Add($"awaits?{argument}");
            return argument == Waiting;
        }

        public IArrayLiteralCall Retyped()
        {
            events.Add("retype");
            return Again!;
        }
    }
}