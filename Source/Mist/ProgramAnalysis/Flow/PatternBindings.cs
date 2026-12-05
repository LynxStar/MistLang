using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Statements;

namespace Mist.ProgramAnalysis.Flow;

internal sealed record MovingPatternSite(Pattern Pattern, LocalVariable Binding, Expression Scrutinee, object Test, object Scope)
{
    public object HolderScope { get; init; } = Scope;
}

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
            LambdaExpression { Body: null, Result: { } result } => Within(result, result),
            _ => [],
        };
    }

    public static IEnumerable<MovingPatternSite> OfRoot(Expression root)
    {
        return Within(root, root);
    }

    public static bool BindsWhenFalse(Expression condition, MovingPatternSite site)
    {
        return Binds(condition, site, whenTrue: false);
    }

    private static bool Binds(Expression condition, MovingPatternSite site, bool whenTrue)
    {
        return condition switch
        {
            IsPatternExpression test when ReferenceEquals(test, site.Test) => whenTrue != Inverted(test.Pattern, site.Pattern),
            BinaryExpression { OperatorKind: BinaryOperatorKind.LogicalAnd or BinaryOperatorKind.LogicalOr } both
                => Binds(both.Left, site, whenTrue) || Binds(both.Right, site, whenTrue),
            UnaryExpression { OperatorKind: UnaryOperatorKind.LogicalNot } negation => Binds(negation.Operand, site, !whenTrue),
            _ => false,
        };
    }

    private static bool Inverted(Pattern written, Pattern matched)
    {
        return written is NegatedPattern negated && !ReferenceEquals(written, matched) && !Inverted(negated.Operand, matched);
    }

    private static IEnumerable<MovingPatternSite> OfLoop(ForStatement loop)
    {
        var condition = loop.Condition is { } test ? Within(test, loop) : [];
        return loop.Iterator is { } step ? condition.Concat(Within(step, step)) : condition;
    }

    private static IEnumerable<MovingPatternSite> OfArm(SwitchArm arm, Expression scrutinee, object holderScope, bool implicitOwners)
    {
        if((implicitOwners ? Owning(arm.Pattern, scrutinee) : Moving(arm.Pattern)) is { Binding: { } binding } pattern)
        {
            yield return new MovingPatternSite(pattern, binding, scrutinee, arm, arm) { HolderScope = holderScope };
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

        if(node is SwitchExpression choice)
        {
            foreach(var site in choice.Arms.SelectMany(arm => OfArm(arm, choice.Scrutinee, scope, !choice.Arms.Any(candidate => Moving(candidate.Pattern) is not null))))
            {
                yield return site;
            }
        }

        if(node is IsPatternExpression test && Owning(test.Pattern, test.Scrutinee) is { Binding: { } binding } pattern)
        {
            yield return new MovingPatternSite(pattern, binding, test.Scrutinee, test, scope);
        }
    }

    internal static bool Temporary(Expression scrutinee)
    {
        return LocalLifetimes.IsTracked(scrutinee.Type)
            && EndedValues.IsTemporary(Operands.Unwrapped(scrutinee));
    }

    internal static bool HasOwner(Pattern pattern, Expression scrutinee)
    {
        return Owning(pattern, scrutinee)?.Binding is { } binding && LocalLifetimes.IsTracked(binding.Type);
    }

    private static Pattern? Owning(Pattern pattern, Expression scrutinee)
    {
        return Moving(pattern) ?? (Temporary(scrutinee) ? Binding(pattern) : null);
    }

    private static Pattern? Binding(Pattern pattern)
    {
        return pattern switch
        {
            TypeTestPattern { Binding: not null } => pattern,
            NegatedPattern negated => Binding(negated.Operand),
            ConjunctionPattern conjunction => conjunction.Operands.Select(Binding).FirstOrDefault(found => found is not null),
            _ => null,
        };
    }

    private static Pattern? Moving(Pattern pattern)
    {
        return pattern switch
        {
            TypeTestPattern { MovesScrutinee: true } or TuplePattern { MovesScrutinee: true } => pattern,
            NegatedPattern negated => Moving(negated.Operand),
            ConjunctionPattern conjunction => conjunction.Operands.Select(Conjoined).FirstOrDefault(found => found is not null),
            _ => null,
        };
    }

    private static Pattern? Conjoined(Pattern operand)
    {
        return operand is NegatedPattern ? null : Moving(operand);
    }
}