using Mist.Backends.CSharpTranspiler.Emitter.Data;
using Mist.Backends.CSharpTranspiler.Emitter.Facts;
using Mist.ProgramAnalysis.Content;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;

namespace Mist.Backends.CSharpTranspiler.Emitter.Check;

internal sealed partial class BodyPaths
{
    private void Step(LoweredStatement step, char[] cells, Flow flow)
    {
        switch(step)
        {
            case Declare declare:
                Declared(declare, cells, flow);
                break;

            case Store store:
                Stored(store, cells, flow);
                break;

            case Evaluate evaluate:
                Read(evaluate.Operation, cells);
                Failure(evaluate, evaluate.Operation, cells, flow);
                Filled(evaluate.Operation, cells);
                _ = flow[Exit.Next].Add(new string(cells));
                break;

            case DelegateConstruction chain:
                Passed(chain.Arguments, cells);
                _ = flow[Exit.Throw].Add(new string(cells));
                Filled(chain.Arguments, cells);
                _ = flow[Exit.Next].Add(new string(cells));
                break;

            case Release released:
                Ended(released, cells, flow);
                break;

            case Return returned:
                Read(returned.Value, cells);
                CheckExit(duties.ExitAt(returned.Origin), cells);
                _ = flow[Exit.Return].Add(new string(cells));
                break;

            case Break broken:
                CheckExit(duties.ExitAt(broken.Origin), cells);
                _ = flow[Exit.Break].Add(new string(cells));
                break;

            case Continue:
                _ = flow[Exit.Continue].Add(new string(cells));
                break;

            case Unreachable:
                _ = flow[Exit.Throw].Add(new string(cells));
                break;

            case Suspend wait:
                Read(wait.Work, cells);
                if(!cleanup.Contains(wait))
                {
                    CheckExit(duties.ExitAt(wait.Origin), cells);
                }

                _ = flow[Exit.Throw].Add(new string(cells));
                Filled(wait.Work, cells);
                if(wait.Result is { } result)
                {
                    cells[slots[result]] = Set;
                    Acquired(result, cells);
                }

                _ = flow[Exit.Next].Add(new string(cells));
                break;

            default:
                throw new InvalidOperationException($"BodyPaths has no row for the step {step.GetType().Name}.");
        }
    }

    private void Declared(Declare declare, char[] cells, Flow flow)
    {
        var local = declare.Local;
        if(declare.Initial is not { } initial)
        {
            cells[slots[local]] = fields.TryGetValue(local, out var parts) && parts.Count == 0 ? Set : Unset;
            _ = flow[Exit.Next].Add(new string(cells));
            return;
        }

        var source = initial switch
        {
            Copy { Value: LocalValue copied } => copied.Local,
            UnaryOperation { Kind: UnaryOperatorKind.LogicalNot, Operand: LocalValue negated } => negated.Local,
            _ => null,
        };
        if(Tracks(local) && Forked(source, cells, fork => Declared(declare, fork, flow)))
        {
            return;
        }

        Read(initial, cells);
        Failure(declare, initial, cells, flow);
        Filled(initial, cells);
        cells[slots[local]] = !Tracks(local) ? Set : initial switch
        {
            Copy copy => Known(copy.Value, cells),
            UnaryOperation { Kind: UnaryOperatorKind.LogicalNot } negation => Known(negation.Operand, cells) switch
            {
                Yes => No,
                No => Yes,
                _ => Set,
            },
            _ => Set,
        };

        if(local.Kind == LoweredLocalKind.OwnershipFlag)
        {
            Raised(local, cells);
        }

        Acquired(local, cells);
        _ = flow[Exit.Next].Add(new string(cells));
    }

    private void Raised(LoweredLocal flag, char[] cells)
    {
        if(cells[slots[flag]] is not (Yes or No))
        {
            report(BodyRule.ReleasedExactlyOnce, $"the ownership flag {flag.Name} does not start from a constant");
            return;
        }

        var owns = cells[slots[flag]] == Yes;
        var duty = own.GetValueOrDefault(flag);
        var expected = duty?.Key switch
        {
            null => flag.Origin is { } owner ? duties.FieldHeldOnEntry(owner) : null,
            Field or Property => duties.FieldHeldOnEntry(duty.Key) ?? true,
            LoweredLocal { Kind: LoweredLocalKind.Parameter, Origin: Parameter parameter } => duties.EntryOf(parameter).IsOwned,
            LoweredLocal { Kind: not LoweredLocalKind.Self } place => cells[slots[place]] is Set or Yes or No,
            _ => true,
        };

        if(expected is { } holds && holds != owns)
        {
            var name = duty?.Name ?? flag.Name;
            report(BodyRule.ReleasedExactlyOnce, holds
                ? $"the ownership flag of {name} starts false though {name} already holds its value"
                : $"the ownership flag of {name} starts true though {name} holds no value yet");
        }

        if(duty is not null)
        {
            cells[duty.Slot] = owns ? Owed : Idle;
        }
    }

