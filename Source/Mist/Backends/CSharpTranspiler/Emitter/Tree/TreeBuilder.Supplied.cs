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

        switch(method.Adaptation)
        {
            case CallAdaptation.RuntimeType:
                return new CsCall(new CsMember(Value(call.Arguments.Single().Value), "GetType"), []);

            case CallAdaptation.FormatArgument:
                return InvariantText(Value(call.Arguments.Single().Value));

            case CallAdaptation.HashArgument:
                return new CsCall(new CsMember(Value(call.Arguments.Single().Value), "GetHashCode"), []);

            case CallAdaptation.Match:
            case CallAdaptation.FullMatch:
                return RegexCall(call, method.Adaptation == CallAdaptation.FullMatch);

            case CallAdaptation.Identity:
                return Value(call.Receiver!);

            case CallAdaptation.CollectResults:
            case CallAdaptation.UnwrapWinner:
                return TaskStorage.Combine(method, Value(call.Arguments.Single().Value));

            case CallAdaptation.FormatReceiver when call.Receiver is { } formatted && Representation.Holds(formatted.Type) != Held.OnStackOnly:
                return InvariantText(Value(formatted));
        }

        var target = Target(call.Target, call.Receiver);
        if(method.Adaptation == CallAdaptation.ArrayMember)
        {
            return ArrayCall(call, target);
        }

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

            var forwarded = AdaptCapability(call, method, target, new CsCall(target, [.. call.Arguments.Select(argument)]));
            return WrapClone(call, forwarded);
        }

        var invocation = new CsCall(target, Arguments(call.Arguments, method.External));
        return AdaptCapability(call, method, target, invocation);
    }
}