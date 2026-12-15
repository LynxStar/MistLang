using Mist.Generated;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;

namespace Mist.ProgramModel.Construction.Binding;

internal static class RefRebindBinder
{
    public static RefRebindStatement Bind(RefRebindStatementNode node, BindingContext ctx, BuilderContext context)
    {
        var target = IdentifierBinder.BindName(node.Name, node.Name.Identifier.Lexeme, ctx, context);
        using var noTarget = ctx.PushTargetType(null);
        var source = ExpressionBinder.BindExpression(node.Source, ctx, context);
        var rebound = new RefRebindStatement(node, Storage(target), Storage(source));
        if(rebound.Local is { } local)
        {
            BodyScope.Rebind(ctx.Scope, local, ArgumentBinder.StorageRoot(rebound.Source).Root);
        }

        return rebound;
    }

    private static Expression Storage(Expression expression)
    {
        return expression is LocalReferenceExpression { IsNarrowed: true } local
            ? new LocalReferenceExpression(local.Node, local.Local)
            : expression;
    }
}