using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis;

/// <summary>
/// Which members that return by ref give a copy instead when called through a class closed with <c>unknown</c>. The
/// class is reached at run time, so its reference comes back inside an object that outlives the call: the caller cannot name
/// a type closed with <c>unknown</c>, and that object cannot hold a location the call was lent. The rules that refuse a write and
/// the emitter that chooses the copy both ask here, so no write is made to a copy.
/// </summary>
internal static class UnknownViewReferences
{
    public static string? CopyOf(Expression source)
    {
        return source switch
        {
            InvocationExpression { Receiver: MemberAccessExpression access, Method: { } method } call
                when IsReached(access.Receiver, method.DeclaringType, method.Modifiers) && IsCopied(call.Type, access.IsConditional, method.ParametersList)
                => Describe($"'{method.Name}'", access.Receiver),
            MemberAccessExpression { Member: PropertyResult { Property: var property } } access
                when IsReached(access.Receiver, property.DeclaringType, property.Modifiers) && IsCopied(access.Type, access.IsConditional, [])
                => Describe($"'{property.Name}'", access.Receiver),
            IndexExpression { Indexer: { } indexer } index
                when IsReached(index.Receiver, indexer.DeclaringType, indexer.Modifiers) && IsCopied(index.Type, isConditional: false, [])
                => Describe("the indexer", index.Receiver),
            _ => null,
        };
    }

    public static bool IsCopied(IMistType type, bool isConditional, IEnumerable<Parameter> parameters)
    {
        return isConditional || TypeParameterOccurrences.BearsUnknown(type) || parameters.Any(IsLentLocation);
    }

    public static (string Copy, string Member)? LostWrite(FlowGraphs flowGraphs, Expression expression)
    {
        return Reached(expression) is var (receiver, member, name) && OwnedTypes.IsValueHolder(receiver.Type)
            && (HeldCopy(receiver) ?? UnknownViewPlaces.CopyWritten(receiver)) is { } copy && ValueWrites.By(flowGraphs, member) ? (copy, name) : null;
    }

    /// <summary>The instance member an expression runs, and what it runs it on.</summary>
    public static (Expression Receiver, object Member, string Name)? Reached(Expression expression)
    {
        return expression switch
        {
            InvocationExpression { Method: { Modifiers.IsStatic: false } method } call when Operands.ReceiverOf(call) is { } receiver => (receiver, method, method.Name),
            MemberAccessExpression { Member: PropertyResult { Property: { Modifiers.IsStatic: false } property } } access => (access.Receiver, property, property.Name),
            IndexExpression { Indexer: { } indexer } index => (index.Receiver, indexer, "this[]"),
            _ => null,
        };
    }

    private static string? HeldCopy(Expression source)
    {
        return Operands.Unwrapped(source) switch
        {
            MemberAccessExpression { Member: FieldResult { Field.Modifiers.IsStatic: false }, Receiver: var holder } when OwnedTypes.IsValueHolder(holder.Type)
                => HeldCopy(holder) is { } copy ? $"a field of {copy}" : null,
            var place => CopyOf(place),
        };
    }

    private static bool IsReached(Expression receiver, MistType? declaring, MemberModifiers modifiers)
    {
        return modifiers is { IsRef: true, IsStatic: false, IsIntrinsic: false, IsClrProjected: false } && declaring is ClassType or AbstractType
            && DefaultSlots.ConcreteReceiver(receiver.Type) is ConstructedType { Definition: ClassType } view && UnknownViews.IsClosedWithUnknown(view);
    }

    private static bool IsLentLocation(Parameter parameter)
    {
        return LendingConvention.PassesLocation(parameter) || LendingConvention.BorrowsGenericUnion(parameter) || RefStructs.Is(parameter.Type);
    }

    public static string Describe(string member, Expression receiver)
    {
        return $"the copy that {member} gives on '{TypeDisplay.Mist(receiver.Type)}', whose storage is reached only by narrowing the receiver to a concrete type";
    }
}