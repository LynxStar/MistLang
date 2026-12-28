using Mist.Backends.CSharpTranspiler.Emitter.Data;
using Mist.Backends.CSharpTranspiler.Emitter.Facts;
using Mist.Backends.CSharpTranspiler.Emitter.Storage;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;

namespace Mist.Backends.CSharpTranspiler.Emitter.Tree;

internal sealed partial class TreeBuilder
{
    private static Field? Backing(IMistType type)
    {
        return ProgramFacts.Backing(TypeClasses.Unaliased(type));
    }

    private CsExpression InvokeMember(Call call)
    {
        var method = representation.Signatures[call.Target];
        if(method.Form == MemberForm.Operator)
        {
            var op = representation.Layouts[call.Target.Owner].Operators[call.Target];
            var inputs = Arguments(call.Arguments);
            return op.Symbol is { } symbol ? new CsCall(new CsOperator(symbol), inputs) : new CsCast(method.Result!, inputs.Single());
        }

        if(method.Static && call.Receiver is { } receiver)
        {
            return new CsCall(Target(call.Target, null), [Value(receiver), .. Arguments(call.Arguments)]);
        }

        if(method.External && method.Name == "Clone" && TypeClasses.IsPrimitive(call.Target.Owner) && call.Receiver is { } source && call.Arguments.Count == 0)
        {
            return Value(source);
        }

        if(method.External && method.Static && TypeClasses.Awaited(call.Target.Owner) is not null
            && method.Name is "WhenAll" or "WhenAny" && call.Arguments is [var tasks])
        {
            return TaskStorage.Combine(method, Value(tasks.Value));
        }

        if(method.External && method.Name == "ToString" && method.Result?.RuntimeType == TextType && call.Arguments.Count == 0
            && call.Receiver is { } formatted && Representation.Holds(formatted.Type) != Held.OnStackOnly)
        {
            return InvariantText(Value(formatted));
        }

        var target = Target(call.Target, call.Receiver);
        if(method.Result is CsNested { Owner: var sequence } && method.Owner is CsArray && call.Receiver is not null)
        {
            target = target with { Receiver = new CsNew(sequence, [target.Receiver]) };
        }

        if(method.External && Backing(call.Target.Owner) is not null)
        {
            CsExpression argument(LoweredArgument input)
            {
                if(input.Passing != ArgumentPassing.Value)
                {
                    throw new UnsupportedConstructException("intrinsic wrapper argument by reference");
                }

                var value = Value(input.Value);
                return Backing(input.Slot) is { } field ? new CsMember(value, field.Name) : value;
            }

            var forwarded = new CsCall(target, [.. call.Arguments.Select(argument)]);
            return Backing(call.Type) is null ? forwarded : new CsNew(representation.Types[call.Type], [forwarded]);
        }

        var invocation = new CsCall(target, Arguments(call.Arguments, method.External));
        return method.External ? StandardCall(call.Target, method, target, invocation) : invocation;
    }
}