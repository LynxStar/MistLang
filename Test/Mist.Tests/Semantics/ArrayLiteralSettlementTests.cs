using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class ArrayLiteralSettlementTests
{
    private readonly FlagsFragments f = new();

    private IMistType Wide => f.Built.Type("Int64");

    [Theory]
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
}