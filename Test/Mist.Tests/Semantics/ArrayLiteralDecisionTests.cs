using System.Reflection;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

public sealed class ArrayLiteralDecisionTests
{
    private readonly FlagsFragments f = new();

    private IMistType Wide => f.Built.Type("Int64");

    private ArrayLiteralFacts Facts => new(f.Built.Interner);

    [Fact]
    [Trait("Tier", "1")]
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
    [Trait("Tier", "1")]
    [InlineData("1", false)]
    [InlineData("[]", false)]
    [InlineData("[1]", false)]
    [InlineData("[1, default]", true)]
    [InlineData("(([new()]))", true)]
    [InlineData("[[]]", true)]
    [InlineData("[1, ([[default]])]", true)]
    [InlineData("[x => 1]", true)]
    [InlineData("[(int x) => 1]", false)]
    [InlineData("[(x => 1)]", false)]
    public void OnlyANonEmptyLiteralWithAnElementThatNeedsATargetWaits(string text, bool waits)
    {
        Assert.Equal(waits, ArrayArguments.AwaitsElementType(ParsedSyntax.Expression(text)));
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("[1]", "answered", "first")]
    [InlineData("[1]", "ambiguous", "first")]
    [InlineData("number", "unanswered", "first")]
    [InlineData("[]", "unanswered", "first")]
    [InlineData("[1] beside a failure", "unanswered", "first")]
    [InlineData("[1]", "unanswered", "unanswered")]
    [InlineData("[1]", "unanswered", "selected")]
    [InlineData("[1]", "unanswered", "ambiguous")]
    public void OnlyAnUnansweredCallWithASoundNonEmptyLiteralIsChosenAgain(string arguments, string first, string second)
    {
        IReadOnlyList<Expression> values = arguments switch
        {
            "number" => [Number()],
            "[]" => [Literal(f.Integer)],
            "[1]" => [Literal(f.Integer, Number())],
            _ => [Literal(f.Integer, Number()), new ErrorExpression(HandBuiltModel.Node())],
        };
        var again = new Call(values, second == "selected", second == "ambiguous");
        var call = new Call(values, first == "answered", first == "ambiguous") { Again = again };

        var chosen = ArrayLiteralTrials.Choose(call, Facts);

        Assert.Equal(second == "first" ? 0 : 1, call.Retypings);
        Assert.Same(second is "selected" or "ambiguous" ? again : call, chosen);
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData(true, false, 0, "Keep", 0)]
    [InlineData(false, false, 0, "Type", 0)]
    [InlineData(false, true, 0, "Type", 0)]
    [InlineData(false, false, 1, "Bind", 1)]
    [InlineData(false, true, 1, "Keep", 0)]
    [InlineData(false, false, 2, "Keep", 1)]
    public void ARefusedCallSettlesItsLiteralsAndAnUnansweredOneItsWaitingLiterals(
        bool selected, bool ambiguous, int argument, string expected, int probes)
    {
        var call = new Call([Literal(f.Integer, Number()), new UnboundContextualExpression(ParsedSyntax.Expression("[default]")), Number()], selected, ambiguous)
        {
            Waiting = 1,
        };

        Assert.Equal(expected, ArrayLiteralTrials.Recovery(call, argument, Facts).ToString());
        Assert.Equal(probes, call.Probes);
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("its own type", false, false)]
    [InlineData("its own type", true, true)]
    [InlineData("no common type", false, true)]
    [InlineData("no common type", true, true)]
    [InlineData("a number", true, false)]
    public void AFirstReadingTakesElementsOnlyFromALiteralWithoutAType(string form, bool retypes, bool takes)
    {
        Expression argument = form switch
        {
            "a number" => Number(),
            "no common type" => Mixed(Number(), Read(Wide)),
            _ => Literal(f.Integer, Number()),
        };

        Assert.Equal(takes, ArrayLiteralTargeting.Takes(argument, f.Array(Wide), retypes, Facts));
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData(false, false, 0)]
    [InlineData(true, false, 1)]
    [InlineData(true, true, 0)]
    public void ALengthIsProbedOnlyInTheSecondReadingOfElementsThatDoNotFit(bool retypes, bool fits, int probes)
    {
        var asked = 0;

        var whole = ArrayLiteralTargeting.TakesWhole(Literal(f.Integer, Number()), f.Array(fits ? Wide : f.Text), retypes, () => ++asked > 0, Facts);

        Assert.Equal(retypes, whole);
        Assert.Equal(probes, asked);
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("wider", true)]
    [InlineData("its length", true)]
    [InlineData("another length", false)]
    [InlineData("text", false)]
    [InlineData("failed", false)]
    [InlineData("no array", false)]
    [InlineData("optional", true)]
    [InlineData("borrowed", true)]
    [InlineData("nested", false)]
    public void ALiteralFitsWhereTheClosedArrayAndEveryElementDo(string form, bool fits)
    {
        var target = form switch
        {
            "its length" => Sized(Wide, 1),
            "another length" => Sized(Wide, 2),
            "text" => f.Array(f.Text),
            "failed" => f.Array(ErrorType.Instance),
            "no array" => Wide,
            "optional" => f.Array(f.Optional(Wide)),
            "borrowed" => f.Array(QualifiedType.Create(f.Integer, OwnershipKind.Borrowed)),
            "nested" => f.Array(f.Array(Wide)),
            _ => f.Array(Wide),
        };

        Assert.Equal(fits, ArrayLiteralConversion.Fits(Literal(f.Integer, Number()), target, f.Built.Interner));
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("its own type", false)]
    [InlineData("wider", true)]
    [InlineData("nested of its own type", false)]
    [InlineData("nested of a known length", true)]
    [InlineData("no common type", true)]
    public void ALiteralIsRetypedOnlyWhereItsOwnTypeDoesNotServe(string form, bool needed)
    {
        var inner = f.Array(f.Integer);
        var (literal, target) = form switch
        {
            "wider" => (Literal(f.Integer, Number()), f.Array(Wide)),
            "nested of its own type" => (Literal(inner, Literal(f.Integer, Number())), f.Array(inner)),
            "nested of a known length" => (Literal(Sized(f.Integer, 1), Literal(f.Integer, Number())), f.Array(inner)),
            "no common type" => (Mixed(Number(), Read(f.Text)), f.Array(ErrorType.Instance)),
            _ => (Literal(f.Integer, Number()), f.Array(f.Integer)),
        };

        Assert.Equal(needed, ArrayLiteralConversion.IsNeeded(literal, target, f.Built.Interner));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void RetargetingEntersEveryLevelAndKeepsTheLengthAndTheAnchors()
    {
        var box = HandBuiltModel.Class("Box");
        _ = HandBuiltModel.Conversion(box, f.Integer, box);
        var number = Read(f.Integer);
        var inner = Literal(f.Integer, number);
        var literal = Literal(f.Array(f.Integer), inner, Literal(f.Integer));

        var settled = Assert.IsType<ArrayLiteralExpression>(Settle(literal, f.Array(f.Array(box))));

        Assert.True(settled.IsTargetTyped);
        Assert.Same(literal.Node, settled.Node);
        Assert.Same(f.Array(box), settled.ElementType);
        Assert.Same(Sized(f.Array(box), 2), settled.Type);
        var nested = Assert.IsType<ArrayLiteralExpression>(settled.Elements[0]);
        Assert.Same(inner.Node, nested.Node);
        Assert.Same(Sized(box, 1), nested.Type);
        Assert.Same(number, Assert.IsType<ImplicitConversionExpression>(Assert.Single(nested.Elements)).Operand);
        Assert.Same(Sized(box, 0), settled.Elements[1].Type);
        Assert.Empty(f.Errors);
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("no target")]
    [InlineData("its own type")]
    [InlineData("a type it does not fit")]
    public void ATypedLiteralThatIsNotRetypedStaysTheSameNode(string form)
    {
        var literal = Literal(f.Integer, Number());
        var target = form switch
        {
            "no target" => null,
            "its own type" => f.Array(f.Integer),
            _ => f.Array(f.Text),
        };

        Assert.Same(literal, Settle(literal, target));
        Assert.Empty(f.Errors);
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(false)]
    [InlineData(true)]
    public void ALiteralWithoutATypeIsReportedOnceWhereItsOwnElementsDisagree(bool nested)
    {
        var mixed = Mixed(Number(), Read(f.Text));
        var beside = Literal(f.Integer, Number());
        var literal = nested ? Mixed(mixed, beside) : mixed;

        var failed = Assert.IsType<ErrorExpression>(Settle(literal, nested ? f.Array(f.Array(f.Integer)) : f.Array(f.Integer)));

        Assert.Equal(["MIST0376"], f.Errors);
        Assert.Same(literal.Node, failed.Node);
        if(nested)
        {
            Assert.Equal(mixed.Elements, Assert.IsType<ErrorExpression>(failed.Children[0]).Children);
            Assert.Same(beside, failed.Children[1]);
        }
        else
        {
            Assert.Equal(mixed.Elements, failed.Children);
        }
    }

    private Expression Settle(ArrayLiteralExpression literal, IMistType? target)
    {
        return ArrayArguments.Settle(literal, target, f.Fragments.Binding, f.Fragments.Builder);
    }

    private LiteralExpression Number()
    {
        return HandBuiltModel.Literal(f.Integer, 1);
    }

    private static LocalReferenceExpression Read(IMistType type)
    {
        return new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("read", type));
    }

