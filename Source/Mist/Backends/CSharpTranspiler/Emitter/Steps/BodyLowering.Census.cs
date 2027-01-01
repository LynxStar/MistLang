using Mist.Backends.CSharpTranspiler.Emitter.Data;
using Mist.Backends.CSharpTranspiler.Emitter.Facts;
using Mist.Backends.CSharpTranspiler.Emitter.Requests;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Statements;

namespace Mist.Backends.CSharpTranspiler.Emitter.Steps;

internal sealed partial class BodyLowering
{
    private readonly BodyRefusals? refusals;
    private readonly HashSet<object>? visited;

    public static void Inspect(BodyRequest request, BodyRefusals refusals)
    {
        try
        {
            _ = Lower(request, refusals);
        }
        catch(UnsupportedConstructException exception)
        {
            refusals.Add(exception.Message);
        }
    }

    private void Check(Action check)
    {
        if(refusals is null)
        {
            check();
        }
        else
        {
            refusals.Attempt(check);
        }
    }

    private void Refuse(string reason)
    {
        if(refusals is null)
        {
            throw new UnsupportedConstructException(reason);
        }

        refusals.Add(reason);
    }

    private T InspectNode<T>(StepScope frame, object node, Func<T> lower)
    {
        _ = visited!.Add(node);
        try
        {
            return lower();
        }
        catch(UnsupportedConstructException exception)
        {
            refusals!.Add(exception.Message);
            ProbeChildren(frame, node);
            throw;
        }
    }

    private Operation InspectExpression(StepScope frame, Expression expression)
    {
        try
        {
            return InspectNode(frame, expression, () => LowerValue(frame, expression));
        }
        catch(UnsupportedConstructException)
        {
            var type = facts.Closing.Apply(expression.Type, interner: null);
            return new Copy(expression, Unavailable(expression, type));
        }
    }

    // These operands let checks continue after a refusal; this pass never returns a body to the queue.
    private LocalValue Unavailable(object origin, IMistType type)
    {
        return new LocalValue(origin, Temporary(type, origin));
    }

    private void InspectStatement(StepScope frame, Statement statement)
    {
        refusals!.Attempt(() => InspectNode(frame, statement, () =>
        {
            LowerStatement(frame, statement);
            return true;
        }));
    }

    private void ProbeChildren(StepScope frame, object node)
    {
        foreach(var child in ProgramFacts.Children(node))
        {
            if(node is InvocationExpression invocation && ReferenceEquals(child, invocation.Receiver)
                && invocation.Method is not null)
            {
                if(child is MemberAccessExpression access)
                {
                    ProbeChildren(frame, access);
                }

                continue;
            }

            if(node is MemberAccessExpression member && ReferenceEquals(child, member.Receiver) && NamesType(member.Receiver))
            {
                continue;
            }

            if(child is Expression location && facts.Content.IsDestination(node, location))
            {
                ProbeLocation(frame, location);
                continue;
            }

            Probe(frame, child);
        }
    }

    private void ProbeLocation(StepScope frame, Expression location)
    {
        if(visited!.Add(location))
        {
            refusals!.Attempt(() => _ = PlaceOf(frame, location));
            ProbeChildren(frame, location);
        }
    }

    private void Probe(StepScope frame, object node)
    {
        if(visited!.Contains(node))
        {
            return;
        }

        switch(node)
        {
            case SwapExpression swap:
                refusals!.Attempt(() => InspectNode(frame, swap, () =>
                {
                    LowerSwap(frame, swap);
                    return true;
                }));
                break;

            case Expression expression when !NamesType(expression) && expression is not NamespaceReferenceExpression:
                _ = InspectExpression(frame, expression);
                break;

            case Statement statement:
                InspectStatement(frame, statement);
                break;

            default:
                ProbeChildren(frame, node);
                break;
        }
    }
}