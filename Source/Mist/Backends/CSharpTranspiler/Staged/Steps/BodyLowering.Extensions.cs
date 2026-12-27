using Mist.Backends.CSharpTranspiler.Staged.Data;
using Mist.Backends.CSharpTranspiler.Staged.Facts;
using Mist.ProgramAnalysis.Content;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;

namespace Mist.Backends.CSharpTranspiler.Staged.Steps;

internal sealed partial class BodyLowering
{
    private Call SuppliedExtension(InvocationExpression invocation, MemberRun plan, Method method, ExtensionBlock block,
        Operand? opened, IMistType? yields)
    {
        if(invocation.EmptySpreads.Count != 0 || plan.ReceiverExpression is not { } source)
        {
            throw new UnsupportedConstructException("call: supplied extension without a single receiver");
        }

        var key = facts.Values.Carriers.Supplied(method, block, plan.Closing);
        LoweredArgument? receiver = null;
        void receive()
        {
            var value = Snapshot(opened ?? Value(source));
            receiver = new LoweredArgument(value, ArgumentPassing.Value, key.Declaration.ParametersList[0], value.Type);
        }

        var inputs = LowerArguments(plan, method.ParametersList, invocation.ParameterTypes, true, receive);
        return new Call(invocation, key, null, [receiver!, .. inputs], yields ?? TypeOf(invocation));
    }

    private Call ExtensionGetter(ExtensionPropertyAccessExpression access, IMistType type)
    {
        var plan = facts.Content.Call(access);
        var block = access.Block ?? access.Property.DeclaringBlock ?? throw new UnsupportedConstructException("extension getter without a block");
        var owner = facts.Values.Carriers.Close(block, plan.Closing);
        var key = MemberBody.Getter(access.Property, owner);
        var arguments = new List<LoweredArgument>();
        plan.Follow(() => ExtensionReceiver(key, plan, null, arguments), (_, _) => { }, (_, _) => { });
        return new Call(access, key, null, arguments, type);
    }

    private Call ExtensionCall(InvocationExpression invocation, MemberRun plan, Method declaration, ExtensionBlock block,
        Operand? opened, IMistType? yields)
    {
        if(invocation.EmptySpreads.Count != 0 || invocation.CatchAdapter is not null || declaration.ContextBindingsList.Count != 0)
        {
            throw new UnsupportedConstructException("call: closing, spread or catch machinery");
        }

        var owner = facts.Values.Carriers.Close(block, plan.Closing);
        var types = plan.TypeArguments.Select(Close).ToList();
        var key = new MethodKey(declaration, owner, [.. types]);
        var arguments = new List<LoweredArgument>();
        var extra = new List<LoweredArgument>();
        var inputs = LowerArguments(plan, declaration.ParametersList, invocation.ParameterTypes, Parameterized(declaration),
            () => ExtensionReceiver(key, plan, opened, arguments),
            () => ValueArguments(invocation, plan.TypeArguments, declaration, types, extra));
        return new Call(invocation, key, null, [.. arguments, .. inputs, .. extra], yields ?? TypeOf(invocation));
    }

    private void ExtensionReceiver(MethodKey key, MemberRun plan, Operand? opened, List<LoweredArgument> arguments)
    {
        if(ProgramFacts.ExtensionReceiver(key.Declaration) is null)
        {
            return;
        }

        var slot = key.Close(values: facts.Values).Parameters[0];
        var receiver = opened ?? (plan.ReceiverExpression is { } source ? Hold(Entering(source, slot))
            : throw new UnsupportedConstructException("extension without a receiver"));
        arguments.Add(new LoweredArgument(Snapshot(receiver), ArgumentPassing.Value, null, slot));
    }
}