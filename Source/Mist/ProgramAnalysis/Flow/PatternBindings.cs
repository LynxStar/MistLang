using Mist.ProgramAnalysis.Content;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;

namespace Mist.ProgramAnalysis.Flow;

internal sealed record MovingPatternSite(Pattern Pattern, LocalVariable Binding, Expression Scrutinee, object Test, object Scope)
{
    public HandoffSource Source => new(Scrutinee);

    public bool HoldsWhole(FlowGraphs graphs)
    {
        return (SwitchCustody && Source.IsSelection) || (Test is SwitchArm && PatternBindings.HoldsPropagated(graphs, Scrutinee));
    }

    public object HolderScope { get; init; } = Scope;

    public bool SwitchCustody { get; init; }

    public bool ResumesOnFailure { get; init; }

    public bool ReleasesCallResult { get; init; }
}

internal sealed class PatternBindings(FlowGraphs flowGraphs, Func<SwitchArm, bool> guardCanFail, Func<IMistType, bool> ownedValue, Func<Expression, SwitchArm?> bindingHome)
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

    public static bool Matches(IsPatternExpression test, MovingPatternSite site, bool holds)
    {
        return Binds(test, site, holds);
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
        ArmTransfer transfer, object holderScope, bool directTemporary, bool switchCustody, bool hasLaterTest)
    {
        var arm = transfer.Arm;
        var scrutinee = transfer.Choice!.Scrutinee;
        var moving = Moving(arm.Pattern);
        var relevant = ReleasingCallBinding(flowGraphs, arm.Pattern, scrutinee);
        var pattern = moving ?? relevant ?? (directTemporary || switchCustody ? Binding(arm.Pattern, namesWhole: true) : null)
            ?? UntrackedOwner(arm.Pattern, scrutinee);
        if(pattern is { Binding: { } binding })
        {
            yield return new MovingPatternSite(pattern, binding, scrutinee, arm, arm)
            {
                HolderScope = holderScope,
                SwitchCustody = switchCustody,
                ResumesOnFailure = hasLaterTest && transfer.MayResume(moving is not null),
                ReleasesCallResult = ReferenceEquals(pattern, relevant),
            };
        }

        if(arm.Guard is { } guard)
        {
            foreach(var site in Within(guard, arm, inGuard: true))
            {
                yield return site;
            }
        }

        foreach(var site in Within(transfer.Result.Value, arm))
        {
            yield return site;
        }
    }

    private Pattern? UntrackedOwner(Pattern pattern, Expression scrutinee)
    {
        return Binding(pattern, namesWhole: true) is { Binding: { } binding } bound
            && !LocalLifetimes.IsTracked(flowGraphs, binding.Type) && ownedValue(binding.Type) && SelectsTemporary(scrutinee)
            ? bound : null;
    }

    private IEnumerable<MovingPatternSite> Within(object node, object scope, bool inGuard = false)
    {
        if(node is Statement or Pattern or SwitchArm or LambdaExpression or AsyncBlockExpression or AsyncExpression { IsLift: true })
        {
            yield break;
        }

        var children = node is ReplaceExpression replace ? [replace.Value, replace.Slot] : BodyWalker.ChildrenOf(node);
        foreach(var child in children)
        {
            foreach(var site in Within(child, scope, inGuard))
            {
                yield return site;
            }
        }

        if(node is SwitchExpression choice)
        {
            var (lastTest, resumes) = GuardedTemporaryCustody(choice);
            var switchCustody = resumes || HoldsSelectedScrutinee(choice);
            var directTemporary = Temporary(flowGraphs, choice.Scrutinee);
            foreach(var site in choice.Arms.SelectMany((arm, index) => OfArm(
                new ArmTransfer(arm, choice), scope, directTemporary, switchCustody || index == lastTest, resumes && index < lastTest)))
            {
                yield return site;
            }
        }

        if(node is IsPatternExpression test)
        {
            var relevant = inGuard || scope is IfStatement or WhileStatement or ForStatement
                ? ReleasingCallBinding(flowGraphs, test.Pattern, test.Scrutinee) : null;
            var pattern = Owning(flowGraphs, test, scope) ?? relevant;
            if(pattern is { Binding: { } binding })
            {
                yield return new MovingPatternSite(pattern, binding, test.Scrutinee, test, scope)
                {
                    ReleasesCallResult = ReferenceEquals(pattern, relevant),
                };
            }
        }
    }

    internal static Pattern? ReleasingCallBinding(FlowGraphs flowGraphs, Pattern pattern, Expression scrutinee)
    {
        return Operands.Unwrapped(scrutinee) is InvocationExpression call && call.Signature?.Modifiers.IsRef != true
            && NamesCallResult(pattern) is { Binding: { IsRef: false } binding } named
            && (LocalLifetimes.IsRelevant(flowGraphs, binding.Type) || (TaskResult.IsTask(binding.Type) && !TaskResult.IsValueTask(binding.Type))) ? named : null;
    }

    private static Pattern? NamesCallResult(Pattern pattern)
    {
        return pattern switch
        {
            TypeTestPattern or CatchAllPattern or PropertyPattern when pattern.Binding is not null => pattern,
            NegatedPattern negated => NamesCallResult(negated.Operand),
            ConjunctionPattern conjunction => conjunction.Operands.Select(NamesCallResult).FirstOrDefault(found => found is not null),
            _ => null,
        };
    }

    internal static bool TestsSwitchResult(SwitchArm arm)
    {
        return new ArmTransfer(arm, null).ReadsScrutinee;
    }

    internal static bool TestsSwitchResultAfter(SwitchExpression choice, SwitchArm arm)
    {
        return choice.Arms.SkipWhile(candidate => !ReferenceEquals(candidate, arm)).Skip(1).Any(TestsSwitchResult);
    }

    internal static bool IndependentFallback(SwitchExpression choice, SwitchArm arm)
    {
        return !TestsSwitchResult(arm) && !TestsSwitchResultAfter(choice, arm);
    }

    internal static bool Temporary(FlowGraphs flowGraphs, Expression scrutinee)
    {
        return LocalLifetimes.IsTracked(flowGraphs, scrutinee.Type)
            && EndedValues.IsTemporary(Operands.Unwrapped(scrutinee));
    }

    internal static bool HoldsPropagated(FlowGraphs flowGraphs, Expression scrutinee)
    {
        return Operands.Unwrapped(scrutinee) is ResultPropagationExpression && Temporary(flowGraphs, scrutinee);
    }

    internal bool HoldsScrutinee(SwitchExpression choice)
    {
        return Temporary(flowGraphs, choice.Scrutinee) || HoldsSelectedScrutinee(choice) || GuardedTemporaryCustody(choice).LastTest >= 0;
    }

    internal bool ResumesTemporary(SwitchExpression choice)
    {
        return GuardedTemporaryCustody(choice).Resumes;
    }

    internal bool HoldsSelectedScrutinee(SwitchExpression choice)
    {
        return IsTrackedSelection(flowGraphs, choice.Scrutinee) && SelectsTemporary(choice.Scrutinee);
    }

    private static bool IsTrackedSelection(FlowGraphs flowGraphs, Expression scrutinee)
    {
        return Operands.Unwrapped(scrutinee) is SwitchExpression or CoalesceExpression && LocalLifetimes.IsTracked(flowGraphs, scrutinee.Type);
    }

    /// <summary>
    /// A selection that mixes temporaries with places has no single owner, so the switch holds each temporary
    /// leaf itself and the place leaves stay with their owners. A moving arm takes the whole selection instead.
    /// </summary>
    internal IReadOnlyList<Expression> HeldLeaves(SwitchExpression choice)
    {
        return !IsTrackedSelection(flowGraphs, choice.Scrutinee) || SelectsTemporary(choice.Scrutinee)
            || choice.Arms.Any(arm => Moving(arm.Pattern) is not null || YieldsBinding(arm, ownedValue))
                ? [] : [.. TemporaryLeaves(flowGraphs, choice.Scrutinee)];
    }

    /// <summary>
    /// The temporaries of a mixed selection that outlive the switch over it, because an arm yields its binding.
    /// Only a reader that lends the switch's result can hold them; one that moves it takes the value itself.
    /// </summary>
    internal static IReadOnlyList<Expression> YieldedLeaves(FlowGraphs flowGraphs, SwitchExpression choice)
    {
        return !IsTrackedSelection(flowGraphs, choice.Scrutinee) || HoldsOwnedSelection(flowGraphs, choice.Scrutinee)
            || choice.Arms.Any(arm => Moving(arm.Pattern) is not null) || !choice.Arms.Any(arm => YieldsOwnedBinding(flowGraphs.Clones, arm))
                ? [] : [.. TemporaryLeaves(flowGraphs, choice.Scrutinee)];
    }

    internal static IEnumerable<Expression> YieldedBy(FlowGraphs flowGraphs, Expression selection)
    {
        return Operands.Unwrapped(selection) switch
        {
            SwitchExpression choice => YieldedLeaves(flowGraphs, choice).Concat(choice.Arms.SelectMany(arm => YieldedBy(flowGraphs, arm.Result))),
            CoalesceExpression coalesce => YieldedBy(flowGraphs, coalesce.Left).Concat(YieldedBy(flowGraphs, coalesce.Right)),
            _ => [],
        };
    }

    private static IEnumerable<Expression> TemporaryLeaves(FlowGraphs flowGraphs, Expression selection)
    {
        return YieldedBy(flowGraphs, selection).Concat(Operands.Selected(selection).Where(leaf => EndedValues.IsTemporary(leaf) && LocalLifetimes.IsTracked(flowGraphs, leaf.Type)));
    }

    internal static bool YieldsOwnedBinding(CloneDerivation clones, SwitchArm arm)
    {
        return YieldsBinding(arm, type => OwnedTypes.IsOwnedValue(type, clones));
    }

    private static bool YieldsBinding(SwitchArm arm, Func<IMistType, bool> ownedValue)
    {
        var type = arm.Result.Type;
        var views = RefStructs.Is(type) || TaskResult.Awaits(type);
        if(!views && !ownedValue(type))
        {
            return false;
        }

        var bound = BodyWalker.DescendantsAndSelf(arm.Pattern).OfType<Pattern>().Select(pattern => pattern.Binding).OfType<LocalVariable>()
            .ToHashSet(ReferenceEqualityComparer.Instance);
        return Operands.Selected(arm.Result).Any(leaf => (views || !EndedValues.IsTemporary(leaf))
            && BodyWalker.DescendantsAndSelf(leaf).OfType<LocalReferenceExpression>().Any(read => bound.Contains(read.Local)));
    }

    internal static bool BindsScrutinee(FlowGraphs flowGraphs, SwitchArm arm)
    {
        return Binding(arm.Pattern, namesWhole: true)?.Binding is { } binding && LocalLifetimes.IsTracked(flowGraphs, binding.Type);
    }

    private (int LastTest, bool Resumes) GuardedTemporaryCustody(SwitchExpression choice)
    {
        if(!LocalLifetimes.IsTracked(flowGraphs, choice.Scrutinee.Type))
        {
            return (-1, false);
        }

        var lastTest = -1;
        var finalGuardOwns = false;
        for(var index = choice.Arms.Count - 1; index >= 0; index--)
        {
            var arm = choice.Arms[index];
            if(lastTest < 0 && TestsSwitchResult(arm))
            {
                lastTest = index;
            }

            if(new ArmTransfer(arm, choice).MayResume(Moving(arm.Pattern) is not null)
                && Binding(arm.Pattern, namesWhole: true)?.Binding is { } binding
                && (ownedValue(binding.Type) || LocalLifetimes.IsTracked(flowGraphs, binding.Type))
                && guardCanFail(arm))
            {
                if(index < lastTest)
                {
                    return SelectsTemporary(choice.Scrutinee) ? (lastTest, true) : (-1, false);
                }

                finalGuardOwns = LocalLifetimes.IsTracked(flowGraphs, binding.Type);
            }
        }

        return finalGuardOwns && SelectsTemporary(choice.Scrutinee) ? (lastTest, false) : (-1, false);
    }

    private bool SelectsTemporary(Expression scrutinee)
    {
        return SelectsTemporary(scrutinee, ownedValue,
            leaf => bindingHome(leaf) is { } home && BodyWalker.DescendantsAndSelf(scrutinee).Any(node => ReferenceEquals(node, home)));
    }

    private static bool SelectsTemporary(Expression scrutinee, Func<IMistType, bool> ownedValue, Func<Expression, bool> ownedWithin)
    {
        return Operands.Selected(scrutinee).All(leaf => EndedValues.IsTemporary(leaf) || !ownedValue(leaf.Type) || ownedWithin(leaf));
    }

    internal static bool PatternTemporary(FlowGraphs flowGraphs, Expression scrutinee, object? scope)
    {
        return Temporary(flowGraphs, scrutinee) || (scope is IfStatement or WhileStatement or ForStatement or SwitchArm && HoldsOwnedSelection(flowGraphs, scrutinee));
    }

    internal static bool HasOwner(FlowGraphs flowGraphs, IsPatternExpression test, object? scope)
    {
        return Owning(flowGraphs, test, scope)?.Binding is { } binding && LocalLifetimes.IsTracked(flowGraphs, binding.Type);
    }

    internal static bool OwnedByArmWithin(FlowGraphs flowGraphs, Expression selection, LocalVariable binding)
    {
        return BodyWalker.DescendantsAndSelf(selection).OfType<SwitchExpression>().Any(choice => choice.Arms.Any(arm =>
            ReferenceEquals((Moving(arm.Pattern) ?? (Temporary(flowGraphs, choice.Scrutinee) || HoldsOwnedSelection(flowGraphs, choice.Scrutinee)
                ? Binding(arm.Pattern, namesWhole: true) : null))?.Binding, binding) || OwnedByGuard(flowGraphs, arm, binding)));
    }

    private static bool OwnedByGuard(FlowGraphs flowGraphs, SwitchArm arm, LocalVariable binding)
    {
        return arm.Guard is { } guard && BodyWalker.DescendantsAndSelf(guard).OfType<IsPatternExpression>()
            .Any(test => ReferenceEquals(Owning(flowGraphs, test, arm)?.Binding, binding));
    }

    /// <summary>
    /// The names the arms of <paramref name="selection"/> own a scrutinee by, read where <paramref name="leaf"/> yields such a
    /// name, a field reached through it, or an inner arm's lease of either. What takes the leaf holds the name's value,
    /// never the field on its own.
    /// </summary>
    internal static IEnumerable<LocalReferenceExpression> YieldedOwners(FlowGraphs flowGraphs, Expression selection, Expression leaf)
    {
        return OwnedTypes.IsOwnedValue(leaf.Type, flowGraphs.Clones) ? Reached(flowGraphs, selection, leaf) : [];
    }

    private static IEnumerable<LocalReferenceExpression> Reached(FlowGraphs flowGraphs, Expression selection, Expression path)
    {
        if(SourcePlace.FieldRoot(path, allowConditional: true) is not LocalReferenceExpression { Local: var local } name)
        {
            return [];
        }

        if(OwnedByArmWithin(flowGraphs, selection, local))
        {
            return LocalLifetimes.IsTracked(flowGraphs, local.Type) ? [name] : [];
        }

        return BodyWalker.DescendantsAndSelf(selection).OfType<SwitchExpression>()
            .Where(choice => choice.Arms.Any(arm => ReferenceEquals(Binding(arm.Pattern, namesWhole: true)?.Binding, local)))
            .SelectMany(choice => Operands.Selected(choice.Scrutinee)).SelectMany(lender => Reached(flowGraphs, selection, lender));
    }

    internal static IEnumerable<Expression> LentTemporaries(FlowGraphs flowGraphs, Expression selection)
    {
        return Operands.Selected(selection).SelectMany(leaf => LentTemporaries(flowGraphs, selection, leaf)).Distinct();
    }

    private static IEnumerable<Expression> LentTemporaries(FlowGraphs flowGraphs, Expression selection, Expression leaf)
    {
        var name = OwnedTypes.IsOwnedValue(leaf.Type, flowGraphs.Clones) ? SourcePlace.FieldRoot(leaf, allowConditional: true) : leaf;
        return name is not LocalReferenceExpression { Local: var local } || OwnedByArmWithin(flowGraphs, selection, local) ? []
            : BodyWalker.DescendantsAndSelf(selection).OfType<SwitchExpression>()
                .Where(choice => choice.Arms.Any(arm => ReferenceEquals(Binding(arm.Pattern, namesWhole: true)?.Binding, local)))
                .SelectMany(choice => Operands.Selected(choice.Scrutinee))
                .SelectMany(lender => Temporary(flowGraphs, lender) ? [lender] : LentTemporaries(flowGraphs, selection, lender));
    }

    /// <summary>
    /// <see cref="HoldsSelectedScrutinee"/> as a reader with no lifetime owners can ask it: a leaf that is an
    /// inner arm's binding counts only when that arm owns it by this same rule.
    /// </summary>
    private static bool HoldsOwnedSelection(FlowGraphs flowGraphs, Expression scrutinee)
    {
        return IsTrackedSelection(flowGraphs, scrutinee) && SelectsTemporary(scrutinee, type => OwnedTypes.IsOwnedValue(type, flowGraphs.Clones),
            leaf => leaf is LocalReferenceExpression { Local: var local } && OwnedByArmWithin(flowGraphs, scrutinee, local));
    }

    private static Pattern? Owning(FlowGraphs flowGraphs, IsPatternExpression test, object? scope)
    {
        return Moving(test.Pattern) ?? (PatternTemporary(flowGraphs, test.Scrutinee, scope)
            ? Binding(test.Pattern, namesWhole: scope is IfStatement or SwitchArm) ?? NamedInBody(test, scope) : null);
    }

    /// <summary>
    /// A loop ends what its condition still holds as the body begins, so a temporary the body names through any
    /// pattern belongs to that name. One the body cannot name keeps that earlier end.
    /// </summary>
    private static Pattern? NamedInBody(IsPatternExpression test, object? scope)
    {
        var (condition, body) = scope switch
        {
            WhileStatement loop => (loop.Condition, loop.Body),
            ForStatement loop => (loop.Condition, loop.Body),
            _ => (null, null),
        };

        return condition is not null && Binding(test.Pattern, namesWhole: true) is { Binding: { } binding } named
            && (HoldsAfter(condition, test, named, holds: true)
                || BodyWalker.DescendantsAndSelf(body!).Any(node => node is LocalReferenceExpression { Local: var read } && ReferenceEquals(read, binding)))
            ? named : null;
    }

    private static bool HoldsAfter(Expression condition, IsPatternExpression test, Pattern named, bool holds)
    {
        return condition switch
        {
            IsPatternExpression => ReferenceEquals(condition, test) && holds != Inverted(test.Pattern, named),
            BinaryExpression { OperatorKind: BinaryOperatorKind.LogicalAnd or BinaryOperatorKind.LogicalOr } both
                => holds == (both.OperatorKind is BinaryOperatorKind.LogicalAnd)
                    && (HoldsAfter(both.Left, test, named, holds) || HoldsAfter(both.Right, test, named, holds)),
            UnaryExpression { OperatorKind: UnaryOperatorKind.LogicalNot } negation => HoldsAfter(negation.Operand, test, named, !holds),
            _ => false,
        };
    }

    private static Pattern? Binding(Pattern pattern, bool namesWhole = false)
    {
        return pattern switch
        {
            TypeTestPattern { Binding: not null } => pattern,
            CatchAllPattern { Binding: not null } or PropertyPattern { Binding: not null } when namesWhole => pattern,
            NegatedPattern negated => Binding(negated.Operand, namesWhole),
            ConjunctionPattern conjunction => conjunction.Operands.Select(operand => Binding(operand, namesWhole)).FirstOrDefault(found => found is not null),
            _ => null,
        };
    }

    private static Pattern? Moving(Pattern pattern)
    {
        return pattern switch
        {
            TypeTestPattern { MovesScrutinee: true } or TuplePattern { MovesScrutinee: true } => pattern,
            // A mixed Result switch tests its payload arm through Value, whose moving match moves the Result.
            PropertyPattern { Subpatterns: [{ MemberName: "Value", Member: PropertyResult { Property.IsProjectedStorage: true }, Pattern: var payload }] } property
                when ResultTypes.Of(property.NarrowedType) is not null => Moving(payload),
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