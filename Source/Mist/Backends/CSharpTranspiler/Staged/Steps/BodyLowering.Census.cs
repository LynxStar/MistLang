using Mist.Backends.CSharpTranspiler.Staged.Data;
using Mist.Backends.CSharpTranspiler.Staged.Facts;
using Mist.Backends.CSharpTranspiler.Staged.Requests;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Statements;

namespace Mist.Backends.CSharpTranspiler.Staged.Steps;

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

    private T InspectNode<T>(object node, Func<T> lower)
    {
        _ = visited!.Add(node);
        try
        {
            return lower();
        }
        catch(UnsupportedConstructException exception)
        {
            refusals!.Add(exception.Message);
            ProbeChildren(node);
            throw;
        }
    }

    private Operation InspectExpression(Expression expression)
    {
        try
        {
            return InspectNode(expression, () => LowerValue(expression));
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

    private void InspectStatement(Statement statement)
    {
        refusals!.Attempt(() => InspectNode(statement, () =>
        {
            LowerStatement(statement);
            return true;
        }));
    }

    private void ProbeChildren(object node)
    {
        foreach(var child in ProgramFacts.Children(node))
        {
            if(node is InvocationExpression invocation && ReferenceEquals(child, invocation.Receiver)
                && invocation.Method is not null)
            {
                if(child is MemberAccessExpression access)
                {
                    ProbeChildren(access);
                }

                continue;
            }

            if(node is MemberAccessExpression member && ReferenceEquals(child, member.Receiver) && NamesType(member.Receiver))
            {
                continue;
            }

            if(IsLocation(node, child) && child is Expression location)
            {
                ProbeLocation(location);
                continue;
            }

            Probe(child);
        }
    }

    private static bool IsLocation(object parent, object child)
    {
        return parent switch
        {
            AssignmentExpression assignment => ReferenceEquals(assignment.Target, child),
            CompoundAssignmentExpression compound => ReferenceEquals(compound.Target, child),
            ReplaceExpression replace => ReferenceEquals(replace.Slot, child),
            SwapExpression => true,
            RefRebindStatement rebind => ReferenceEquals(rebind.Target, child),
            _ => false,
        };
    }

    private void ProbeLocation(Expression location)
    {
        if(visited!.Add(location))
        {
            refusals!.Attempt(() => _ = PlaceOf(location));
            ProbeChildren(location);
        }
    }

    private void Probe(object node)
    {
        if(visited!.Contains(node))
        {
            return;
        }

        switch(node)
        {
            case SwapExpression swap:
                refusals!.Attempt(() => InspectNode(swap, () =>
                {
                    LowerSwap(swap);
                    return true;
                }));
                break;

            case Expression expression when !NamesType(expression) && expression is not NamespaceReferenceExpression:
                _ = InspectExpression(expression);
                break;

            case Statement statement:
                InspectStatement(statement);
                break;

            default:
                ProbeChildren(node);
                break;
        }
    }
}