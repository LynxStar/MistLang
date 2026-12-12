using Mist.Common.Diagnostics;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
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
        var receiver = location is InvocationExpression call && call.Signature?.Modifiers.IsRef != true ? null : ReceiverOf(location);

        return RootOf(receiver) is { } root
            ? new ReadonlyHit(ProgramAnalysisDiagnostics.ReadonlyVariableReassigned, target, root.Local.Name, "local variable")
            : null;
    }

    public static ReadonlyCall? MutableCall(Expression expression, Func<Method, bool> isReadonly)
    {
        var (method, receiver) = expression switch
        {
            InvocationExpression { Method: null, Receiver.Type: IFunctionType { IsPure: true } } => (null, null),
            InvocationExpression call => (call.Signature, InstanceOf(call)),
            IndexExpression { Slice.Method: { } slice } index => (slice, index.Receiver),
            _ => (null, null),
        };

        return MutableMember(receiver, method, isReadonly, method?.Name ?? "Invoke");
    }

    public static ReadonlyCall? MutableGetter(
        Expression expression, AccessDirection direction, Func<Property, bool> propertyIsReadonly, Func<Indexer, bool> indexerIsReadonly)
    {
        if(direction != AccessDirection.Read)
        {
            return null;
        }

        var receiver = ReceiverOf(expression);
        return expression switch
        {
            MemberAccessExpression { Member: PropertyResult { Property: { Getter: not null } property } }
                => MutableMember(receiver, property, propertyIsReadonly, property.Name),
            ExtensionPropertyAccessExpression { Property: { Getter: not null } property }
                => MutableMember(receiver, property, propertyIsReadonly, property.Name),
            IndexExpression index
                => ReadIndex(receiver, index, propertyIsReadonly, indexerIsReadonly),
            _ => null,
        };
    }

    private static ReadonlyCall? ReadIndex(
        Expression? receiver, IndexExpression index, Func<Property, bool> propertyIsReadonly, Func<Indexer, bool> indexerIsReadonly)
    {
        var count = index.FromEnd?.Count ?? index.Slice?.Count;
        var indexer = index.Indexer;
        return (count is null ? null : MutableMember(receiver, count, propertyIsReadonly, count.Name))
            ?? (indexer?.Getter is null ? null : MutableMember(receiver, indexer, indexerIsReadonly, "this[]"));
    }

    public static bool IsReadonlyPath(Expression receiver)
    {
        return RootOf(receiver) is not null;
    }

    private static ReadonlyCall? MutableMember<T>(Expression? receiver, T? member, Func<T, bool> isReadonly, string name)
        where T : class
    {
        if(receiver is null || RootOf(receiver) is not { } root || (member is not null && isReadonly(member)))
        {
            return null;
        }

        return new ReadonlyCall(ProgramAnalysisDiagnostics.ReadonlyParameterCallsMutable, name, Describe(receiver, root));
    }

    private static LocalReferenceExpression? RootOf(Expression? receiver)
    {
        var current = receiver;

        while(current is not null)
        {
            current = Operands.Unwrapped(current);
            if(current is LocalReferenceExpression local)
            {
                return local.Local is { IsReadonly: true, IsFailed: false, Parameter: null } && OwnedTypes.IsStructStorage(local.Type)
                    ? local
                    : null;
            }

            current = ReceiverOf(current);
        }

        return null;
    }

    private static Expression? ReceiverOf(Expression expression)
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

    private static bool IsIntrinsicSlice(IndexExpression index)
    {
        return index is { Indexer: null, Slice: null }
            && Indexability.IsRange(index.Index.Type)
            && StorageLocations.HoldsElements(index.Receiver.Type);
    }

    private static Expression? InstanceOf(InvocationExpression call)
    {
        return call.Method switch
        {
            { Modifiers.IsStatic: false } => Operands.ReceiverOf(call),
            null when call.ParameterTypes is not null => call.Receiver,
            _ => null,
        };
    }

    private static string Describe(Expression receiver, LocalReferenceExpression root)
    {
        var local = $"readonly local variable '{root.Local.Name}'";
        return ReferenceEquals(Operands.Unwrapped(receiver), root) ? local : $"'{Path(receiver)}', reached through {local}";
    }

    private static string Path(Expression receiver)
    {
        return Operands.Unwrapped(receiver) switch
        {
            IndexExpression slice when IsIntrinsicSlice(slice) => $"{Path(slice.Receiver)}[..]",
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