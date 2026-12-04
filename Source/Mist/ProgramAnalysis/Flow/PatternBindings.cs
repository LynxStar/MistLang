using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Statements;

namespace Mist.ProgramAnalysis.Flow;

internal sealed record MovingPatternSite(Pattern Pattern, LocalVariable Binding, Expression Scrutinee, object Test, object Scope);

internal static class PatternBindings
{
    public static IEnumerable<MovingPatternSite> Sites(object scope)
    {
        return scope switch
        {
            IfStatement branch => Within(branch.Condition, branch),
            WhileStatement loop => Within(loop.Condition, loop),
            ForStatement loop => OfLoop(loop),
            ForEachStatement loop => Within(loop.Collection, loop),
            ExpressionStatement statement => Within(statement.Expression, statement),
            LocalDeclarationStatement { Initializer: { } value } statement => Within(value, statement),
            TupleDeconstructionStatement statement => Within(statement.Initializer, statement),
            ReturnStatement { Value: { } value } statement => Within(value, statement),
            WithBlockStatement statement => Within(statement.Value, statement),
            SwitchExpression choice => choice.Arms.SelectMany(arm => OfArm(arm, choice.Scrutinee)),
            _ => [],
        };
    }

    private static IEnumerable<MovingPatternSite> OfLoop(ForStatement loop)
    {
        var condition = loop.Condition is { } test ? Within(test, loop) : [];
        return loop.Iterator is { } step ? condition.Concat(Within(step, step)) : condition;
    }

    private static IEnumerable<MovingPatternSite> OfArm(SwitchArm arm, Expression scrutinee)
    {
        if(Moving(arm.Pattern) is { Binding: { } binding } pattern)
        {
            yield return new MovingPatternSite(pattern, binding, scrutinee, arm, arm);
        }

        if(arm.Guard is { } guard)
        {
            foreach(var site in Within(guard, arm))
            {
                yield return site;
            }
        }

        foreach(var site in Within(arm.Result, arm))
        {
            yield return site;
        }
    }

    private static IEnumerable<MovingPatternSite> Within(object node, object scope)
    {
        if(node is Statement or Pattern or SwitchArm or LambdaExpression or AsyncBlockExpression or AsyncExpression { IsLift: true })
        {
            yield break;
        }

        var children = node is ReplaceExpression replace ? [replace.Value, replace.Slot] : BodyWalker.ChildrenOf(node);
        foreach(var child in children)
        {
            foreach(var site in Within(child, scope))
            {
                yield return site;
            }
        }

        if(node is IsPatternExpression test && Moving(test.Pattern) is { Binding: { } binding } pattern)
        {
            yield return new MovingPatternSite(pattern, binding, test.Scrutinee, test, scope);
        }
    }

    private static Pattern? Moving(Pattern pattern)
    {
        return pattern switch
        {
            TypeTestPattern { MovesScrutinee: true } or TuplePattern { MovesScrutinee: true } => pattern,
            NegatedPattern negated => Moving(negated.Operand),
            _ => null,
        };
    }
}