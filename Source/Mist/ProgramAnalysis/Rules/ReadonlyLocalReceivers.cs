using Mist.Common.Diagnostics;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;

namespace Mist.ProgramAnalysis.Rules;

internal static class ReadonlyLocalReceivers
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
        var receiver = Operands.Unwrapped(target) switch
        {
            MemberAccessExpression { Member: FieldResult { Field.Modifiers.IsStatic: false } or PropertyResult { Property.Modifiers.IsStatic: false } } access
                => access.Receiver,
            ExtensionPropertyAccessExpression { Property.Modifiers.IsStatic: false } extension => extension.Receiver,
            IndexExpression index => index.Receiver,
            _ => null,
        };

        return RootOf(receiver) is { } root
            ? new ReadonlyHit(ProgramAnalysisDiagnostics.ReadonlyVariableReassigned, target, root.Local.Name, "local variable")
            : null;
    }

    public static (MistDiagnostic Diagnostic, Method Method, string Receiver)? MutableCall(Expression expression, Func<Method, bool> isReadonly)
    {
        var (method, receiver) = expression switch
        {
            InvocationExpression { Method: { Modifiers.IsStatic: false } called } invocation => (called, Operands.ReceiverOf(invocation)),
            IndexExpression { Slice.Method: { } slice } index => (slice, index.Receiver),
            _ => (null, null),
        };

        if(method is null || receiver is null || RootOf(receiver) is not { } root || isReadonly(method))
        {
            return null;
        }

        var local = $"readonly local variable '{root.Local.Name}'";
        var description = ReferenceEquals(receiver, root) ? local : $"'{Path(receiver)}', reached through {local}";
        return (ProgramAnalysisDiagnostics.ReadonlyParameterCallsMutable, method, description);
    }

    private static LocalReferenceExpression? RootOf(Expression? receiver)
    {
        var current = receiver;

        while(current is not null && OwnedTypes.IsStructStorage(current.Type))
        {
            switch(current)
            {
                case LocalReferenceExpression { Local: { IsReadonly: true, IsFailed: false, Parameter: null } } local:
                    return local;

                case MemberAccessExpression
                { Member: FieldResult { Field.Modifiers.IsStatic: false } or PropertyResult { Property.Modifiers: { IsStatic: false, IsRef: true } } } access:
                    current = access.Receiver;
                    break;

                case IndexExpression index when StorageLocations.NotALocation(index) is null:
                    current = index.Receiver;
                    break;

                default:
                    return null;
            }
        }

        return null;
    }

    private static string Path(Expression receiver)
    {
        return receiver switch
        {
            MemberAccessExpression access => $"{Path(access.Receiver)}.{access.MemberName}",
            IndexExpression index => $"{Path(index.Receiver)}[]",
            _ => ((LocalReferenceExpression)receiver).Local.Name,
        };
    }
}