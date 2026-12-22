using Mist.Generated;
using Mist.ProgramAnalysis;
using Mist.ProgramModel;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

// Tier 2: the argument binder's settlement of `take(items[index]...)` over hand-built syntax and declared shells.
[Trait("Tier", "2")]
public sealed class SpreadPlaceBindingTests
{
    private readonly BindingFragments f = new();
    private readonly StructType part;
    private readonly TupleType pair;
    private readonly ConstructedType items;

    public SpreadPlaceBindingTests()
    {
        part = HandBuiltModel.OwnedStruct("Part");
        pair = new TupleType([part, part]);
        var array = f.Built.Type(WellKnownTypes.Array.Name);
        array.TypeParametersList.Add(new TypeParameter("Element", 0, array.Scope, array));
        array.TypeParametersList.Add(new TypeParameter("Length", 1, array.Scope, array) { IsDependent = true, Domain = f.Built.Type("Int32") });
        items = new ConstructedType(array, [pair, new LiftedType(f.Built.Type("Int32"), 1L)]);
        Declare(f.Function("next", f.Built.Type("Int32")));
        Declare(f.Function("make", items));
        _ = f.Local("items", items);
        _ = f.Local("i", f.Built.Type("Int32"));
    }

    [Fact]
    public void AnElementLentToABorrowedSlot_IsReachedInItsArrayByEverySlot()
    {
        var elements = Take(Borrowed(), "items", BindingFragments.Expression(BindingFragments.Identifier("i")));

        Assert.All(elements, element =>
        {
            Assert.Equal("items", Assert.IsType<LocalReferenceExpression>(element.Receiver).Local.Name);
            Assert.Equal("i", Assert.IsType<LocalReferenceExpression>(element.Index).Local.Name);
        });
        Assert.Equal([false, true], elements.Select(element => element.IsRepeated));
    }

    [Fact]
    public void AComputedArrayAndIndexAreEachEvaluatedByTheFirstSlotOnly()
    {
        var call = Bind(Borrowed(), BindingFragments.Expression(
            BindingFragments.Identifier("make"), new InvocationSuffixPostfixSuffixNode(), At(Next()), new SpreadSuffixPostfixSuffixNode()));

        var elements = Elements(call);
        var array = Assert.IsType<SpreadSourceExpression>(elements[0].Receiver);
        var index = Assert.IsType<SpreadSourceExpression>(elements[0].Index);
        Assert.Same(array, Assert.IsType<SpreadSourceReadExpression>(elements[1].Receiver).Source);
        Assert.Same(index, Assert.IsType<SpreadSourceReadExpression>(elements[1].Index).Source);
        Assert.Equal(["make", "next"], BodyWalker.DescendantsAndSelf(call).OfType<InvocationExpression>().Skip(1).Select(inner => inner.Method?.Name));
    }

    [Fact]
    public void AnElementNoSlotBorrows_IsReadAsOneTuple()
    {
        var call = Bind(
            [new Parameter("a", part), new Parameter("b", part)],
            BindingFragments.Expression(BindingFragments.Identifier("items"), At(Next()), new SpreadSuffixPostfixSuffixNode()));

        var receivers = call.Arguments.Select(argument => Assert.IsType<MemberAccessExpression>(Unwrapped(argument)).Receiver).ToList();
        var source = Assert.IsType<SpreadSourceExpression>(receivers[0]);
        _ = Assert.IsType<IndexExpression>(source.Operand);
        Assert.Same(source, Assert.IsType<SpreadSourceReadExpression>(receivers[1]).Source);
    }

    private List<IndexExpression> Take(List<Parameter> parameters, string array, ExpressionNode index)
    {
        return Elements(Bind(parameters, BindingFragments.Expression(
            BindingFragments.Identifier(array), At(index), new SpreadSuffixPostfixSuffixNode())));
    }

    private static List<IndexExpression> Elements(InvocationExpression call)
    {
        var accesses = call.Arguments.Select(argument => Assert.IsType<MemberAccessExpression>(Unwrapped(argument))).ToList();
        Assert.Equal(["Item1", "Item2"], accesses.Select(access => access.MemberName));
        return [.. accesses.Select(access => Assert.IsType<IndexExpression>(access.Receiver))];
    }

    private static Expression Unwrapped(Expression argument)
    {
        return argument is CloneExpression clone ? clone.Source : argument;
    }

    private List<Parameter> Borrowed()
    {
        var modifier = new ParameterModifier(false, false, OwnershipKind.Borrowed);
        return [new Parameter("a", part, modifier), new Parameter("b", part, modifier)];
    }

    private static IndexSuffixPostfixSuffixNode At(ExpressionNode index)
    {
        var suffix = BindingFragments.At<IndexSuffixPostfixSuffixNode>();
        suffix.Index = index;
        return suffix;
    }

    private static ExpressionNode Next()
    {
        return BindingFragments.Expression(BindingFragments.Identifier("next"), new InvocationSuffixPostfixSuffixNode());
    }

    private InvocationExpression Bind(List<Parameter> parameters, ExpressionNode argument)
    {
        Declare(new Method("take", f.Built.Type("Int32"), parameters, new MemberModifiers()) { Scope = f.Scope });
        var call = Assert.IsType<InvocationExpression>(f.Bind(
            BindingFragments.Identifier("take"), new InvocationSuffixPostfixSuffixNode { Arguments = BindingFragments.Arguments(argument) }));
        Assert.Empty(f.Diagnostics.ToImmutableArray());
        return call;
    }

    private void Declare(Method function)
    {
        var node = BindingFragments.At<LocalFunctionDeclarationNode>();
        node.Name = BindingFragments.Token(function.Name);
        f.Scope.DeclareLocalFunction(node, function, f.Diagnostics);
    }
}