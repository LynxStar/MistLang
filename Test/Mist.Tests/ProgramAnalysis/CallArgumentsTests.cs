using Mist.ProgramAnalysis;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.DeclarationTierFragments;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class CallArgumentsTests
{
    private readonly DeclarationTierFragments f = new();

    [Theory]
    [InlineData("binary")]
    [InlineData("unary")]
    [InlineData("compound")]
    [InlineData("cast")]
    [InlineData("implicit")]
    public void AnOperatorOrCastPairsItsOperandsWithItsParameters(string shape)
    {
        var left = Parameter("a", f.Engine, false, false, OwnershipKind.Borrowed);
        var right = Parameter("e", f.Engine, false, false, OwnershipKind.Owned);
        var a = Value("a");
        var e = Value("e");
        var modifiers = DeclarationFragments.Public with { IsStatic = true };
        var binary = new Operator(OperatorKind.Plus, f.Int32, [left, right], modifiers);
        var unary = new Operator(OperatorKind.Minus, f.Int32, [right], modifiers);
        var cast = new CastOperator(f.Int32, right, isImplicit: shape == "implicit", modifiers);

        object node = shape switch
        {
            "binary" => new BinaryExpression(HandBuiltModel.Node(), a, BinaryOperatorKind.Add, e, f.Int32) { Operator = binary },
            "unary" => new UnaryExpression(HandBuiltModel.Node(), UnaryOperatorKind.Negate, e, f.Int32) { Operator = unary },
            "compound" => new CompoundAssignmentExpression(HandBuiltModel.Node(), a, BinaryOperatorKind.Add, e, f.Int32, binary, IncrementForm.None),
            "cast" => new CastExpression(HandBuiltModel.Node(), e, f.Int32, [new ConversionFunction(cast, f.Engine, f.Int32)], f.Int32),
            _ => new ImplicitConversionExpression(HandBuiltModel.Node(), e, f.Int32, [new ConversionFunction(cast, f.Engine, f.Int32)]),
        };
        IReadOnlyList<(Expression, Parameter)> expected = shape is "binary" or "compound" ? [(a, left), (e, right)] : [(e, right)];

        Assert.True(CallArguments.IsOperatorCall(node));
        Assert.Equal(expected, CallArguments.Of(node, f.Clones)!.Select(pair => (pair.Argument, pair.Parameter)));
    }

    [Fact]
    public void AnOperatorWithNoDeclarationIsNoCall()
    {
        var plain = new BinaryExpression(HandBuiltModel.Node(), Value("a"), BinaryOperatorKind.Add, Value("b"), f.Int32);

        Assert.False(CallArguments.IsOperatorCall(plain));
        Assert.Null(CallArguments.Of(plain, f.Clones));
    }

    [Theory]
    [InlineData("an intrinsic operator", false)]
    [InlineData("a projected operator", true)]
    [InlineData("a projected method's object parameter", true)]
    [InlineData("a projected method's ref parameter", false)]
    [InlineData("a Mist method's unrestricted parameter", false)]
    public void AnOwnedValueIsTakenOwnedOnlyByAParameterDotNetDeclares(string callee, bool moved)
    {
        var declared = new ParameterModifier(false, callee.EndsWith("ref parameter", StringComparison.Ordinal), OwnershipKind.Unrestricted);
        var parameter = new Parameter("value", HandBuiltModel.Class("Object"), declared) { DeclarationNode = DeclarationFragments.At<Generated.ParameterNode>() };
        var e = Value("e");
        var modifiers = DeclarationFragments.Public with
        {
            IsStatic = true,
            IsIntrinsic = callee == "an intrinsic operator",
            IsClrProjected = callee.StartsWith("a projected", StringComparison.Ordinal),
        };
        object node = callee.EndsWith("operator", StringComparison.Ordinal)
            ? new UnaryExpression(HandBuiltModel.Node(), UnaryOperatorKind.Negate, e, f.Int32) { Operator = new Operator(OperatorKind.Minus, f.Int32, [parameter], modifiers) }
            : OwnedSlotFragments.Call(new Method("Take", f.Void, [parameter], modifiers), e);

        var taken = Assert.Single(CallArguments.Of(node, f.Clones)!).Taken;

        Assert.Equal(moved ? declared with { Ownership = OwnershipKind.Owned } : declared, taken);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ADotNetIndexerIsACallThatTakesAnOwnedIndexAndAMistIndexerIsNot(bool projected)
    {
        var key = new Parameter("key", HandBuiltModel.Class("Object"));
        var indexer = new Indexer(f.Int32, [key], DeclarationFragments.Public with { IsClrProjected = projected }) { DeclaringType = HandBuiltModel.Class("Table") };
        var e = Value("e");
        var index = new IndexExpression(HandBuiltModel.Node(), Value("h"), e, f.Int32) { Indexer = indexer };

        Assert.Equal(projected, CallArguments.IsOperatorCall(index));

        if(projected)
        {
            var pair = Assert.Single(CallArguments.Of(index, f.Clones)!);
            Assert.Same(e, pair.Argument);
            Assert.Equal(OwnershipKind.Owned, pair.Taken.Ownership);
        }
        else
        {
            Assert.Null(CallArguments.Of(index, f.Clones));
        }
    }

    private LocalReferenceExpression Value(string name)
    {
        return new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable(name, f.Engine));
    }
}