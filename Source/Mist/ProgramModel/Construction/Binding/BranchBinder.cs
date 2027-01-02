using Mist.Generated;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;

namespace Mist.ProgramModel.Construction.Binding;

internal static class BranchBinder
{
    public static Statement BindIf(IfStatementNode node, BindingContext ctx, BuilderContext context)
    {
        return (Statement)BranchBinding.BindIf(node, new GuardSteps(ctx, context));
    }

    public static Statement BindWhile(WhileStatementNode node, BindingContext ctx, BuilderContext context)
    {
        return (Statement)BranchBinding.BindWhile(node, new GuardSteps(ctx, context));
    }

    public static Expression AsCondition(Expression condition, Scope scope, BuilderContext context)
    {
        return (Expression)BranchBinding.AsCondition(condition, scope, new ConditionSteps(context));
    }

    private sealed class GuardSteps(BindingContext ctx, BuilderContext context) : BodySteps(ctx, context), IGuardSteps
    {
        public int LocalCount(IClosingScope scope)
        {
            return ((BodyScope)scope).Locals.Count;
        }

        public void Learn(IClosingScope scope, IFailureValue condition, bool holds)
        {
            OperandFacts.Learn(Ctx, (BodyScope)scope, (Expression)condition, holds);
        }

        public IBoundStatement CompleteIf(GuardedBlock guarded, IBoundStatement? elseBranch)
        {
            return new IfStatement((Expression)guarded.Condition, (Block)guarded.Body, (Statement?)elseBranch, guarded.ConditionBinds);
        }

        public IBoundStatement CompleteWhile(GuardedBlock guarded)
        {
            return new WhileStatement((Expression)guarded.Condition, (Block)guarded.Body, guarded.ConditionBinds);
        }
    }
}