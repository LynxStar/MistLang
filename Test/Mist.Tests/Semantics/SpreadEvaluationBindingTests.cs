using Mist.Generated;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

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
        var call = Bind("take(make()...)");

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

        var call = Bind("take(t...)");

        Assert.All(call.Arguments, argument => _ = Assert.IsType<LocalReferenceExpression>(Assert.IsType<MemberAccessExpression>(argument).Receiver));
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    [Fact]
    public void EachElement_NamesTheFieldItReads()
    {
        _ = f.Local("t", triple);

        var call = Bind("take(t...)");

        Assert.Equal(triple.PositionalFields, call.Arguments.Select(argument =>
            Assert.IsType<FieldResult>(Assert.IsType<MemberAccessExpression>(argument).Member).Field));
    }

    [Fact]
    public void AFieldSpreadIntoFixedSlots_IsReadInPlaceByEachElement()
    {
        var holder = HandBuiltModel.Class("Holder");
        holder.FieldsList.Add(new Field("Pack", triple, OwnershipKind.Unrestricted, DeclarationFragments.Public) { DeclaringType = holder });
        _ = f.Local("h", holder);

        var call = Bind("take(h.Pack...)");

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
        var call = Bind(position == 0 ? "one(none()..., n)" : "one(n, none()...)");

        _ = Assert.IsType<LocalReferenceExpression>(Assert.Single(call.Arguments));
        var match = Assert.Single(call.Form!.Value.Arguments);
        Assert.Equal(0, match.OriginalSlot);
        Assert.Same(f.Built.Type("Int32"), match.Target);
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
        var creation = ParsedSyntax.Postfix("new(none()...)");

        Expression bound;
        using(f.Binding.PushTargetType(bag))
        {
            bound = PostfixBinder.BindPostfix(creation, f.Binding, f.Builder);
        }

        var made = Assert.IsType<NewExpression>(bound);
        Assert.Empty(made.Arguments);
        Assert.Empty(made.Form!.Value.Arguments);
        Assert.Contains(Assert.Single(made.EmptySpreads).Spread, BodyWalker.ChildrenOf(made));
    }

    [Fact]
    public void AnEmptyLocalSpread_LeavesNothingToEvaluate()
    {
        Declare(f.Function("zero", f.Built.Type("Int32")));
        _ = f.Local("t", new TupleType([]));

        var call = Bind("zero(t...)");

        Assert.Empty(call.Arguments);
        Assert.Empty(call.EmptySpreads);
    }

    private void Declare(Method function)
    {
        var node = BindingFragments.At<LocalFunctionDeclarationNode>();
        node.Name = BindingFragments.Token(function.Name);
        f.Scope.DeclareLocalFunction(node, function, f.Diagnostics);
    }

    private InvocationExpression Bind(string text)
    {
        return Assert.IsType<InvocationExpression>(PostfixBinder.BindPostfix(ParsedSyntax.Postfix(text), f.Binding, f.Builder));
    }
}