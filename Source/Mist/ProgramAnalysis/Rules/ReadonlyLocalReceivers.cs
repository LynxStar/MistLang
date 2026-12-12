using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;

namespace Mist.ProgramAnalysis.Rules;

internal readonly record struct ReadonlyCall(MistDiagnostic Diagnostic, string Member, string Receiver);

internal static partial class ReadonlyLocalReceivers
{
    public static ReadonlyHit? WriteOf(Expression expression)
    {
        return expression switch
        {
            AssignmentExpression assignment => WriteThrough(assignment.Target),
            CompoundAssignmentExpression compound => WriteThrough(compound.Target),
            _ => null,
        };
    }

    public static ReadonlyHit? WriteThrough(Expression target)
    {
        var location = Operands.Unwrapped(target);
        var receiver = location is InvocationExpression call && call.Signature?.Modifiers.IsRef != true ? null : ReadonlyReceiverPath.ReceiverOf(location);

        return RootOf(receiver) is { } root
            ? new ReadonlyHit(ProgramAnalysisDiagnostics.ReadonlyVariableReassigned, target, root.Local.Name, "local variable")
            : null;
    }

    public static ReadonlyCall? MutableCall(Expression expression, Func<Method, bool> isReadonly)
    {
        var (method, receiver) = CallOf(expression);
        return MutableMember(receiver, method, isReadonly, method?.Name ?? "Invoke");
    }

    public static ReadonlyCall? MutableParameterCall(Expression expression, Func<Method, bool> isReadonly)
    {
        var (method, receiver) = CallOf(expression);
        if(receiver is null || ReadonlyParameterReceivers.RootOf(receiver) is not { } root || (method is not null && isReadonly(method)))
        {
            return null;
        }

        var throughView = ReadonlyReceiverPath.IsView(expression) || ReadonlyReceiverPath.CrossesView(receiver);
        return throughView || (method is not null && !root.Local.Parameter!.Modifier.IsRef)
            ? new ReadonlyCall(ProgramAnalysisDiagnostics.ReadonlyParameterCallsMutable, method?.Name ?? "Invoke", ReadonlyParameterReceivers.Describe(receiver, root))
            : null;
    }

    private static (Method? Method, Expression? Receiver) CallOf(Expression expression)
    {
        return expression switch
        {
            InvocationExpression { Method: null, Receiver.Type: IFunctionType { IsPure: true } } => (null, null),
            InvocationExpression call => (call.Signature, ReadonlyReceiverPath.InstanceOf(call)),
            IndexExpression { Slice.Method: { } slice } index => (slice, index.Receiver),
            _ => (null, null),
        };
    }

    public static ReadonlyCall? MutableGetter(
        Expression expression, AccessDirection direction, Func<Property, bool> propertyIsReadonly, Func<Indexer, bool> indexerIsReadonly,
        bool includeParameterViews = false)
    {
        if(direction != AccessDirection.Read)
        {
            return null;
        }

        var receiver = ReadonlyReceiverPath.ReceiverOf(expression);
        var receiverName = DescribeReceiver(receiver, includeParameterViews, expression);

        if(receiverName is null)
        {
            return null;
        }

        return expression switch
        {
            MemberAccessExpression { Member: PropertyResult { Property: { Getter: not null } property } } when !propertyIsReadonly(property)
                => new ReadonlyCall(ProgramAnalysisDiagnostics.ReadonlyParameterCallsMutable, property.Name, receiverName),
            ExtensionPropertyAccessExpression { Property: { Getter: not null } property } when !propertyIsReadonly(property)
                => new ReadonlyCall(ProgramAnalysisDiagnostics.ReadonlyParameterCallsMutable, property.Name, receiverName),
            IndexExpression index => ReadIndex(receiverName, index, propertyIsReadonly, indexerIsReadonly),
            _ => null,
        };
    }

    private static ReadonlyCall? ReadIndex(
        string receiver, IndexExpression index, Func<Property, bool> propertyIsReadonly, Func<Indexer, bool> indexerIsReadonly)
    {
        var count = index.FromEnd?.Count ?? index.Slice?.Count;
        var name = count is not null && !propertyIsReadonly(count) ? count.Name
            : index.Indexer is { Getter: not null } indexer && !indexerIsReadonly(indexer) ? "this[]" : null;
        return name is null ? null : new ReadonlyCall(ProgramAnalysisDiagnostics.ReadonlyParameterCallsMutable, name, receiver);
    }

    private static ReadonlyCall? MutableMember<T>(
        Expression? receiver, T? member, Func<T, bool> isReadonly, string name, bool includeParameterViews = false)
        where T : class
    {
        var description = DescribeReceiver(receiver, includeParameterViews);
        if(description is null || (member is not null && isReadonly(member)))
        {
            return null;
        }

        return new ReadonlyCall(ProgramAnalysisDiagnostics.ReadonlyParameterCallsMutable, name, description);
    }

    private static string? DescribeReceiver(Expression? receiver, bool includeParameterViews, Expression? access = null)
    {
        if(receiver is null)
        {
            return null;
        }

        if(RootOf(receiver) is { } root)
        {
            return ReadonlyReceiverPath.Describe(receiver, root, "local variable");
        }

        return includeParameterViews && ReadonlyParameterReceivers.RootOf(receiver) is { } parameter
            && ((access is not null && ReadonlyReceiverPath.IsView(access)) || ReadonlyReceiverPath.CrossesView(receiver))
            ? ReadonlyParameterReceivers.Describe(receiver, parameter)
            : null;
    }

    private static LocalReferenceExpression? RootOf(Expression? receiver)
    {
        return ReadonlyReceiverPath.RootOf(receiver, IsReadonlyLocal, followValueCalls: true);
    }

    private static bool IsReadonlyLocal(LocalVariable local)
    {
        return local is { IsReadonly: true, IsFailed: false, Parameter: null }
            && (!local.IsIterationVariable || OwnedTypes.IsStructStorage(local.Type));
    }
}