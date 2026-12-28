using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;

namespace Mist.ProgramAnalysis.Content;

internal readonly record struct CallTarget(InvocationExpression Site)
{
    public Method? Selected => Site.Method;
    public Method? Named => Selected ?? (Site.Receiver as MethodReferenceExpression)?.Method;
    public Expression? Receiver => Operands.ReceiverOf(Site);

    public static (Method? Method, Expression? Receiver) Callable(object node)
    {
        return node switch
        {
            InvocationExpression call => (call.Method, Operands.ReceiverOf(call)),
            FunctionReferenceExpression group => (group.Method, group.Receiver),
            _ => default,
        };
    }

    public static Method? Supplied(object node)
    {
        return node switch
        {
            InvocationExpression call => call.Method,
            NewExpression creation => creation.Constructor,
            ObjectInitializerAssignment entry => entry.Add,
            _ => AppliedOperator.Of(node)?.Method,
        };
    }

    public static (Method? Method, Expression? Receiver) OnHolder(Expression expression)
    {
        return expression switch
        {
            InvocationExpression { Method: null, Receiver.Type: IFunctionType { IsPure: true } } => (null, null),
            InvocationExpression call => (call.Signature, ReadonlyReceiverPath.InstanceOf(call)),
            IndexExpression index when new IndexCalls(index).Slice is { } slice => (slice, index.Receiver),
            _ => (null, null),
        };
    }

    public static Method? NamedLocal(object node)
    {
        return node switch
        {
            InvocationExpression { Receiver: MethodReferenceExpression { Method: { DeclaringType: null } callee } } => callee,
            FunctionReferenceExpression { Receiver: null, Method: { DeclaringType: null } named } => named,
            _ => null,
        };
    }

    public static (Expression Receiver, object Member, string Name)? OnCopy(Expression expression)
    {
        return expression switch
        {
            InvocationExpression { Method: { Modifiers.IsStatic: false } method } call when Operands.ReceiverOf(call) is { } receiver => (receiver, method, method.Name),
            MemberAccessExpression access when AccessorSlot.Of(access).Property is { Modifiers.IsStatic: false } property => (access.Receiver, property, property.Name),
            IndexExpression { Indexer: { } indexer } index => (index.Receiver, indexer, "this[]"),
            _ => null,
        };
    }
}