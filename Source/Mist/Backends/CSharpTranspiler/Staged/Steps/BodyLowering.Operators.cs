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
    private Call ConversionCall(Expression origin, Expression input, CastOperator op, IMistType slot, TypeSubstitution closing)
    {
        if(op is not { Modifiers.IsStatic: true, Body: not null, DeclaringType: ConcreteType owner })
        {
            throw new UnsupportedConstructException("conversion without a declared body");
        }

        var holder = closing.EnclosingInstantiation(owner, interner: null);
        var target = new MethodKey(op, holder is null ? owner : Close(holder), []);
        var arguments = new List<Operand>();
        LowerArguments([input], op.ParametersList, [slot], [], arguments, Parameterized(op));
        return new Call(origin, target, null, Passed(arguments, 0, op.ParametersList, [slot]), TypeOf(origin));
    }

    private Call Indexed(object origin, Indexer indexer, Operand receiver, Operand index, IMistType type)
    {
        var target = MemberBody.Index(indexer, receiver.Type);
        var parameter = indexer.ParametersList[0];
        var slot = target.Close().Parameters[0];
        var argument = new LoweredArgument(Converted(index, index.Type, slot, origin), ArgumentPassing.Value, parameter, slot);
        return new Call(origin, target, receiver, [argument], type);
    }

    private Operand Listed(ListPattern list, Operand subject)
    {
        if(list.Elements.Any(element => element.IsSlice) || Opens(subject) is not null)
        {
            throw new UnsupportedConstructException("list pattern with a slice or optional input");
        }

        var array = TypeClasses.ArrayElement(subject.Type);
        Operation length = list.Count is { } count ? GetterCall(list, count, subject, facts.Integer)
            : array is not null ? new ArrayLength(list, subject, facts.Integer)
            : throw new UnsupportedConstructException("list pattern without a count");
        var size = Hold(length);
        var expected = new Constant(list, list.Elements.Count, facts.Integer);
        var tests = new List<Func<Operand>> { () => Hold(new BinaryOperation(list, BinaryOperatorKind.Equal, size, expected, Truth)) };
        foreach(var (position, element) in list.Elements.Index())
        {
            tests.Add(() =>
            {
                var index = new Constant(list, position, facts.Integer);
                Operation item = list.Indexer is { } getter ? Indexed(element, getter, subject, index, Close(element.ScrutineeType!))
                    : array is not null ? new Read(element, new ElementPlace(element, subject, index, array))
                    : throw new UnsupportedConstructException("list pattern without an indexer");
                return Matches(element.Subpattern!, Hold(item));
            });
        }

        return All(list, tests, null);
    }
}