    private ArrayLiteralExpression Literal(IMistType element, params Expression[] elements)
    {
        return new ArrayLiteralExpression(HandBuiltModel.Node(), element, elements, Sized(element, elements.Length));
    }

    private ArrayLiteralExpression Mixed(params Expression[] elements)
    {
        return new ArrayLiteralExpression(HandBuiltModel.Node(), ErrorType.Instance, elements, Sized(ErrorType.Instance, elements.Length))
        {
            HasNoCommonType = true,
        };
    }

    private IMistType Sized(IMistType element, int length)
    {
        return f.Fragments.Builder.Resolver.ConstructArray(element, length);
    }

    private sealed class Call(IReadOnlyList<Expression> arguments, bool selected, bool ambiguous) : IArrayLiteralCall
    {
        public bool Selected => selected;

        public bool Ambiguous => ambiguous;

        public IReadOnlyList<IFailureValue> Arguments => arguments;

        public Call? Again { get; init; }

        public int Waiting { get; init; } = -1;

        public int Retypings { get; private set; }

        public int Probes { get; private set; }

        public bool AwaitsElements(int argument)
        {
            Probes++;
            return argument == Waiting;
        }

        public IArrayLiteralCall Retyped()
        {
            Retypings++;
            return Again!;
        }
    }
}