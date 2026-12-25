using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;

namespace Mist.ProgramAnalysis.Flow;

internal enum ReceiverCarry
{
    None,
    Scope,
    Beyond,
}

/// <summary>
/// The fresh relevant receivers whose storage a declared reference, lease or stack-only value still reaches once its
/// statement ends. The declaring scope releases them, except where what reaches them is returned or stored elsewhere:
/// no scope of this body then outlasts the last read, so none may release them.
/// </summary>
internal static class CarriedReceivers
{
    public static IReadOnlyDictionary<Expression, ReceiverCarry> In(object root)
    {
        var nodes = BodyWalker.DescendantsAndSelf(root).ToList();
        var kept = nodes.OfType<LocalDeclarationStatement>().Where(Refers).ToLookup(declaration => declaration.Local, declaration => declaration.Initializer!);
        var leaving = nodes.SelectMany(Leaving).ToList();
        if(root is Expression body && RefStructs.Is(body.Type))
        {
            leaving.Add((body, null));
        }

        var left = new HashSet<LocalVariable>(ReferenceEqualityComparer.Instance);
        for(var i = 0; i < leaving.Count; i++)
        {
            var (value, target) = leaving[i];
            foreach(var named in Behind(value).OfType<LocalReferenceExpression>().Where(named => !ReferenceEquals(named.Local, target)))
            {
                if(left.Add(named.Local))
                {
                    leaving.AddRange(kept[named.Local].Select(initializer => (initializer, (LocalVariable?)null)));
                }
            }
        }

        var carried = new Dictionary<Expression, ReceiverCarry>(ReferenceEqualityComparer.Instance);
        foreach(var receiver in kept.SelectMany(initializers => initializers).SelectMany(ReceiversBehind))
        {
            carried[receiver] = ReceiverCarry.Scope;
        }

        foreach(var receiver in leaving.SelectMany(departure => ReceiversBehind(departure.Value)))
        {
            carried[receiver] = ReceiverCarry.Beyond;
        }

        return carried;
    }

    public static IEnumerable<Expression> Locations(object node)
    {
        return node switch
        {
            LocalDeclarationStatement { Local.IsRef: true, Initializer: { } aliased } => [aliased],
            ReturnStatement { IsRef: true, Value: { } returned } => [returned],
            RefRebindStatement rebind => [rebind.Source],
            InvocationExpression call => Passed(call.Arguments, call.Parameters),
            NewExpression creation => Passed(creation.Arguments, creation.Constructor?.ParametersList),
            _ => [],
        };
    }

    private static bool Refers(LocalDeclarationStatement declaration)
    {
        return declaration is { Local: var local, Initializer: { } initializer }
            && (local.IsRef || RefStructs.Is(local.Type)
                || (local.Ownership is OwnershipKind.Borrowed or OwnershipKind.Frozen && StorageLocations.NotALocation(initializer) is null));
    }

    private static IEnumerable<(Expression Value, LocalVariable? Target)> Leaving(object node)
    {
        return node switch
        {
            ReturnStatement { Value: { } returned } statement when statement.IsRef || RefStructs.Is(returned.Type) => [(returned, null)],
            LambdaExpression { Result: { } result } when RefStructs.Is(result.Type) => [(result, null)],
            RefRebindStatement rebind => [(rebind.Source, rebind.Local)],
            AssignmentExpression assignment when RefStructs.Is(assignment.Type) => [(assignment.Value, (assignment.Target as LocalReferenceExpression)?.Local)],
            _ => [],
        };
    }

    private static IEnumerable<Expression> ReceiversBehind(Expression value)
    {
        return Behind(value).SelectMany(use => LentValues.HeldReceiver(use)).Where(receiver => LocalLifetimes.IsRelevant(receiver.Type));
    }

    private static IEnumerable<Expression> Behind(Expression value)
    {
        foreach(var leaf in Operands.Selected(value))
        {
            yield return leaf;

            var receiver = leaf is InvocationExpression call ? Operands.ReceiverOf(call) : YieldedReceivers.PartOf(leaf);
            var arguments = (leaf as InvocationExpression)?.Arguments ?? (leaf as NewExpression)?.Arguments ?? [];
            foreach(var source in arguments.Where(argument => RefStructs.Is(argument.Type)).Concat(Locations(leaf)).Prepend(receiver).OfType<Expression>())
            {
                foreach(var reached in Behind(source))
                {
                    yield return reached;
                }
            }
        }
    }

    private static IEnumerable<Expression> Passed(IReadOnlyList<Expression> arguments, IReadOnlyList<Parameter>? parameters)
    {
        return parameters is null ? [] : arguments.Where((argument, i) => ValuePack.SlotOf(parameters, arguments.Count, i) is var slot && slot >= 0 && slot < parameters.Count
            && LendingConvention.PassesLocation(parameters[slot]) && StorageLocations.NotALocation(argument) is null);
    }
}