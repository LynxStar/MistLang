using Mist.Backends.CSharpTranspiler.Staged.Data;
using Mist.Backends.CSharpTranspiler.Staged.Facts;
using Mist.Backends.CSharpTranspiler.Staged.Requests;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Convert = Mist.Backends.CSharpTranspiler.Staged.Data.Convert;

namespace Mist.Backends.CSharpTranspiler.Staged.Check;

/// <summary>
/// The rules one walk of the steps decides, with no path followed: which operand may stand where, that every type is
/// closed, and where a step that leaves may sit. An unknown kind of step stops the walk, so a new kind cannot pass unread.
/// </summary>
internal sealed class BodyShape(BodyRequest request, Action<BodyRule, string> report)
{
    private enum Use
    {
        Value,
        Location,
        Holder,
    }

    public void Check(LoweredBody body)
    {
        foreach(var parameter in body.Parameters)
        {
            Closed(parameter.Type, $"parameter {parameter.Name}");
        }

        Closed(body.Self?.Type, "the receiver");
        Block(body.Block, 0, false);
    }

    private void Function(LoweredFunction function, string site)
    {
        foreach(var parameter in function.Parameters)
        {
            Closed(parameter.Type, $"parameter {parameter.Name} of the function in {site}");
        }

        Closed(function.Result, $"the result of the function in {site}");
        Block(function.Block, 0, false);
    }

    private void Block(LoweredBlock block, int loops, bool cleanup)
    {
        var steps = block.Statements;
        for(var i = 0; i < steps.Count; i++)
        {
            if(i < steps.Count - 1 && steps[i] is Return or Break or Continue or Unreachable)
            {
                report(BodyRule.StructuredExits, $"{steps[i + 1].GetType().Name} follows {steps[i].GetType().Name} in its block");
            }

            Step(steps[i], loops, cleanup);
        }
    }

    private void Step(LoweredStatement step, int loops, bool cleanup)
    {
        var site = step is Declare { Local: var declared } ? $"Declare of {declared.Name}" : step.GetType().Name;
        switch(step)
        {
            case LoweredBlock block:
                Block(block, loops, cleanup);
                break;

            case Declare declare:
                Closed(declare.Local.Type, site);
                if(declare.Initial is { } initial)
                {
                    Operation(initial, site);
                }

                break;

            case Store store:
                Written(store.Target, site);
                Operand(store.Target, Use.Location, site);
                Operand(store.Value, store.Rebind ? Use.Location : Use.Value, site);
                break;

            case Evaluate evaluate:
                Operation(evaluate.Operation, site);
                break;

            case DelegateConstruction chain:
                Target(chain.Target, null, site);
                Arguments(chain.Arguments, site);
                break;

            case Branch branch:
                Operand(branch.Condition, Use.Value, site);
                Block(branch.Then, loops, cleanup);
                if(branch.Otherwise is { } otherwise)
                {
                    Block(otherwise, loops, cleanup);
                }

                break;

            case Loop loop:
                Block(loop.Body, loops + 1, cleanup);
                break;

            case Break or Continue:
                if(loops == 0)
                {
                    report(BodyRule.StructuredExits, cleanup ? $"{site} leaves a cleanup block" : $"{site} sits outside every Loop");
                }

                break;

            case Return returned:
                if(cleanup)
                {
                    report(BodyRule.StructuredExits, "Return leaves a cleanup block");
                }

                if(returned.Value is { } value)
                {
                    Operand(value, returned.ByReference ? Use.Location : Use.Value, site);
                }

                break;

            case Release released:
                Operand(released.Target, Use.Location, site);
                Block(released.Action, 0, true);
                break;

            case OnExit held:
                Block(held.During, loops, cleanup);
                Block(held.Cleanup, 0, true);
                break;

            case Suspend wait:
                Operation(wait.Work, site);
                Closed(wait.Result?.Type, site);
                break;

            case Unreachable:
                break;

            default:
                throw new InvalidOperationException($"BodyShape has no row for the step {site}.");
        }
    }

    private void Operation(Operation operation, string site)
    {
        var name = operation.GetType().Name;
        Closed(operation.Type, $"{name} in {site}");
        switch(operation)
        {
            case StorageDefault:
                break;

            case Copy copy:
                Operand(copy.Value, Use.Value, site);
                break;

            case Read read:
                Operand(read.Place, Use.Location, site);
                break;

            case UnaryOperation unary:
                Operand(unary.Operand, Use.Value, site);
                break;

            case BinaryOperation binary:
                Operand(binary.Left, Use.Value, site);
                Operand(binary.Right, Use.Value, site);
                break;

            case Call call:
                if(call.Receiver is { } receiver)
                {
                    Operand(receiver, Use.Holder, site);
                }

                Target(call.Target, call.Receiver, $"{name} in {site}");
                Arguments(call.Arguments, site);
                break;

            case Attempt attempt:
                Operand(attempt.Function, Use.Value, site);
                foreach(var argument in attempt.Arguments)
                {
                    Operand(argument, Use.Value, site);
                }

                break;

            case Invoke invoke:
                Operand(invoke.Function, Use.Value, site);
                Arguments(invoke.Arguments, site);
                break;

            case MakeFunction made:
                Function(made.Function, site);
                break;

            case Start started:
                Function(started.Work, site);
                break;

            case GetProperty get:
                if(get.Receiver is { } holder)
                {
                    Operand(holder, Use.Holder, site);
                }

                Target(get.Target, get.Receiver, $"{name} in {site}");
                break;

            case Construct construct:
                if(construct.Target is { } constructor)
                {
                    Target(constructor, null, $"{name} in {site}");
                }

                Arguments(construct.Arguments, site);
                break;

            case Convert convert:
                Operand(convert.Value, Use.Value, site);
                break;

            case Clone clone:
                Operand(clone.Value, Use.Value, site);
                break;

            case Test test:
                Operand(test.Value, Use.Value, site);
                Closed(test.Tested, $"{name} in {site}");
                break;

            case AllocateArray allocation:
                Closed(allocation.Element, $"{name} in {site}");
                Operand(allocation.Size, Use.Value, site);
                break;

            case ArrayLength length:
                Operand(length.Array, Use.Value, site);
                break;

            default:
                throw new InvalidOperationException($"BodyShape has no row for the operation {name}.");
        }
    }

