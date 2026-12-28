using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;

namespace Mist.ProgramAnalysis.Content;

internal static class ReadonlyReceiverPath
{
    /// <summary>
    /// A coalesce or a switch expression yields one of its operands unchanged, so a path runs through each
    /// operand it may select (<see cref="Operands.Selected"/>).
    /// </summary>
    public static (LocalReferenceExpression Root, bool CrossesViewOrCall)? PathOf(Expression? receiver, Func<LocalVariable, bool> isRoot)
    {
        return receiver is null ? null : PathOf(receiver, isRoot, crossesViewOrCall: false);
    }

    private static (LocalReferenceExpression Root, bool CrossesViewOrCall)? PathOf(Expression receiver, Func<LocalVariable, bool> isRoot, bool crossesViewOrCall)
    {
        foreach(var current in Operands.Selected(receiver))
        {
            if(current is LocalReferenceExpression local)
            {
                if(isRoot(local.Local))
                {
                    return (local, crossesViewOrCall);
                }
            }
            else if(ReceiverOf(current) is { } next
                && PathOf(next, isRoot, crossesViewOrCall || current is InvocationExpression || IsView(current)) is { } found)
            {
                return found;
            }
        }

        return null;
    }

    public static Expression? ReceiverOf(Expression expression)
    {
        var place = SourcePlace.Of(expression);
        return place switch
        {
            { Field.Modifiers.IsStatic: false } or { Property.Modifiers.IsStatic: false } or { Extension.Modifiers.IsStatic: false }
                or { Index: not null } => place.Receiver,
            { Call: { } call } => InstanceOf(call),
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
        var place = SourcePlace.Of(expression);
        return place.Index is not null || (place.ReturnsRef && (place.Call is not null || place.Receiver is not null));
    }

    public static bool IsReference(Expression expression)
    {
        return SourcePlace.Of(expression).ReturnsRef;
    }

    public static string Describe(Expression receiver, LocalReferenceExpression root, string kind)
    {
        var name = $"readonly {kind} '{root.Local.Name}'";
        return ReferenceEquals(Toward(receiver, root), root) ? name : $"'{Path(receiver, root)}', reached through {name}";
    }

    private static Expression Toward(Expression receiver, LocalReferenceExpression root)
    {
        return Operands.Selected(receiver).FirstOrDefault(selected => Reaches(selected, root)) ?? Operands.Unwrapped(receiver);
    }

    private static bool Reaches(Expression selected, LocalReferenceExpression root)
    {
        return ReferenceEquals(selected, root) || (ReceiverOf(selected) is { } next && Operands.Selected(next).Any(inner => Reaches(inner, root)));
    }

    private static string Path(Expression receiver, LocalReferenceExpression root)
    {
        return Toward(receiver, root) switch
        {
            IndexExpression { Indexer: null, Slice: null } slice
                when Indexability.IsRange(slice.Index.Type) && StorageLocations.HoldsElements(slice.Receiver.Type) => $"{Path(slice.Receiver, root)}[..]",
            MemberAccessExpression access => $"{Path(access.Receiver, root)}.{access.MemberName}",
            ExtensionPropertyAccessExpression extension => $"{Path(extension.Receiver, root)}.{extension.Property.Name}",
            IndexExpression index => $"{Path(index.Receiver, root)}[]",
            InvocationExpression { Method: { } method } call when InstanceOf(call) is { } instance => $"{Path(instance, root)}.{method.Name}()",
            InvocationExpression call => $"{Path(call.Receiver, root)}()",
            LocalReferenceExpression local => local.Local.Name,
            _ => throw new InvalidOperationException(),
        };
    }
}