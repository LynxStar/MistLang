using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;

namespace Mist.ProgramAnalysis.Rules;

internal static class ReadonlyReceiverPath
{
    public static (LocalReferenceExpression Root, bool CrossesViewOrCall)? PathOf(Expression? receiver, Func<LocalVariable, bool> isRoot)
    {
        var crossesViewOrCall = false;
        while(receiver is not null)
        {
            var current = Operands.Unwrapped(receiver);
            if(current is LocalReferenceExpression local)
            {
                return isRoot(local.Local) ? (local, crossesViewOrCall) : null;
            }

            crossesViewOrCall |= current is InvocationExpression || IsView(current);
            receiver = ReceiverOf(current);
        }

        return null;
    }

    public static Expression? ReceiverOf(Expression expression)
    {
        return expression switch
        {
            MemberAccessExpression { Member: FieldResult { Field.Modifiers.IsStatic: false } or PropertyResult { Property.Modifiers.IsStatic: false } } access
                => access.Receiver,
            ExtensionPropertyAccessExpression { Property.Modifiers.IsStatic: false } extension => extension.Receiver,
            IndexExpression index => index.Receiver,
            InvocationExpression call => InstanceOf(call),
            _ => null,
        };
    }

    public static Expression? InstanceOf(InvocationExpression call)
    {
        return call.Method switch
        {
            { Modifiers.IsStatic: false } => Operands.ReceiverOf(call),
            null when call.ParameterTypes is not null => call.Receiver,
            _ => null,
        };
    }

    public static bool IsView(Expression expression)
    {
        return expression switch
        {
            IndexExpression or InvocationExpression { Signature.Modifiers.IsRef: true } => true,
            MemberAccessExpression { Member: PropertyResult { Property.Modifiers.IsRef: true } } => true,
            _ => false,
        };
    }

    public static string Describe(Expression receiver, LocalReferenceExpression root, string kind)
    {
        var name = $"readonly {kind} '{root.Local.Name}'";
        return ReferenceEquals(Operands.Unwrapped(receiver), root) ? name : $"'{Path(receiver)}', reached through {name}";
    }

    private static string Path(Expression receiver)
    {
        return Operands.Unwrapped(receiver) switch
        {
            IndexExpression { Indexer: null, Slice: null } slice
                when Indexability.IsRange(slice.Index.Type) && StorageLocations.HoldsElements(slice.Receiver.Type) => $"{Path(slice.Receiver)}[..]",
            MemberAccessExpression access => $"{Path(access.Receiver)}.{access.MemberName}",
            ExtensionPropertyAccessExpression extension => $"{Path(extension.Receiver)}.{extension.Property.Name}",
            IndexExpression index => $"{Path(index.Receiver)}[]",
            InvocationExpression { Method: { } method } call when InstanceOf(call) is { } instance => $"{Path(instance)}.{method.Name}()",
            InvocationExpression call => $"{Path(call.Receiver)}()",
            LocalReferenceExpression local => local.Local.Name,
            _ => throw new InvalidOperationException(),
        };
    }
}