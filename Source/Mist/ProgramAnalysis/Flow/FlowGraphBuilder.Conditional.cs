using Mist.ProgramModel.Model.Members;
using Mist.ProgramAnalysis.Content;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Flow;

internal sealed partial class FlowGraphBuilder
{
    private FlowBlock Selection(SwitchExpression choice, FlowBlock current)
    {
        current = Expression(choice.Scrutinee, current);
        scopes.Push(new FlowStep(FlowStepKind.EndSelection, choice));
        var exits = new List<FlowBlock>();

        foreach(var arm in choice.Arms)
        {
            current.Steps.Add(Run(arm));
            scopes.Push(End(arm));
            var (matched, unmatched) = Pattern(arm.Pattern, current, new BindingInput(choice.Scrutinee));
            matched.Steps.Add(new FlowStep(FlowStepKind.Match, arm, SelectionTarget: choice));
            unmatched.Steps.Add(End(arm) with { Holds = false, SelectionTarget = choice });

            if(arm.Guard is { } guard)
            {
                var (held, failed) = Tested(guard, matched);
                if(Reachable(matched, failed))
                {
                    _ = fallibleGuards.Add(arm);
                }

                matched = held;
                failed.Steps.Add(End(arm) with { Holds = false, SelectionTarget = choice, RejectedGuard = true });
                unmatched = Join(unmatched, failed);
            }

            matched.Steps.Add(new FlowStep(FlowStepKind.Select, arm, SelectionTarget: choice));
            matched = Expression(arm.Result, matched);
            matched.Steps.Add(scopes.Pop() with { SelectionTarget = choice });
            exits.Add(matched);
            current = unmatched;
        }

        var end = scopes.Pop();
        current.Steps.Add(end);
        var selected = Join(exits);
        selected.Steps.Add(end);
        return selected;
    }

    private static bool HasConditionalReceiver(Expression expression)
    {
        return expression switch
        {
            MemberAccessExpression { Type: ErrorType } => false,
            MemberAccessExpression member => member.IsConditional || HasConditionalReceiver(member.Receiver),
            IndexExpression index => HasConditionalReceiver(index.Receiver),
            InvocationExpression call => HasConditionalReceiver(call.Receiver),
            _ => false,
        };
    }

    // A postfix chain joins its skipped paths only after the terminal access, call or store.
    private FlowBlock Postfix(Expression expression, FlowBlock current, List<FlowBlock> skipped, bool isStorageReceiver = false, bool target = false)
    {
        if(!HasConditionalReceiver(expression))
        {
            return target ? TargetParts(expression, current) : Expression(expression, current, isStorageReceiver);
        }

        switch(expression)
        {
            case MemberAccessExpression member:
                var storage = LocalStoragePath.Of(member) is not null;
                current = Postfix(member.Receiver, current, skipped, storage);
                if(member.IsConditional)
                {
                    var (present, absent) = Assumed(member.Receiver, Split(current), FlowStepKind.AssumePresence);
                    skipped.Add(absent);
                    current = present;
                }

                current = Captured(member, current);
                break;

            case IndexExpression index:
                current = Postfix(index.Receiver, current, skipped);
                current = Expression(index.Index, Captured(index, current));
                break;

            case InvocationExpression call:
                current = CallArguments(call, Postfix(call.Receiver, current, skipped));
                break;
        }

        if(!target || expression is InvocationExpression)
        {
            current.Steps.Add(new FlowStep(FlowStepKind.Evaluate, expression, IsStorageReceiver: isStorageReceiver));
        }

        return current;
    }

    private FlowBlock CallArguments(InvocationExpression call, FlowBlock current)
    {
        current = Captured(call, current, call.Arguments);
        var index = 0;
        foreach(var argument in EmptySpread.InOrder(call.Arguments, call.EmptySpreads))
        {
            current = Argument(argument, current, call.Arguments, call.Parameters, ref index);
            foreach(var capture in call.Captures.Where(capture => ReferenceEquals(capture.Initializer, argument)))
            {
                current.Steps.Add(new FlowStep(FlowStepKind.Declare, capture.Declaration, capture));
            }
        }

        return current;
    }

    private FlowBlock Argument(Expression argument, FlowBlock current, IReadOnlyList<Expression> arguments, IReadOnlyList<Parameter>? parameters, ref int index)
    {
        var output = index < arguments.Count && ReferenceEquals(argument, arguments[index]) && ArgumentInput.At(arguments, parameters, index++).IsOutput;
        return Expression(argument, current, isStorageReceiver: output);
    }

    private FlowBlock WithTarget(Expression target, FlowBlock current, Func<FlowBlock, FlowBlock> operate)
    {
        if(!HasConditionalReceiver(target))
        {
            return operate(TargetParts(target, current));
        }

        var skipped = new List<FlowBlock>();
        var reached = Postfix(target, current, skipped, target: true);
        skipped.Add(operate(reached));
        return Join(skipped);
    }

    private FlowBlock Assignment(AssignmentExpression assignment, FlowBlock current)
    {
        return WithTarget(assignment.Target, current, block => Assign(assignment, block));
    }

    private FlowBlock Assign(AssignmentExpression assignment, FlowBlock current)
    {
        if(!assignment.IsCoalescing)
        {
            if(StorageLocations.ReturnedReference(assignment.Target) is not null)
            {
                current.Steps.Add(Evaluate(assignment.Target));
            }

            return Store(assignment, current);
        }

        current.Steps.Add(Evaluate(assignment.Target));
        current.Steps.Add(Run(assignment));
        var (present, absent) = Assumed(assignment.Target, Split(current), FlowStepKind.AssumePresence);
        return Join(present, Store(assignment, absent));
    }

    private FlowBlock CompoundAssignment(CompoundAssignmentExpression compound, FlowBlock current)
    {
        if(!ReferenceEquals(compound.Target, compound.TargetRead))
        {
            current.Steps.Add(Evaluate(compound.TargetRead));
        }

        current.Steps.Add(Run(compound));
        current = Expression(compound.Value, current);
        current.Steps.Add(Evaluate(compound));
        return current;
    }

    private FlowBlock Store(AssignmentExpression assignment, FlowBlock current)
    {
        current = Expression(assignment.Value, current);
        current.Steps.Add(Evaluate(assignment));
        return current;
    }

    private static (FlowBlock, FlowBlock) Assumed(Expression condition, (FlowBlock WhenTrue, FlowBlock WhenFalse) exits, FlowStepKind kind = FlowStepKind.Assume)
    {
        exits.WhenTrue.Steps.Add(new FlowStep(kind, condition));
        exits.WhenFalse.Steps.Add(new FlowStep(kind, condition, Holds: false));
        return exits;
    }
}