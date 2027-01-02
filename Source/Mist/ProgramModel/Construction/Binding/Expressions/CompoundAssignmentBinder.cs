using Mist.Generated;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Storm.Runtime;

namespace Mist.ProgramModel.Construction.Binding.Expressions;

internal static class CompoundAssignmentBinder
{
    public static Expression Bind(
        SyntaxNode node, VoidCoalescingNode targetNode, string lexeme, ExpressionNode valueNode, BindingContext ctx, BuilderContext context)
    {
        return (Expression)CompoundUpdates.Bind(targetNode, lexeme, new CompoundUpdateSite(node, ctx, context, IncrementForm.None, targetNode, valueNode));
    }

    public static Expression BindIncrement(
        SyntaxNode node, Expression target, string lexeme, IncrementForm form, BindingContext ctx, BuilderContext context)
    {
        return (Expression)CompoundUpdates.Increment(target, lexeme, new CompoundUpdateSite(node, ctx, context, form, null, null));
    }

    public static bool Increments(IMistType type)
    {
        return CompoundUpdates.Increments(type, CompoundUpdateFacts.Instance);
    }

    internal static LiteralExpression? OwnOne(SyntaxNode node, IMistType target)
    {
        return (LiteralExpression?)CompoundUpdates.OwnOne(target, new CompoundLiteralSite(node));
    }

    internal static Expression Unnarrowed(Expression target)
    {
        return (Expression)CompoundUpdates.Unnarrowed(target, CompoundUpdateFacts.Instance);
    }
}