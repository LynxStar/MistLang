using Mist.ProgramModel;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;

namespace Mist.ProgramAnalysis.Flow;

/// <summary>
/// A relevant value may be aliased, so a use of a fresh one can answer with the value itself or a relevant part of it.
/// Whoever takes that answer owes its release, and ending the receiver with the statement would end it under them.
/// </summary>
internal static class YieldedReceivers
{
    public static bool Yields(Expression use, Expression receiver)
    {
        return LocalLifetimes.IsRelevant(receiver.Type) && use switch
        {
            InvocationExpression { Method: { } method } => HandsBack(method, []),
            MemberAccessExpression or IndexExpression => LocalLifetimes.IsRelevant(use.Type),
            _ => false,
        };
    }

    public static Expression Origin(Expression receiver)
    {
        var origin = receiver;
        while(Operands.Unwrapped(origin) is var part && PartOf(part) is { } whole && Yields(part, whole))
        {
            origin = whole;
        }

        return origin;
    }

    private static Expression? PartOf(Expression part)
    {
        return part switch
        {
            MemberAccessExpression { Member: FieldResult { Field.Modifiers.IsStatic: false } or PropertyResult { Property.Modifiers.IsStatic: false } } read => read.Receiver,
            IndexExpression element => element.Receiver,
            _ => null,
        };
    }

    private static bool HandsBack(Method method, HashSet<Method> asked)
    {
        return LocalLifetimes.IsRelevant(TaskResult.Of(method.ReturnType) ?? method.ReturnType) && asked.Add(method)
            && (method.Body is not { } body || PurityJudge.ScopeNodes(body).OfType<ReturnStatement>().Select(returned => returned.Value).OfType<Expression>()
                .SelectMany(value => Operands.Selected(LocalLifetimes.Peeled(value))).Any(leaf => IsReached(LocalLifetimes.Peeled(leaf), asked)));
    }

    private static bool IsReached(Expression value, HashSet<Method> asked)
    {
        return Operands.Unwrapped(value) switch
        {
            ThisExpression or FieldReferenceExpression { Field.Modifiers.IsStatic: false } or LocalReferenceExpression { Local.IsReceiver: true } => true,
            InvocationExpression { Method: { } method } call => Operands.ReceiverOf(call) is { } receiver && IsReached(receiver, asked) && HandsBack(method, asked),
            var part => PartOf(part) is { } whole && IsReached(whole, asked),
        };
    }
}