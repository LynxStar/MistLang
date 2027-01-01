using Mist.ProgramAnalysis.Content;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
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
            var transfer = new ArmTransfer(arm, choice);
            current.Steps.Add(Run(arm) with { SelectionTarget = choice });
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
            matched = Expression(transfer.Result.Value, matched);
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

    private static bool Reachable(FlowBlock from, FlowBlock to)
    {
        var seen = new HashSet<FlowBlock>();
        var pending = new Stack<FlowBlock>();
        pending.Push(from);
        while(pending.TryPop(out var block))
        {
            if(ReferenceEquals(block, to))
            {
                return true;
            }

            if(seen.Add(block))
            {
                foreach(var successor in block.Successors)
                {
                    pending.Push(successor);
                }
            }
        }

        return false;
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
                current = IndexArguments(index, Captured(index, current));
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

    private FlowBlock IndexArguments(IndexExpression index, FlowBlock current)
    {
        foreach(var argument in index.Operands)
        {
            current = Expression(argument, current);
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

    private FlowBlock Assignment(SourceWrite write, FlowBlock current)
    {
        return WithTarget(write.Target, current, block => Assign(write, block));
    }

    private FlowBlock Assign(SourceWrite write, FlowBlock current)
    {
        if(write.Kind == WriteKind.Compound)
        {
            if(write.OldRead is { } read && !ReferenceEquals(write.Target, read))
            {
                current.Steps.Add(Evaluate(read));
            }

            current.Steps.Add(Run(write.Site));
            return Store(write, current);
        }

        if(!write.Coalescing)
        {
            if(StorageLocations.ReturnedReference(write.Target) is not null)
            {
                current.Steps.Add(Evaluate(write.Target));
            }

            return Store(write, current);
        }

        current.Steps.Add(Evaluate(write.Target));
        current.Steps.Add(Run(write.Site));
        var (present, absent) = Assumed(write.Target, Split(current), FlowStepKind.AssumePresence);
        return Join(present, Store(write, absent));
    }

    private FlowBlock Store(SourceWrite write, FlowBlock current)
    {
        current = Expression(write.Operand, current);
        current.Steps.Add(Evaluate(write.Site));
        return current;
    }

    private static (FlowBlock, FlowBlock) Assumed(Expression condition, (FlowBlock WhenTrue, FlowBlock WhenFalse) exits, FlowStepKind kind = FlowStepKind.Assume)
    {
        exits.WhenTrue.Steps.Add(new FlowStep(kind, condition));
        exits.WhenFalse.Steps.Add(new FlowStep(kind, condition, Holds: false));
        return exits;
    }
}