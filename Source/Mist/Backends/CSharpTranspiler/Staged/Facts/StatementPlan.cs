using Mist.ProgramAnalysis.Content;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Statements;

namespace Mist.Backends.CSharpTranspiler.Staged.Facts;

internal sealed class RoundPlan(StepContent step)
{
    public Statement? Initializer => step.Round.FirstOrDefault(action => action.Phase == RoundPhase.Initialize)?.Site as Statement;
    public Expression? Collection => step.Round.FirstOrDefault(action => action.Phase == RoundPhase.Collect)?.Site as Expression;
    public bool UsesMembers => step.Round.Any(action => action.Member is not null);

    public void Follow(Action<Expression> test, Action<Block> body, Action<Expression> iterate,
        Action? move = null, Action<LocalVariable>? current = null)
    {
        foreach(var action in step.Round)
        {
            switch(action.Phase)
            {
                case RoundPhase.Test:
                    test((Expression)action.Site);
                    break;
                case RoundPhase.Move:
                    move!();
                    break;
                case RoundPhase.Current:
                    current!((LocalVariable)action.Site);
                    break;
                case RoundPhase.Body:
                    body((Block)action.Site);
                    break;
                case RoundPhase.Iterate:
                    iterate((Expression)action.Site);
                    break;
            }
        }
    }
}

internal sealed partial class BodyContent
{
    public RoundPlan Round(Statement loop)
    {
        return new(content.Of(loop));
    }

    public (Expression Test, Block Positive, Statement? Negative) Branch(IfStatement statement)
    {
        var edges = content.Of(statement).Branch!;
        return (edges.Test, edges.Positive, edges.Negative);
    }

    public bool Leaves(Statement statement)
    {
        return content.ExitOf(statement) is not null;
    }
}