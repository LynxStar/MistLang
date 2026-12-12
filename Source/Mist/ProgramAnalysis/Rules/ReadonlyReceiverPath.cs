using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Rules;

internal static class ReadonlyReceiverPath
{
    public static LocalReferenceExpression? RootOf(Expression? receiver, Func<LocalVariable, bool> isRoot, bool followValueCalls)
    {
        while(receiver is not null)
        {
            var current = Operands.Unwrapped(receiver);
            if(current is LocalReferenceExpression local)
            {
                return isRoot(local.Local) ? local : null;
            }

            receiver = ReceiverOf(current, followValueCalls);
        }

        return null;
    }

    public static Expression? ReceiverOf(Expression expression, bool followValueCalls = true)
    {
        return expression switch
        {
            MemberAccessExpression { Member: FieldResult { Field.Modifiers.IsStatic: false } or PropertyResult { Property.Modifiers.IsStatic: false } } access
                => access.Receiver,
            ExtensionPropertyAccessExpression { Property.Modifiers.IsStatic: false } extension => extension.Receiver,
            IndexExpression index => index.Receiver,
            InvocationExpression call when followValueCalls || IsView(call) => InstanceOf(call),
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

    public static bool CrossesView(Expression receiver)
    {
        for(var next = receiver; next is not null; next = ReceiverOf(Operands.Unwrapped(next), followValueCalls: false))
        {
            if(IsView(Operands.Unwrapped(next)))
            {
                return true;
            }
        }

        return false;
    }

    public static bool IsView(Expression expression)
    {
        return expression switch
        {
            IndexExpression or InvocationExpression { Signature.Modifiers.IsRef: true } => true,
            MemberAccessExpression { Member: PropertyResult { Property.Modifiers.IsRef: true } } => true,
            InvocationExpression { Method.Name: "Slice" } call when InstanceOf(call) is { } instance
                && Requirement.Unrefined(instance.Type) is ConstructedType { Definition.FullyQualifiedName: var name }
                => name == WellKnownTypes.Span.FullyQualifiedName || name == WellKnownTypes.ReadOnlySpan.FullyQualifiedName,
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