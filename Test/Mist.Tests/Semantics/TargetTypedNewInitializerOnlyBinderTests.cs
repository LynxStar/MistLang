using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Generators;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class TargetTypedNewInitializerOnlyBinderTests
{
    [Fact]
    public void ATypedLocal_BindsLikeAnEmptyArgumentListWithTheSameBlock()
    {
        var f = new BindingFragments();
        var thing = HandBuiltModel.Class("Thing");
        var constructor = Constructor(thing);
        thing.ConstructorsList.Add(constructor);
        f.Register(thing);
        var written = ParsedSyntax.Statement("Thing made = new { };");
        var controlSyntax = ParsedSyntax.Statement("Thing control = new() { };");

        var bound = Assert.IsType<NewExpression>(BindLocal(f, written).Initializer);
        var control = Assert.IsType<NewExpression>(BindLocal(f, controlSyntax).Initializer);

        Assert.Same(InitializerOnly(written), bound.Node);
        Assert.Same(thing, bound.Type);
        Assert.Same(constructor, bound.Constructor);
        Assert.Empty(bound.Arguments);
        Assert.Empty(bound.Initializer);
        Assert.Same(control.Type, bound.Type);
        Assert.Same(control.Constructor, bound.Constructor);
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    [Fact]
    public void AnArgument_IsTrialBoundUnderEachCandidateAndSettlesOnTheOneItConstructs()
    {
        var f = new BindingFragments();
        f.Register(f.Built.Type("Array<,>"));
        var owner = HandBuiltModel.Class("Api");
        var thing = HandBuiltModel.Class("Thing");
        var other = HandBuiltModel.Class("Other");
        var intType = f.Built.Type("Int32");
        var chosen = BindingFragments.Member(owner, "Pick", intType, thing);
        _ = BindingFragments.Member(owner, "Pick", intType, other);
        other.ConstructorsList.Add(Constructor(other, intType, intType));
        _ = f.Local("api", owner);
        var call = ParsedSyntax.Postfix("api.Pick(new { })");

        var bound = Assert.IsType<InvocationExpression>(PostfixBinder.BindPostfix(call, f.Binding, f.Builder));

        Assert.Same(chosen, bound.Method);
        Assert.Same(thing, Assert.IsType<NewExpression>(Assert.Single(bound.Arguments)).Type);
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    [Fact]
    public void AnInferredLocal_IsRefusedForWantOfATargetAtTheExpression()
    {
        var f = new BindingFragments();
        var written = ParsedSyntax.Statement("var c = new { };");

        var declaration = BindLocal(f, written);

        Assert.True(declaration.Local.IsFailed);
        Assert.Same(InitializerOnly(written), Assert.IsType<ErrorExpression>(declaration.Initializer).Node);
        var diagnostic = Assert.Single(f.Diagnostics.ToImmutableArray());
        Assert.Equal("MIST0378", diagnostic.Number.Value);
        Assert.Equal(9, diagnostic.Position().Start.Column);
    }

    private static TargetTypedNewExpressionNoArgsPrimaryNode InitializerOnly(StatementNode syntax)
    {
        var declaration = Assert.IsType<VariableDeclarationStatementStatementNode>(syntax).VariableDeclaration;
        var initializer = declaration is TypedVariableDeclarationVariableDeclarationStatementNode typed
            ? typed.Initializer
            : Assert.IsType<InferredVariableDeclarationVariableDeclarationStatementNode>(declaration).Initializer;
        return Assert.IsType<TargetTypedNewExpressionNoArgsPrimaryNode>(
            Assert.IsType<PostfixExpressionUnaryNode>(MistAstGenerator.ExtractUnary(initializer)).Primary.Target);
    }

    private static Constructor Constructor(ClassType owner, params IMistType[] types)
    {
        return new Constructor(owner.Name, owner, types.Select((type, i) => new Parameter($"p{i}", type)).ToList(), DeclarationFragments.Public)
        {
            DeclaringType = owner,
            Scope = owner.Scope,
        };
    }

    private static LocalDeclarationStatement BindLocal(BindingFragments f, StatementNode declaration)
    {
        return Assert.IsType<LocalDeclarationStatement>(StatementBinder.BindStatement(declaration, f.Binding, f.Builder));
    }
}