    private void Stored(Store store, char[] cells, Flow flow)
    {
        var written = (store.Target as LocalPlace)?.Local;
        if(written is not null && Tracks(written) && Forked((store.Value as LocalValue)?.Local, cells, fork => Stored(store, fork, flow)))
        {
            return;
        }

        Read(store.Value, cells);
        Destination(store.Target, cells, "stored");

        if(ProgramFacts.MayThrow(store))
        {
            _ = flow[Exit.Throw].Add(new string(cells));
        }

        var value = written is not null && Tracks(written) ? Known(store.Value, cells) : Set;
        Fill(store.Target, cells, value);
        if(written?.Kind == LoweredLocalKind.OwnershipFlag && own.TryGetValue(written, out var flagged) && value != Set)
        {
            cells[flagged.Slot] = value == Yes ? Owed : Idle;
        }
        else if(written is null && KeyOf(store.Target) is { } key && held.TryGetValue(key, out var stored))
        {
            cells[stored.Slot] = duties.Builds(key) ? Owed : Owing(stored, cells);
        }

        _ = flow[Exit.Next].Add(new string(cells));
    }

    private void Ended(Release release, char[] cells, Flow flow)
    {
        Read(release.Target, cells);
        if(KeyOf(release.Target) is { } key && held.TryGetValue(key, out var duty))
        {
            if(cells[duty.Slot] != Owed)
            {
                report(BodyRule.ReleasedExactlyOnce, cells[duty.Slot] == Done
                    ? $"{duty.Name} is released twice on one path"
                    : $"{duty.Name} is released on a path that does not own it");
            }

            cells[duty.Slot] = Done;
        }

        var action = Scoped(release.Action, [new string(cells)]);
        flow[Exit.Throw].UnionWith(action[Exit.Throw]);
        flow[Exit.Next].UnionWith(action[Exit.Next]);
    }

    private void Acquired(LoweredLocal local, char[] cells)
    {
        if(held.TryGetValue(local, out var duty))
        {
            cells[duty.Slot] = Owing(duty, cells);
        }
    }

    private char Owing(Duty duty, char[] cells)
    {
        return duty.Flag is null || cells[slots[duty.Flag]] is Yes or Undeclared ? Owed : Idle;
    }

    private bool Forked(LoweredLocal? source, char[] cells, Action<char[]> again)
    {
        if(source is null || !Tracks(source) || cells[slots[source]] != Set)
        {
            return false;
        }

        foreach(var value in new[] { Yes, No })
        {
            var fork = (char[])cells.Clone();
            fork[slots[source]] = value;
            again(fork);
        }

        return true;
    }

    private char Known(Operand operand, char[] cells)
    {
        return operand switch
        {
            Constant { Value: bool constant } => constant ? Yes : No,
            LocalValue { Local: var local } when Tracks(local) && cells[slots[local]] is Yes or No => cells[slots[local]],
            _ => Set,
        };
    }

    private void Read(Operation operation, char[] cells)
    {
        switch(operation)
        {
            case Call call:
                Read(call.Receiver, cells);
                Passed(call.Arguments, cells);
                break;

            case Construct construct:
                Passed(construct.Arguments, cells);
                break;

            case MakeFunction or Start:
                foreach(var capture in StepWalk.FunctionOf(operation)!.Captures.Where(capture => cells[slots[capture]] == Undeclared))
                {
                    report(BodyRule.DefinedBeforeUse, $"{NameOf(capture)} is captured before it is declared");
                }

                break;

            default:
                foreach(var operand in Operands(operation))
                {
                    Read(operand, cells);
                }

                break;
        }
    }

    private void Passed(IReadOnlyList<LoweredArgument> arguments, char[] cells)
    {
        foreach(var argument in arguments)
        {
            if(argument is { Passing: ArgumentPassing.Output, Value: Place target })
            {
                Destination(target, cells, "passed");
            }
            else
            {
                Read(argument.Value, cells);
            }
        }
    }

    private void Filled(Operation operation, char[] cells)
    {
        Filled(operation switch
        {
            Call call => call.Arguments,
            Construct construct => construct.Arguments,
            _ => [],
        }, cells);
    }

    private void Filled(IReadOnlyList<LoweredArgument> arguments, char[] cells)
    {
        foreach(var argument in arguments)
        {
            if(argument is { Passing: ArgumentPassing.Output, Value: Place target })
            {
                Fill(target, cells, Set);
            }
        }
    }

    private void Read(Operand? operand, char[] cells)
    {
        IAssignmentStorage? selected = null;
        StepWalk.WalkParts(operand, (part, _) =>
        {
            if(part is MemberPlace member)
            {
                selected ??= member.Assignment;
            }

            if(StepWalk.LocalOf(part) is { } local)
            {
                Used(local, cells, selected);
                selected = null;
            }
        }, part =>
        {
            if(part is PayloadPlace payload && !presence.Any(test =>
                Proves(test.Key, payload.Optional) && cells[slots[test.Key]] == (test.Value.Present ? Yes : No)))
            {
                report(BodyRule.DefinedBeforeUse, "the value inside an optional is used as a place on a path where no test proved it is there");
            }
        });
    }

    private void Used(LoweredLocal local, char[] cells, IAssignmentStorage? selected)
    {
        switch(cells[slots[local]])
        {
            case Undeclared:
                report(BodyRule.DefinedBeforeUse, $"{NameOf(local)} is read before it is declared");
                break;

            case Unset when selected is null || !Assigned(local, selected, cells):
                report(BodyRule.DefinedBeforeUse, $"{NameOf(local)} is read on a path that gives it no value");
                break;
        }
    }
}