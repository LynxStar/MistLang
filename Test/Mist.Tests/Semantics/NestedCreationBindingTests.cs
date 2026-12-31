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
        var type = genericNested ? "Outer<Int32>.Inner<String>" : "Outer<Int32>.Inner";
        var syntax = ParsedSyntax.Expression(noArguments ? $"new {type} {{ }}" : $"new {type}()");

        var creation = Assert.IsType<NewExpression>(ExpressionBinder.BindExpression(syntax, f.Binding, f.Builder));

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