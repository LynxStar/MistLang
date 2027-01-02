using Mist.Generated;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;

namespace Mist.ProgramModel.Construction.Binding;

internal interface IBoundStatement
{
}

internal interface IConditionSteps
{
    IMistType BooleanType();
    IFailureValue ConvertDeclared(IFailureValue value, IMistType target, IClosingScope scope);
}

internal interface IBodySteps
{
    IClosingScope CurrentScope();
    void EnterScope(IClosingScope scope);
    IClosingScope NestedScope(IClosingScope parent);
    IFailureValue BindValue(ExpressionNode node);
    IBoundStatement BindBlock(BlockNode node, IClosingScope scope);
}

internal interface IGuardSteps : IBodySteps, IConditionSteps
{
    int LocalCount(IClosingScope scope);
    void Learn(IClosingScope scope, IFailureValue condition, bool holds);
    IBoundStatement CompleteIf(GuardedBlock guarded, IBoundStatement? elseBranch);
    IBoundStatement CompleteWhile(GuardedBlock guarded);
}

internal readonly struct GuardedBlock
{
    public IFailureValue Condition { get; }
    public IBoundStatement Body { get; }
    public bool ConditionBinds { get; }

    public GuardedBlock(IFailureValue condition, IBoundStatement body, bool conditionBinds)
    {
        Condition = condition;
        Body = body;
        ConditionBinds = conditionBinds;
    }
}

internal static class BranchBinding
{
    public static IBoundStatement BindIf(IfStatementNode node, IGuardSteps steps)
    {
        var guarded = Guarded(node.Condition, node.ThenBranch, steps);
        if(node.ElseBranch is ElseIfElseClauseNode nested)
        {
            return steps.CompleteIf(guarded, BindIf(nested.ElseIf, steps));
        }

        if(node.ElseBranch is ElseBlockElseClauseNode written)
        {
            var scope = steps.NestedScope(steps.CurrentScope());
            steps.Learn(scope, guarded.Condition, holds: false);
            return steps.CompleteIf(guarded, steps.BindBlock(written.ElseBlock, scope));
        }

        return steps.CompleteIf(guarded, null);
    }

    public static IBoundStatement BindWhile(WhileStatementNode node, IGuardSteps steps)
    {
        return steps.CompleteWhile(Guarded(node.Condition, node.Body, steps));
    }

    public static IFailureValue AsCondition(IFailureValue condition, IClosingScope scope, IConditionSteps steps)
    {
        return steps.ConvertDeclared(condition, steps.BooleanType(), scope);
    }

    // The guarded scope is opened before its condition is bound, so that a pattern's binding reaches the rest of the
    // condition and the guarded block, and neither the else branch nor the statements that follow.
    private static GuardedBlock Guarded(ExpressionNode condition, BlockNode body, IGuardSteps steps)
    {
        var enclosing = steps.CurrentScope();
        var scope = steps.NestedScope(enclosing);
        steps.EnterScope(scope);
        var value = steps.BindValue(condition);
        steps.EnterScope(enclosing);

        var converted = AsCondition(value, scope, steps);
        var conditionBinds = steps.LocalCount(scope) > 0;
        steps.Learn(scope, converted, holds: true);
        return new GuardedBlock(converted, steps.BindBlock(body, scope), conditionBinds);
    }
}