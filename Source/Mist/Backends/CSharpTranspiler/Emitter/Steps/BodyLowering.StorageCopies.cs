using Mist.Backends.CSharpTranspiler.Emitter.Data;
using Mist.Backends.CSharpTranspiler.Emitter.Facts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter.Steps;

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
        var fields = ProgramFacts.CopyFields(input.Type, target);
        Operation result = fields.Any(field => !ProgramFacts.Shares(facts.Values.Canonical(field.Type), facts.Clones))
            ? TransferStorage(copy, input, target, true)
            : TypeClasses.Declaration(target) is ClassType ? new Clone(copy, input) : new Copy(copy, input);
        Emit(new Return(copy, Hold(result)));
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

    private Construct TransferStorage(object? origin, Operand input, IMistType target, bool deep = false)
    {
        var fields = ProgramFacts.CopyFields(input.Type, target);
        var names = new List<string>();
        var arguments = new List<LoweredArgument>();
        foreach(var (from, to, type, destination) in fields)
        {
            if(to is Field { Modifiers.IsRef: true })
            {
                throw new UnsupportedConstructException("conversion: storage copy of a reference field");
            }

            var closed = facts.Values.Canonical(type);
            if((!deep || !ProgramFacts.Shares(closed, facts.Clones)) && ProgramFacts.OwesRelease(closed))
            {
                throw new UnsupportedConstructException("conversion: storage transfer requiring field release");
            }

            var slot = facts.Values.Canonical(destination);
            var value = Hold(new Read(origin, new MemberPlace(origin, input, from, closed) { Storage = true, Transfer = true }));
            var part = deep ? CopyPart(origin!, value) : Converted(value, closed, slot, origin);
            names.Add(to is Field field ? field.Name : ((Property)to).Name);
            arguments.Add(new LoweredArgument(Snapshot(part), ArgumentPassing.Value, null, slot));
        }

        foreach(var field in ValueClosings.Fields(target))
        {
            var value = Hold(ReadSlot(origin, input, field.Slot!));
            names.Add(field.Declaration.Name);
            arguments.Add(new LoweredArgument(Snapshot(value), ArgumentPassing.Value, null, field.Type));
        }

        return new Construct(origin, target, null, arguments) { StorageFields = names };
    }
}