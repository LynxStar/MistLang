using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Statements;

namespace Mist.ProgramAnalysis.Flow;

internal sealed record MovingPatternSite(Pattern Pattern, LocalVariable Binding, Expression Scrutinee, object Test, object Scope)
{
    public object HolderScope { get; init; } = Scope;

    public bool SwitchCustody { get; init; }

    public bool ResumesOnFailure { get; init; }
}

internal sealed class PatternBindings(Func<SwitchArm, bool> guardCanFail, Func<IMistType, bool> ownedValue, Func<Expression, SwitchArm?> bindingHome)
{
    public IEnumerable<MovingPatternSite> Sites(object scope)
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

    public IEnumerable<MovingPatternSite> OfRoot(Expression root)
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

    private IEnumerable<MovingPatternSite> OfLoop(ForStatement loop)
    {
        var condition = loop.Condition is { } test ? Within(test, loop) : [];
        return loop.Iterator is { } step ? condition.Concat(Within(step, step)) : condition;
    }

    private IEnumerable<MovingPatternSite> OfArm(
        SwitchArm arm, Expression scrutinee, object holderScope, bool implicitOwners, bool switchCustody, bool hasLaterTest)
    {
        var moving = Moving(arm.Pattern);
        var namedTemporary = arm.Pattern is CatchAllPattern { Binding: not null } && Temporary(scrutinee) ? arm.Pattern : null;
        var pattern = moving ?? namedTemporary
            ?? (implicitOwners || switchCustody ? Binding(arm.Pattern, includeCatchAll: switchCustody) : null)
            ?? UntrackedOwner(arm.Pattern, scrutinee);
        if(pattern is { Binding: { } binding })
        {
            yield return new MovingPatternSite(pattern, binding, scrutinee, arm, arm)
            {
                HolderScope = holderScope,
                SwitchCustody = switchCustody,
                ResumesOnFailure = hasLaterTest && moving is null && arm.Guard is not null,
            };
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

    private Pattern? UntrackedOwner(Pattern pattern, Expression scrutinee)
    {
        return Binding(pattern, includeCatchAll: true) is { Binding: { } binding } bound
            && !LocalLifetimes.IsTracked(binding.Type) && ownedValue(binding.Type) && SelectsTemporary(scrutinee)
            ? bound : null;
    }

    private IEnumerable<MovingPatternSite> Within(object node, object scope)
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
            var (lastTest, resumes) = GuardedTemporaryCustody(choice);
            var switchCustody = resumes || HoldsSelectedScrutinee(choice);
            var implicitOwners = switchCustody || (Temporary(choice.Scrutinee) && !choice.Arms.Any(arm => Moving(arm.Pattern) is not null));
            foreach(var site in choice.Arms.SelectMany((arm, index) => OfArm(
                arm, choice.Scrutinee, scope, implicitOwners, switchCustody || index == lastTest, resumes && index < lastTest)))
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

    internal bool HoldsScrutinee(SwitchExpression choice)
    {
        return Temporary(choice.Scrutinee) || HoldsSelectedScrutinee(choice) || GuardedTemporaryCustody(choice).LastTest >= 0;
    }

    internal bool ResumesTemporary(SwitchExpression choice)
    {
        return GuardedTemporaryCustody(choice).Resumes;
    }

    internal bool HoldsSelectedScrutinee(SwitchExpression choice)
    {
        return Operands.Unwrapped(choice.Scrutinee) is SwitchExpression or CoalesceExpression
            && LocalLifetimes.IsTracked(choice.Scrutinee.Type)
            && SelectsTemporary(choice.Scrutinee);
    }

    private (int LastTest, bool Resumes) GuardedTemporaryCustody(SwitchExpression choice)
    {
        if(!LocalLifetimes.IsTracked(choice.Scrutinee.Type))
        {
            return (-1, false);
        }

        var lastTest = -1;
        var finalGuardOwns = false;
        for(var index = choice.Arms.Count - 1; index >= 0; index--)
        {
            var arm = choice.Arms[index];
            if(lastTest < 0 && arm.Pattern is not CatchAllPattern { Binding: null })
            {
                lastTest = index;
            }

            if(arm.Guard is not null && Moving(arm.Pattern) is null
                && Binding(arm.Pattern, includeCatchAll: true)?.Binding is { } binding
                && (ownedValue(binding.Type) || LocalLifetimes.IsTracked(binding.Type))
                && guardCanFail(arm))
            {
                if(index < lastTest)
                {
                    return SelectsTemporary(choice.Scrutinee) ? (lastTest, true) : (-1, false);
                }

                finalGuardOwns = LocalLifetimes.IsTracked(binding.Type);
            }
        }

        return finalGuardOwns && SelectsTemporary(choice.Scrutinee) ? (lastTest, false) : (-1, false);
    }

    private bool SelectsTemporary(Expression scrutinee)
    {
        return Operands.Selected(scrutinee).All(leaf => EndedValues.IsTemporary(leaf) || !ownedValue(leaf.Type)
            || (bindingHome(leaf) is { } home && BodyWalker.DescendantsAndSelf(scrutinee).Any(node => ReferenceEquals(node, home))));
    }

    internal static bool HasOwner(Pattern pattern, Expression scrutinee)
    {
        return Owning(pattern, scrutinee)?.Binding is { } binding && LocalLifetimes.IsTracked(binding.Type);
    }

    private static Pattern? Owning(Pattern pattern, Expression scrutinee)
    {
        return Moving(pattern) ?? (Temporary(scrutinee) ? Binding(pattern) : null);
    }

    private static Pattern? Binding(Pattern pattern, bool includeCatchAll = false)
    {
        return pattern switch
        {
            TypeTestPattern { Binding: not null } => pattern,
            CatchAllPattern { Binding: not null } when includeCatchAll => pattern,
            NegatedPattern negated => Binding(negated.Operand, includeCatchAll),
            ConjunctionPattern conjunction => conjunction.Operands.Select(operand => Binding(operand, includeCatchAll)).FirstOrDefault(found => found is not null),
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