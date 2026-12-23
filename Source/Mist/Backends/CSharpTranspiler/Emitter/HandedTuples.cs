using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

/// <summary>
/// The tuples a program hands to a member typed by its class's own parameters, with the receiver that reaches it. The runtime
/// binder types such a member with the closing its object was made with, so a tuple that object answered already has the
/// type, where one rebuilt as its caller spells it does not. A receiver C# types itself takes the caller's spelling.
/// </summary>
internal static class HandedTuples
{
    [ThreadStatic]
    private static Dictionary<Expression, Expression>? current;

    public static IDisposable Enter(IEnumerable<object> nodes)
    {
        var enclosing = current;
        current = new Dictionary<Expression, Expression>(ReferenceEqualityComparer.Instance);

        foreach(var node in nodes)
        {
            switch(node)
            {
                case InvocationExpression { Method: { } method } call when Operands.ReceiverOf(call) is { } receiver:
                    Hand(call.Arguments, method.ParametersList.ConvertAll(parameter => parameter.Type), i => ValuePack.SlotOf(method.ParametersList, call.Arguments.Count, i), receiver);
                    break;
                case InvocationExpression { Method: null } call when Declared(call.Receiver) is { } declared && BodyEmitter.Unaliased(declared) is IFunctionType function:
                    Hand(call.Arguments, function.ParameterTypes, i => i, call.Receiver);
                    break;
                case IndexExpression { Indexer: { } indexer } index:
                    Hand(index.Index, indexer.ParametersList[0].Type, index.Receiver);
                    break;
                case AssignmentExpression assignment when ReceiverOf(assignment.Target) is { } receiver:
                    Hand(assignment.Value, Declared(assignment.Target), receiver);
                    break;
            }
        }

        return new Scope(enclosing);
    }

    public static bool IsHandedWhole(Expression value)
    {
        return current is not null && current.TryGetValue(value, out var receiver) && DynamicOperands.Is(receiver);
    }

    private static void Hand(IReadOnlyList<Expression> values, IReadOnlyList<IMistType> written, Func<int, int> slotOf, Expression receiver)
    {
        foreach(var (i, value) in values.Index())
        {
            Hand(value, written.ElementAtOrDefault(slotOf(i)), receiver);
        }
    }

    private static void Hand(Expression value, IMistType? written, Expression receiver)
    {
        if(written is null || !TypeParameterReach.Carried(written).Any(parameter => TypeParameterReach.Declared(parameter).DeclaringType is MemberType))
        {
            return;
        }

        foreach(var part in Parts(value))
        {
            current![part] = receiver;
        }
    }

    private static IEnumerable<Expression> Parts(Expression value)
    {
        return (value switch
        {
            SwitchExpression choice => choice.Arms.SelectMany(arm => Parts(arm.Result)),
            CoalesceExpression coalesce => Parts(coalesce.Left).Concat(Parts(coalesce.Right)),
            _ when Operands.Unwrapped(value) is var inner && !ReferenceEquals(inner, value) => Parts(inner),
            _ => [],
        }).Prepend(value);
    }

    private static Expression? ReceiverOf(Expression target)
    {
        return target switch
        {
            MemberAccessExpression access => access.Receiver,
            IndexExpression index => index.Receiver,
            _ => null,
        };
    }

    private static IMistType? Declared(Expression expression)
    {
        return expression switch
        {
            MemberAccessExpression { Member: FieldResult { Field: { } field } } => field.Type,
            MemberAccessExpression { Member: PropertyResult { Property: { } property } } => property.Type,
            IndexExpression { Indexer: { } indexer } => indexer.Type,
            InvocationExpression { Method: { } method } => method.ReturnType,
            _ => null,
        };
    }

    private sealed class Scope(Dictionary<Expression, Expression>? enclosing) : IDisposable
    {
        public void Dispose()
        {
            current = enclosing;
        }
    }
}