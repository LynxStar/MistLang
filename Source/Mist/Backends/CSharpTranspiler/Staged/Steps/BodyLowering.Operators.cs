using Mist.Backends.CSharpTranspiler.Staged.Data;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Staged.Steps;

internal sealed partial class BodyLowering
{
    private Call ConversionCall(Expression origin, IMistType slot)
    {
        if(origin is CastExpression { Operator.Modifiers.IsIntrinsic: true } or ImplicitConversionExpression { Operator.Modifiers.IsIntrinsic: true })
        {
            throw new UnsupportedConstructException("conversion without a declared body");
        }

        var plan = facts.Content.Call(origin);
        if(plan.Member is not CastOperator { Modifiers.IsStatic: true, Body: not null, DeclaringType: ConcreteType owner } op)
        {
            throw new UnsupportedConstructException("conversion without a declared body");
        }

        var holder = plan.Closing.EnclosingInstantiation(owner, interner: null);
        var target = new MethodKey(op, holder is null ? owner : Close(holder), []);
        var arguments = LowerArguments(plan, op.ParametersList, [slot], Parameterized(op));
        return new Call(origin, target, null, arguments, TypeOf(origin));
    }

    private Call Indexed(IndexExpression index, IMistType type)
    {
        var plan = facts.Content.Call(index);
        Operand? receiver = null;
        Operand? offset = null;
        plan.Follow(() => receiver = Snapshot(Value(plan.Receiver!)), (_, input) => offset = Value(input.Source!), (_, _) => { });
        return Indexed(index, (Indexer)plan.Member!, receiver!, offset!, type);
    }

    private Call Indexed(object origin, Indexer indexer, Operand receiver, Operand index, IMistType type)
    {
        var target = MemberBody.Index(indexer, receiver.Type);
        var input = facts.Content.Call(origin).Inputs[0];
        var slot = target.Close().Parameters[0];
        var argument = new LoweredArgument(Converted(index, index.Type, slot, origin), input.Passing, input.Parameter, slot);
        return new Call(origin, target, receiver, [argument], type);
    }

    private Operand Listed(ListPattern list, Operand subject)
    {
        if(Opens(subject) is not null)
        {
            throw new UnsupportedConstructException("list pattern with a slice or optional input");
        }

        var array = TypeClasses.ArrayElement(subject.Type);
        var tests = new List<Func<Operand>>();
        foreach(var read in facts.Content.List(list))
        {
            tests.Add(() =>
            {
                var index = new Constant(list, read.Offset, facts.Integer);
                if(read.Element is not { } element)
                {
                    Operation length = read.Count is { } count ? GetterCall(list, count, subject, facts.Integer)
                        : array is not null ? new ArrayLength(list, subject, facts.Integer)
                        : throw new UnsupportedConstructException("list pattern without a count");
                    return Hold(new BinaryOperation(list, BinaryOperatorKind.Equal, Hold(length), index, Truth));
                }

                Operation item = read.Getter is { } getter ? Indexed(element, getter, subject, index, Close(element.ScrutineeType!))
                    : array is not null ? new Read(element, new ElementPlace(element, subject, index, array))
                    : throw new UnsupportedConstructException("list pattern without an indexer");
                return Matches(element.Subpattern!, Hold(item));
            });
        }

        return All(list, tests, null);
    }
}