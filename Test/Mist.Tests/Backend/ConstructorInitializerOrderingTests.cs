using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

public sealed class ConstructorInitializerOrderingTests
{
    [Fact]
    [Trait("Tier", "1")]
    public void Apply_ConstructsOnceAndWritesEachMemberBeforeReadingTheNextValue()
    {
        var node = HandBuiltModel.Node();
        var integer = new GenericDefaultShapes().Integer;
        var product = new TypeParameter("T", 0, new Scope(null), null);
        product.ConstraintsList.Add(new ConstructorConstraint([integer]));
        var first = new LocalReferenceExpression(node, new LocalVariable("first", integer) { IsRef = true });
        var second = new LocalReferenceExpression(node, new LocalVariable("second", integer) { IsRef = true });
        var allocation = new NewExpression(node, product, [HandBuiltModel.Literal(integer, 7L)], null,
            [new(node, "Width", first, integer), new(node, "Height", second, integer)], [integer]);

        string render(Expression expression)
        {
            return expression switch
            {
                NewExpression { Initializer.Count: 0 } => "__construct_T_0(7)",
                _ when ReferenceEquals(expression, first) => "first",
                _ when ReferenceEquals(expression, second) => "second",
                _ => throw new InvalidOperationException("Unexpected initializer render input."),
            };
        }

        var emitted = ConstructorInitializers.Apply(allocation, render, entry => render(entry.Value));

        Assert.Equal(
            "((System.Func<T, int, T>)((__constructed1, __initialized1) => { __constructed1.Height = __initialized1; return __constructed1; }))("
            + "((System.Func<T, int, T>)((__constructed0, __initialized0) => { __constructed0.Width = __initialized0; return __constructed0; }))("
            + "__construct_T_0(7), first), second)",
            emitted);
    }
    [Fact]
    [Trait("Tier", "1")]
    public void AnInitializerOnACreationLeftToCSharp_WritesItsMembersToTheConstructedValue()
    {
        var node = HandBuiltModel.Node();
        var integer = new GenericDefaultShapes().Integer;
        var product = new TypeParameter("T", 0, new Scope(null), null);
        product.ConstraintsList.Add(new ConstructorConstraint([integer]));
        var allocation = new NewExpression(node, product, [HandBuiltModel.Literal(integer, 7)], null,
            [new(node, "Width", HandBuiltModel.Literal(integer, 3), integer)], null)
        { IsLeftToCSharp = true };

        Assert.Equal(
            "((System.Func<T, int, T>)((__constructed0, __initialized0) => { __constructed0.Width = __initialized0; return __constructed0; }))(T.__New(7), 3)",
            BodyEmitter.Render(allocation, new DiagnosticBag()));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(null, "((System.Func<Bag, int, Bag>)((__constructed1, __initialized1) => { __constructed1.Add(__initialized1); return __constructed1; }))("
        + "((System.Func<Bag, int, Bag>)((__constructed0, __initialized0) => { __constructed0.Add(__initialized0); return __constructed0; }))(new Bag(), 1), 2)")]
    [InlineData("Standard.IEnumerable<>", "new Bag() { 1, 2 }")]
    [InlineData("System.Collections.IEnumerable", "new Bag() { 1, 2 }")]
    public void ElementsAreAddedByCallsOnlyWhereTheTypeIsNoEnumerable(string? sequence, string expected)
    {
        var node = HandBuiltModel.Node();
        var model = new HandBuiltModel();
        var integer = model.Type("Int32");
        var root = HandBuiltModel.Class("Root");
        var bag = HandBuiltModel.Class("Bag", root);
        var add = new Method("Add", model.Type("Void"), [new Parameter("value", integer)], new MemberModifiers { Accessibility = Accessibility.Public }) { DeclaringType = bag };
        bag.MethodsList.Add(add);
        if(sequence is not null)
        {
            var dot = sequence.LastIndexOf('.');
            root.BaseAbstractTypes.Add(new AbstractType(sequence[(dot + 1)..], sequence[..dot], new Scope(null), null, null));
        }

        ObjectInitializerAssignment element(int value)
        {
            return new(node, null, HandBuiltModel.Literal(integer, value), null, add) { AddParameterTypes = [integer] };
        }

        var creation = new NewExpression(node, bag, [], null, [element(1), element(2)], null);

        Assert.Equal(expected, BodyEmitter.Render(creation, new DiagnosticBag()).Replace("global::", "", StringComparison.Ordinal));
    }
}