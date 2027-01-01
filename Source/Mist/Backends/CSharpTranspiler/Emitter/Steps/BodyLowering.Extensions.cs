using Mist.Backends.CSharpTranspiler.Emitter.Data;
using Mist.Backends.CSharpTranspiler.Emitter.Facts;
using Mist.ProgramAnalysis.Content;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;

namespace Mist.Backends.CSharpTranspiler.Emitter.Steps;

internal sealed partial class BodyLowering
{
    private Call SuppliedExtension(StepScope frame, InvocationExpression invocation, MemberRun plan, Method method, ExtensionBlock block,
        Operand? opened, IMistType? yields)
    {
        if(invocation.EmptySpreads.Count != 0 || plan.ReceiverExpression is not { } source)
        {
            throw new UnsupportedConstructException("call: supplied extension without a single receiver");
        }

        var key = facts.Values.Carriers.Supplied(method, block, plan.Closing, plan.Query);
        LoweredArgument? receiver = null;
        void receive()
        {
            var parameter = key.Declaration.ParametersList[0];
            var mode = ProgramFacts.Written(parameter);
            var value = mode == ArgumentPassing.Value ? ReceiverValue(opened ?? Value(frame, source))
                : Acquire(frame, facts.Content.Location(source), opened, retain: true)
                    ?? throw new UnsupportedConstructException("supplied extension requiring a receiver location");
            receiver = new LoweredArgument(value, mode, parameter, value.Type);
        }

        var inputs = LowerArguments(frame, plan, method.ParametersList, invocation.ParameterTypes, Parameterized(method), receive);
        return new Call(invocation, key, null, [receiver!, .. inputs], yields ?? TypeOf(invocation));
    }

    private Call ExtensionGetter(StepScope frame, ExtensionPropertyAccessExpression access, IMistType type)
    {
        var plan = facts.Content.Call(access);
        var block = access.Block ?? access.Property.DeclaringBlock ?? throw new UnsupportedConstructException("extension getter without a block");
        var owner = facts.Values.Carriers.Close(block, plan.Closing);
        var key = MemberBody.Getter(access.Property, owner);
        var arguments = new List<LoweredArgument>();
        plan.Follow(() => ExtensionReceiver(frame, key, plan, null, arguments), (_, _) => { }, (_, _) => { });
        return new Call(access, key, null, arguments, type);
    }

    private Call ExtensionCall(StepScope frame, InvocationExpression invocation, MemberRun plan, Method declaration, ExtensionBlock block,
        Operand? opened, IMistType? yields)
    {
        if(invocation.CatchAdapter is not null)
        {
            throw new UnsupportedConstructException("call: closing, spread or catch machinery");
        }

        var owner = facts.Values.Carriers.Close(block, plan.Closing);
        var types = plan.TypeArguments.Select(Close).ToList();
        var key = new MethodKey(declaration, owner, [.. types]);
        var arguments = new List<LoweredArgument>();
        var extra = new List<LoweredArgument>();
        var inputs = LowerArguments(frame, plan, declaration.ParametersList, invocation.ParameterTypes, Parameterized(declaration),
            () => ExtensionReceiver(frame, key, plan, opened, arguments),
            () => ValueArguments(frame, invocation, plan.TypeArguments, declaration, types, extra));
        return new Call(invocation, key, null, [.. arguments, .. inputs, .. extra], yields ?? TypeOf(invocation));
    }

    private Operand ReceiverValue(Operand receiver)
    {
        return receiver is Place place ? Hold(new Read(place.Origin, place)) : Snapshot(receiver);
    }

    private void ExtensionReceiver(StepScope frame, MethodKey key, MemberRun plan, Operand? opened, List<LoweredArgument> arguments)
    {
        if(ProgramFacts.ExtensionReceiver(key.Declaration) is null)
        {
            return;
        }

        var slot = key.Close(values: facts.Values).Parameters[0];
        var receiver = opened ?? (plan.ReceiverExpression is { } source ? Hold(Entering(frame, source, slot))
            : throw new UnsupportedConstructException("extension without a receiver"));
        arguments.Add(new LoweredArgument(ReceiverValue(receiver), ArgumentPassing.Value, null, slot));
    }
}