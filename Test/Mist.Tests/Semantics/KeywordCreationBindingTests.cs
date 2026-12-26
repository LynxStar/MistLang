using Mist.Generated;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class KeywordCreationBindingTests
{
    [Fact]
    public void AnIntConstructorNamesTheReservedType()
    {
        var f = new BindingFragments();
        var syntax = BindingFragments.At<PrimitiveObjectCreationExpressionPrimaryNode>();
        syntax.Type = new IntTypePrimitiveTypeNode();

        var creation = Assert.IsType<NewExpression>(ExpressionBinder.BindExpression(BindingFragments.Expression(syntax), f.Binding, f.Builder));

        Assert.Same(f.Built.Type("Int32"), creation.Type);
        Assert.Empty(creation.Arguments);
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    [Fact]
    public void AStringConstructorSelectsItsSignatureAndPreservesArgumentOrder()
    {
        var f = new BindingFragments();
        var text = f.Built.Type("String");
        var character = f.Built.Type("Char");
        f.Register(character);
        var integer = f.Built.Type("Int32");
        var constructor = new Constructor("String", text,
            [new Parameter("character", character), new Parameter("count", integer)], DeclarationFragments.Public)
        {
            DeclaringType = text,
            Scope = text.Scope,
        };
        text.ConstructorsList.Add(constructor);
        _ = f.Local("character", character);
        _ = f.Local("count", integer);
        var syntax = BindingFragments.At<PrimitiveObjectCreationExpressionPrimaryNode>();
        syntax.Type = new StringTypePrimitiveTypeNode();
        syntax.Arguments = BindingFragments.Arguments(
            BindingFragments.Expression(BindingFragments.Identifier("character")),
            BindingFragments.Expression(BindingFragments.Identifier("count")));

        var creation = Assert.IsType<NewExpression>(ExpressionBinder.BindExpression(BindingFragments.Expression(syntax), f.Binding, f.Builder));

        Assert.Same(text, creation.Type);
        Assert.Same(constructor, creation.Constructor);
        Assert.Equal(new[] { "character", "count" }, creation.Arguments.Select(argument => Assert.IsType<LocalReferenceExpression>(argument).Local.Name));
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }
}