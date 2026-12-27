using Mist.Backends.CSharpTranspiler.Staged.Data;
using Mist.Backends.CSharpTranspiler.Staged.Facts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Staged.Steps;

internal sealed partial class BodyLowering
{
    private bool FlatCopy(IMistType type)
    {
        return TypeClasses.FlatCopy(type) && !ProgramFacts.NeedsDispatch(type, facts.Clones);
    }

    private Operation CopyValue(CloneExpression clone, Operand value)
    {
        var plan = facts.Content.Of(clone).Runs;
        if(plan is not [{ Member: Method selected }])
        {
            throw new UnsupportedConstructException("clone: missing copy member");
        }

        Operation copy(Operand input)
        {
            var target = ProgramFacts.Resolve(new MethodKey(selected, TypeClasses.Unaliased(input.Type), []), null);
            if(FlatCopy(input.Type))
            {
                return new Clone(clone, input) { Target = target };
            }

            return new Call(clone, target, input, [], input.Type);
        }

        return plan[0].Conditional
            ? MapPresent(clone, value, value.Type, opened => Converted(Hold(copy(opened)), opened.Type, value.Type, clone))
            : copy(value);
    }

    private void DerivedCopy(Method copy, IMistType target)
    {
        if(ProgramFacts.NeedsDispatch(target, facts.Clones))
        {
            throw new UnsupportedConstructException("clone: subclass storage requiring deep dispatch");
        }

        var input = new LocalValue(copy, Self!);
        var result = Capture(TypeClasses.Declaration(target) is ClassType ? new Clone(copy, input) : new Copy(copy, input));
        foreach(var (from, to, type, _) in ProgramFacts.CopyFields(input.Type, target))
        {
            var closed = facts.Values.Canonical(type);
            if(ProgramFacts.Shares(closed, facts.Clones))
            {
                continue;
            }

            if(ProgramFacts.OwesRelease(closed))
            {
                throw new UnsupportedConstructException("clone: partially constructed storage requiring release");
            }

            var value = Hold(new Read(copy, new MemberPlace(copy, input, from, closed) { Storage = true, Transfer = true }));
            Emit(new Store(copy, new MemberPlace(copy, Reached(result), to, closed) { Storage = true, Transfer = true }, CopyPart(copy, value)));
        }

        Emit(new Return(copy, result));
    }

    private Operand CopyPart(object origin, Operand input)
    {
        if(ProgramFacts.Shares(input.Type, facts.Clones))
        {
            return input;
        }

        if(Opens(input) is not null)
        {
            return Hold(MapPresent(origin, input, input.Type, opened => Converted(CopyPart(origin, opened), opened.Type, input.Type, origin)));
        }

        if(TypeClasses.Unaliased(input.Type) is ITupleType)
        {
            return Hold(ConvertTuple(origin, input, input.Type, part => CopyPart(origin, part)));
        }

        return Hold(new Call(origin, ProgramFacts.CopyMember(input.Type), input, [], input.Type));
    }

    private void CopyStorage(CastOperator conversion, LoweredLocal source, IMistType delivered)
    {
        Operand input = new LocalValue(conversion, source);
        var backing = ProgramFacts.Backing(source.Type);
        var destination = ProgramFacts.Backing(delivered);
        if(backing is null && destination is null)
        {
            Emit(new Return(conversion, Hold(TransferStorage(conversion, input, delivered))));
            return;
        }

        if(backing is not null)
        {
            input = Capture(new Read(conversion, new MemberPlace(conversion, input, backing, backing.Type)));
        }

        if(destination is not null)
        {
            var argument = new LoweredArgument(input, ArgumentPassing.Value, conversion.SourceParameter, input.Type);
            input = Capture(new Construct(conversion, delivered, null, [argument]));
        }

        Emit(new Return(conversion, input));
    }

    private Copy TransferStorage(object? origin, Operand input, IMistType target)
    {
        var fields = ProgramFacts.CopyFields(input.Type, target);
        var result = Capture(TypeClasses.Declaration(target) is ClassType
            ? new Construct(origin, target, null, []) { Uninitialized = true }
            : new StorageDefault(origin, target));
        var place = Reached(result);
        foreach(var (from, to, type, destination) in fields)
        {
            if(to is Field { Modifiers.IsRef: true })
            {
                throw new UnsupportedConstructException("conversion: storage copy of a reference field");
            }

            var closed = facts.Values.Canonical(type);
            if(ProgramFacts.OwesRelease(closed))
            {
                throw new UnsupportedConstructException("conversion: storage transfer requiring field release");
            }

            var slot = facts.Values.Canonical(destination);
            var value = Hold(new Read(origin, new MemberPlace(origin, input, from, closed) { Storage = true, Transfer = true }));
            Emit(new Store(origin, new MemberPlace(origin, place, to, slot) { Storage = true, Transfer = true }, Converted(value, closed, slot, origin)));
        }

        foreach(var field in ValueClosings.Fields(target))
        {
            var value = Hold(ReadSlot(origin, input, field.Slot!));
            Emit(new Store(origin, new MemberPlace(origin, place, field.Declaration, field.Type), value));
        }

        return new Copy(origin, result);
    }
}