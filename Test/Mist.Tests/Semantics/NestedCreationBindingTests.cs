using Mist.Generated;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class NestedCreationBindingTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void TheConstructorClosesItsDeclaringTypeAndItsOwnArguments(bool genericNested, bool noArguments)
    {
        var f = new BindingFragments();
        var outer = new ClassType("Outer<>", "Probe", f.Types, null, null) { Modifiers = DeclarationFragments.Public };
        _ = DeclarationFragments.Parameter(outer, outer.Scope, "T");
        var nested = new ClassType(genericNested ? "Inner<>" : "Inner", "Probe", outer.Scope, outer, null) { Modifiers = DeclarationFragments.Public };
        if(genericNested)
        {
            _ = DeclarationFragments.Parameter(nested, nested.Scope, "U");
        }

        outer.NestedTypes.Add(nested);
        f.Register(outer);
        var suffix = new ObjectCreationNestedNode
        {
            Name = BindingFragments.Name("Inner"),
            TypeArgs = genericNested ? BindingFragments.TypeArguments("String") : null,
        };
        PrimaryNode syntax = noArguments
            ? new ObjectCreationExpressionNoArgsPrimaryNode
            {
                Type = BindingFragments.Name("Outer"),
                TypeArgs = BindingFragments.TypeArguments("Int32"),
                Nested = suffix,
                Initializer = new PropertyInitializerBlockNode(),
            }
            : new ObjectCreationExpressionPrimaryNode
            {
                Type = BindingFragments.Name("Outer"),
                TypeArgs = BindingFragments.TypeArguments("Int32"),
                Nested = suffix,
            };
        syntax.Origin = HandBuiltModel.Node().Origin;

        var creation = Assert.IsType<NewExpression>(ExpressionBinder.BindExpression(BindingFragments.Expression(syntax), f.Binding, f.Builder));

        var closed = Assert.IsType<ConstructedType>(creation.Type);
        Assert.Same(nested, closed.Definition);
        var enclosing = Assert.IsType<ConstructedType>(closed.Enclosing);
        Assert.Same(outer, enclosing.Definition);
        Assert.Same(f.Built.Type("Int32"), Assert.Single(enclosing.TypeArguments));
        if(genericNested)
        {
            Assert.Same(f.Built.Type("String"), Assert.Single(closed.TypeArguments));
        }

        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }
}