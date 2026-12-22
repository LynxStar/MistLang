using Mist.Generated;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

// Tier 2: the argument binder's expansion of `f(operand...)` into the slots of `f(int, string, int)`, reached
// through the postfix binder over hand-built syntax. A spread decomposes one tuple value (variadics Requirement
// 8.2), so whatever evaluates is in the model once and the elements after the first read what it left.
[Trait("Tier", "2")]
public sealed class SpreadEvaluationBindingTests
{
    private readonly BindingFragments f = new();
    private readonly TupleType triple;

    public SpreadEvaluationBindingTests()
    {
        triple = new TupleType([f.Built.Type("Int32"), f.Built.Type("String"), f.Built.Type("Int32")]);
        Declare(f.Function("make", triple));
        Declare(f.Function("take", f.Built.Type("Int32"), [.. triple.ElementTypes]));
    }

    [Fact]
    public void ACallSpreadIntoFixedSlots_IsEvaluatedByTheFirstElementAndReadByTheRest()
    {
        var call = BindTake(BindingFragments.Expression(
            BindingFragments.Identifier("make"), new InvocationSuffixPostfixSuffixNode(), new SpreadSuffixPostfixSuffixNode()));

        var elements = call.Arguments.Select(Assert.IsType<MemberAccessExpression>).ToList();
        Assert.Equal(["Item1", "Item2", "Item3"], elements.Select(element => element.MemberName));
        Assert.Equal(triple.ElementTypes, elements.Select(element => element.Type));
        var source = Assert.IsType<SpreadSourceExpression>(elements[0].Receiver);
        Assert.All(elements.Skip(1), element => Assert.Same(source, Assert.IsType<SpreadSourceReadExpression>(element.Receiver).Source));
        Assert.Equal("make", Assert.Single(BodyWalker.DescendantsAndSelf(call).OfType<InvocationExpression>(), inner => !ReferenceEquals(inner, call)).Method?.Name);
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    [Fact]
    public void ALocalSpreadIntoFixedSlots_IsReadByEachElement()
    {
        _ = f.Local("t", triple);

        var call = BindTake(BindingFragments.Expression(BindingFragments.Identifier("t"), new SpreadSuffixPostfixSuffixNode()));

        Assert.All(call.Arguments, argument => _ = Assert.IsType<LocalReferenceExpression>(Assert.IsType<MemberAccessExpression>(argument).Receiver));
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    [Fact]
    public void EachElement_NamesTheFieldItReads()
    {
        _ = f.Local("t", triple);

        var call = BindTake(BindingFragments.Expression(BindingFragments.Identifier("t"), new SpreadSuffixPostfixSuffixNode()));

        Assert.Equal(triple.PositionalFields, call.Arguments.Select(argument =>
            Assert.IsType<FieldResult>(Assert.IsType<MemberAccessExpression>(argument).Member).Field));
    }

    [Fact]
    public void AFieldSpreadIntoFixedSlots_IsReadInPlaceByEachElement()
    {
        var holder = HandBuiltModel.Class("Holder");
        holder.FieldsList.Add(new Field("Pack", triple, OwnershipKind.Unrestricted, DeclarationFragments.Public) { DeclaringType = holder });
        _ = f.Local("h", holder);
        var pack = BindingFragments.At<MemberAccessSuffixPostfixSuffixNode>();
        pack.Name = BindingFragments.Token("Pack");

        var call = BindTake(BindingFragments.Expression(BindingFragments.Identifier("h"), pack, new SpreadSuffixPostfixSuffixNode()));

        Assert.All(call.Arguments, argument => Assert.Equal("Pack", Assert.IsType<MemberAccessExpression>(Assert.IsType<MemberAccessExpression>(argument).Receiver).MemberName));
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void AnEmptySpreadFillsNoSlotAndStaysOnTheCallWhereItIsWritten(int position)
    {
        Declare(f.Function("none", new TupleType([])));
        Declare(f.Function("one", f.Built.Type("Int32"), f.Built.Type("Int32")));
        _ = f.Local("n", f.Built.Type("Int32"));
        var written = new List<ExpressionNode> { BindingFragments.Expression(BindingFragments.Identifier("n")) };
        written.Insert(position, None());

        var call = Bind("one", [.. written]);

        _ = Assert.IsType<LocalReferenceExpression>(Assert.Single(call.Arguments));
        var empty = Assert.Single(call.EmptySpreads);
        Assert.Equal(position, empty.Before);
        Assert.Equal("none", Assert.IsType<InvocationExpression>(empty.Spread.Operand).Method?.Name);
        var walked = BodyWalker.ChildrenOf(call).ToList();
        Assert.Same(empty.Spread, walked[walked.Count - 2 + position]);
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    [Fact]
    public void AnEmptySpreadStaysOnTheConstructionItIsWrittenIn()
    {
        Declare(f.Function("none", new TupleType([])));
        var bag = HandBuiltModel.Class("Bag");
        bag.ConstructorsList.Add(new Constructor("Bag", bag, [], DeclarationFragments.Public) { DeclaringType = bag });
        var creation = BindingFragments.At<TargetTypedNewExpressionPrimaryNode>();
        creation.Arguments = BindingFragments.Arguments(None());

        Expression bound;
        using(f.Binding.PushTargetType(bag))
        {
            bound = f.Bind(creation);
        }

        var made = Assert.IsType<NewExpression>(bound);
        Assert.Empty(made.Arguments);
        Assert.Contains(Assert.Single(made.EmptySpreads).Spread, BodyWalker.ChildrenOf(made));
    }

    [Fact]
    public void AnEmptyLocalSpread_LeavesNothingToEvaluate()
    {
        Declare(f.Function("zero", f.Built.Type("Int32")));
        _ = f.Local("t", new TupleType([]));

        var call = Bind("zero", BindingFragments.Expression(BindingFragments.Identifier("t"), new SpreadSuffixPostfixSuffixNode()));

        Assert.Empty(call.Arguments);
        Assert.Empty(call.EmptySpreads);
    }

    private static ExpressionNode None()
    {
        return BindingFragments.Expression(
            BindingFragments.Identifier("none"), new InvocationSuffixPostfixSuffixNode(), new SpreadSuffixPostfixSuffixNode());
    }

    private void Declare(Method function)
    {
        var node = BindingFragments.At<LocalFunctionDeclarationNode>();
        node.Name = BindingFragments.Token(function.Name);
        f.Scope.DeclareLocalFunction(node, function, f.Diagnostics);
    }

    private InvocationExpression BindTake(ExpressionNode argument)
    {
        return Bind("take", argument);
    }

    private InvocationExpression Bind(string name, params ExpressionNode[] arguments)
    {
        return Assert.IsType<InvocationExpression>(f.Bind(
            BindingFragments.Identifier(name), new InvocationSuffixPostfixSuffixNode { Arguments = BindingFragments.Arguments(arguments) }));
    }
}