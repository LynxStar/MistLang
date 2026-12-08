using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

/// <summary>
/// The binder marks a member's context-clause binding, which ownership-v3 Requirement 13.4 reads as a lease of the installed
/// value, apart from the member's parameters, which it binds in the same scope.
/// </summary>
[Trait("Tier", "2")]
public sealed class ClauseBindingBindingTests
{
    private readonly BindingFragments fragment = new();

    [Theory]
    [InlineData("ctx", true)]
    [InlineData("p", false)]
    public void OnlyAMembersContextClauseBindingIsBoundAsAClauseBinding(string named, bool clause)
    {
        var type = HandBuiltModel.Class("Gear");
        fragment.Register(type);
        var method = new Method("Use", type, [new Parameter("p", type)], DeclarationFragments.Public)
        {
            Scope = fragment.Scope,
            Body = new Block(new BlockNode { Statements = [Returning(BindingFragments.Expression(BindingFragments.Identifier(named)))] }),
        };
        method.ContextBindingsList.Add(new ContextBinding(type, "ctx"));

        BodyBinder.BindDelegate(method, fragment.Builder);

        var bound = Assert.IsType<LocalReferenceExpression>(Assert.IsType<ReturnStatement>(Assert.Single(method.Body!.Statements)).Value).Local;
        Assert.Equal(clause, bound.IsClauseBound);
        Assert.Equal(clause, bound.IsContextBound);
    }

    private static ReturnStatementStatementNode Returning(ExpressionNode value)
    {
        return new ReturnStatementStatementNode { ReturnStatement = new ReturnStatementNode { Value = value } };
    }
}