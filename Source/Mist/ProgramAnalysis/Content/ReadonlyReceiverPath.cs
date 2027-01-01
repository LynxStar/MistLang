using System.Collections.Immutable;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;

namespace Mist.ProgramAnalysis.Content;

internal readonly record struct ReadonlyReceiverPath(LocalReferenceExpression Root, bool CrossesViewOrCall, ImmutableStack<Expression> Steps)
{
    /// <summary>
    /// A coalesce or a switch expression yields one of its operands unchanged, so a path runs through each
    /// operand it may select (<see cref="Operands.Selected"/>).
    /// </summary>
    public static ReadonlyReceiverPath? PathOf(Expression? receiver, Func<LocalVariable, bool> isRoot)
    {
        if(receiver is null)
        {
            return null;
        }

        foreach(var current in Operands.Selected(receiver))
        {
            if(current is LocalReferenceExpression local)
            {
                if(isRoot(local.Local))
                {
                    return new(local, false, ImmutableStack<Expression>.Empty);
                }
            }
            else if(ReceiverOf(current) is { } next && PathOf(next, isRoot) is { } found)
            {
                return new(found.Root, found.CrossesViewOrCall || current is InvocationExpression || IsView(current), found.Steps.Push(current));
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

    public string Describe(string kind)
    {
        var name = $"readonly {kind} '{Root.Local.Name}'";
        if(Steps.IsEmpty)
        {
            return name;
        }

        var path = Root.Local.Name + string.Concat(Steps.Reverse().Select(Suffix));
        return $"'{path}', reached through {name}";
    }

    private static string Suffix(Expression step)
    {
        return step switch
        {
            IndexExpression { Indexer: null, Slice: null } slice
                when Indexability.IsRange(slice.Index.Type) && StorageLocations.HoldsElements(slice.Receiver.Type) => "[..]",
            MemberAccessExpression access => $".{access.MemberName}",
            ExtensionPropertyAccessExpression extension => $".{extension.Property.Name}",
            IndexExpression => "[]",
            InvocationExpression { Method: { } method } => $".{method.Name}()",
            InvocationExpression => "()",
            _ => throw new InvalidOperationException(),
        };
    }
}