    private void Arguments(IReadOnlyList<LoweredArgument> arguments, string site)
    {
        foreach(var argument in arguments)
        {
            Closed(argument.Slot, $"an argument in {site}");
            Operand(argument.Value, argument.Passing == ArgumentPassing.Value ? Use.Value : Use.Location, site);
            if(argument.Passing is ArgumentPassing.Reference or ArgumentPassing.Output)
            {
                Written(argument.Value, site);
            }
        }
    }

    private void Written(Operand target, string site)
    {
        if(target is LocalPlace { Local: { Kind: not LoweredLocalKind.Temporary } local } && ProgramFacts.Read(local) == ReadAnswer.Fixed)
        {
            report(BodyRule.SettledOperands, $"{site} can store to {local.Name}, whose reads are taken as fixed");
        }
    }

    private void Operand(Operand operand, Use use, string site)
    {
        Closed(operand.Type, $"an operand in {site}");
        if(operand is Constant { Kind: ConstantKind.TypeObject, Value: IMistType referent })
        {
            Closed(referent, $"a type literal in {site}");
        }

        switch(operand)
        {
            case Constant or LocalValue:
                if(use == Use.Location)
                {
                    report(BodyRule.SettledOperands, $"{site} needs a place and is given a value");
                }

                break;

            case LocalPlace:
                break;

            case StaticPlace held:
                Read(held, use, site);
                Storage(held.Member, held.Storage, site);
                foreach(var key in held.Keys)
                {
                    Operand(key, Use.Value, site);
                }

                Closed(held.Holder, $"a static place in {site}");
                break;

            case MemberPlace member:
                Read(member, use, site);
                Storage(member.Member, member.Storage, site);
                if(member.Holder is Place and not LocalPlace && TypeClasses.Of(member.Holder.Type, request.Clones, owned: true).Class != TypeClass.Value)
                {
                    report(BodyRule.SettledOperands, $"{site} reaches a member through a place that holds a reference; a Read must bind that holder first");
                }

                Operand(member.Holder, Use.Holder, site);
                break;

            case ElementPlace element:
                Read(element, use, site);
                Operand(element.Holder, Use.Value, site);
                Operand(element.Index, Use.Value, site);
                break;

            case PayloadPlace payload:
                Read(payload, use, site);
                Operand(payload.Optional, Use.Holder, site);
                break;

            case ChosenPlace chosen:
                Read(chosen, use, site);
                Operand(chosen.Choice, Use.Value, site);
                foreach(var candidate in chosen.Places)
                {
                    Operand(candidate, Use.Holder, site);
                }

                break;

            default:
                throw new InvalidOperationException($"BodyShape has no row for the operand {operand.GetType().Name}.");
        }
    }

    private void Read(Place place, Use use, string site)
    {
        if(use == Use.Value)
        {
            report(BodyRule.SettledOperands, $"{site} takes a {place.GetType().Name} as a value; a Read must bind it first");
        }
    }

    private void Storage(object member, bool storage, string site)
    {
        if(member is Property property && !storage && property is not { Getter.IsAuto: true, Setter: null or { IsAuto: true } })
        {
            report(BodyRule.SettledOperands, $"{site} uses the property {property.Name} as a place though reading it runs an accessor");
        }
    }

    private void Target(MethodKey target, Operand? receiver, string site)
    {
        Closed(target.Owner, $"the owner of {target.Declaration.Name} in {site}");
        foreach(var argument in target.Arguments)
        {
            Closed(argument, $"a type argument of {target.Declaration.Name} in {site}");
        }

        var onSelf = receiver is LocalPlace { Local.Kind: LoweredLocalKind.Self } or LocalValue { Local.Kind: LoweredLocalKind.Self };
        MethodKey? bound;
        try
        {
            bound = ProgramFacts.Resolve(target, onSelf ? request.Writer : null);
        }
        catch(UnsupportedConstructException)
        {
            bound = null;
        }

        if(bound != target)
        {
            report(BodyRule.NoOpenType, $"{site} names the slot {target.Declaration.Name} on {target.Owner.Name}, which the member table binds elsewhere");
        }
    }

    private void Closed(IMistType? type, string site)
    {
        if(type is not null && (TypeParameterOccurrences.In(type).Count > 0 || TypeClasses.Unaliased(type) is MemberType { TypeParametersList.Count: > 0 }))
        {
            report(BodyRule.NoOpenType, $"{site} mentions the open type {type.Name}");
        }
    }
}