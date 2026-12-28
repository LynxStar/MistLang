using Mist.ProgramAnalysis.Content;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;

namespace Mist.ProgramAnalysis.Flow;

/// <summary>
/// Evaluate follows its operands or marks a reached statement; an assignment target is evaluated only for a
/// coalescing read or a write through a returned reference. IsStorageReceiver navigates storage without requiring
/// sibling fields assigned. Declare carries a LocalDeclarationStatement and assigns <see cref="Variable"/> only with
/// an initializer; Introduce carries a construct that supplies its variable's value; Bind carries a pattern on its
/// matched path, its evaluated input in <see cref="BindingSource"/> and any tuple projections in
/// <see cref="BindingElements"/>. Match carries a switch arm after the complete pattern matches and before the guard.
/// Select precedes its result. Leave carries the ending block or for-initializer scope on every exit path, so leases
/// and drop obligations can end there. Assume carries a condition and AssumePresence carries an optional operand at
/// each outgoing path's head; <see cref="Holds"/> gives the condition's truth or the operand's presence, and on the
/// Evaluate that follows a logical operator or a pattern test the answer it gave on that path.
/// Run carries a node whose operation runs before steps that follow it: a construction between its arguments and
/// its initializer entries, a pattern test or a switch arm after the scrutinee, a list pattern before its elements, a
/// property subpattern, a tuple element (as its <see cref="TupleElement"/>) or a list element that tests or binds
/// before the pattern it holds, a pattern written owned before its Bind, a compound assignment before its value, a
/// coalescing assignment before its paths split, a with block before its binding, a foreach before its first round.
/// End carries a scope that has no block, on every path that leaves it and innermost first among that exit's Leave
/// steps: an expression statement, a ref rebind, a for step expression or an expression root; a condition or a guard,
/// at the head of each exit; an if, while or for, at its false exit and after each branch or round; a foreach, at its
/// exit; a switch arm, after its result and where it is passed over. Holds is false at an if's false exit and where an
/// arm is passed over. EndSelection carries the switch itself as control leaves its arms, before the result is used.
/// </summary>
internal readonly record struct FlowStep(
    FlowStepKind Kind, object Node, LocalVariable? Variable = null, bool Holds = true, bool IsStorageReceiver = false,
    SwitchExpression? SelectionTarget = null, bool RejectedGuard = false, Expression? BindingSource = null, IReadOnlyList<int>? BindingElements = null)
{
    public IEnumerable<ValueHandoff> Transfers(BodyHandoffs body)
    {
        return body.Entering(this);
    }

    public bool RunsConstructor(FlowContent body)
    {
        return Kind is FlowStepKind.Run or FlowStepKind.Evaluate && Content(body).Runs.Any(run => run.Kind == RunKind.Construct);
    }

    public StepContent Content(FlowContent body)
    {
        return body.At(this);
    }
}

internal enum FlowStepKind
{
    Evaluate,
    Declare,
    Introduce,
    Bind,
    Match,
    Select,
    Leave,
    Assume,
    AssumePresence,
    Run,
    End,
    EndSelection,
}