using Mist.ProgramAnalysis.Content;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using LocalSources = Mist.ProgramAnalysis.FunctionValueUses.LocalSources;

namespace Mist.ProgramAnalysis.Flow;

internal sealed partial class MemberWaits
{
    private readonly Dictionary<WaitMember, Node> values = [];
    private readonly Dictionary<IMistType, Node> contexts = new(Defaultability.ClosingComparer);

    public bool Suspends(WaitMember owner, object site, IMistType type)
    {
        return values.GetValueOrDefault(owner with { Declaration = site })?.Waiting ?? Suspends(type);
    }

    private static Node Slot<T>(Dictionary<T, Node> slots, T key) where T : notnull
    {
        if(!slots.TryGetValue(key, out var slot))
        {
            slot = new Node();
            slots.Add(key, slot);
        }

        return slot;
    }

    private void Invocation(WaitMember owner, Node node, object site, Expression callable, LocalSources? sources)
    {
        var invocation = Slot(values, owner with { Declaration = site });
        node.Needs(invocation);
        Connect(owner, invocation, callable, sources);
    }

    private void Transfers(WaitMember owner, Node node, FlowStep step, StepContent effects, LocalSources sources)
    {
        foreach(var action in effects.Construction)
        {
            if(action is { Phase: ConstructionPhase.FillElements, Site: Expression initializer })
            {
                Invocation(owner, node, step.Node, initializer, sources);
            }
        }

        if(step is { Kind: FlowStepKind.Run, Node: WithBlockStatement scope }
            && owner.Closing.Apply(scope.KeyType, null) is IFunctionType context)
        {
            Connect(owner, Slot(contexts, context), scope.Value, sources);
        }

        if(step is { Kind: FlowStepKind.Evaluate, Node: ReturnStatement { Value: { } result } }
            && owner.Closing.Apply(result.Type, null) is IFunctionType)
        {
            Connect(owner, Slot(values, owner), result, sources);
        }
    }

    private void Arguments(WaitMember owner, WaitMember target, MemberRun run, LocalSources? sources)
    {
        if(target.Declaration is not Method method)
        {
            return;
        }

        foreach(var input in run.Inputs)
        {
            if(input.Source is { } source && owner.Closing.Apply(source.Type, null) is IFunctionType
                && method.ParametersList.ElementAtOrDefault(input.Ordinal) is { } parameter)
            {
                Connect(owner, Slot(values, target with { Declaration = parameter }), source, sources);
            }
        }

        if(run.Site is InvocationExpression call && owner.Closing.Apply(call.Type, null) is IFunctionType && method.Body is not null)
        {
            Slot(values, owner with { Declaration = call }).Needs(Slot(values, target));
        }
    }

    private void Connect(WaitMember owner, Node slot, Expression value, LocalSources? sources)
    {
        foreach(var source in Operands.Selected(value))
        {
            switch(source)
            {
                case LambdaExpression { IsAsync: true }:
                    break;
                case FunctionReferenceExpression or LambdaExpression:
                    slot.Needs(Make(owner, source));
                    break;
                case LocalReferenceExpression or MemberAccessExpression when sources?.Of(source) is { } origins:
                    foreach(var origin in origins)
                    {
                        Connect(owner, slot, origin, null);
                    }

                    break;
                case LocalReferenceExpression { Local.IsContextBound: true }:
                    slot.Needs(Slot(contexts, owner.Closing.Apply(source.Type, null)));
                    break;
                case LocalReferenceExpression { Local.Parameter: { } parameter }:
                    slot.Needs(Slot(values, owner with { Declaration = parameter }));
                    break;
                case InvocationExpression call when values.TryGetValue(owner with { Declaration = call }, out var returned):
                    slot.Needs(returned);
                    break;
                default:
                    slot.Needs(Function(owner.Closing.Apply(source.Type, null)));
                    break;
            }
        }
    }
}