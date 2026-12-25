using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Flow;

/// <summary>
/// What a call leaves its caller owing for a task it is passed by value. The task stays its caller's
/// (structured-concurrency 7.7), so the caller's scope awaits it: in full where the callee never reads it, only while it
/// runs where the callee may have seen its fault, and without its fault where a call that is still running may yet see it.
/// A callee that stores the task or returns it hands it on instead, because the new holder then owes it and may outlive
/// the caller's scope. A linear task is its callee's unless it is lent. A field or property is released in full, so one
/// whose task a callee may have read is handed on too.
/// </summary>
internal static class PassedTasks
{
    public static bool Keeps(object node, int index)
    {
        return Of(node, index) switch
        {
            HeldTask.Unread => true,
            HeldTask.Read or HeldTask.Watched => Operands.Unwrapped(ArgumentsOf(node)[index]) is LocalReferenceExpression,
            _ => false,
        };
    }

    public static HeldTask Of(object node, int index)
    {
        var held = Of(node, index, new HashSet<object>(ReferenceEqualityComparer.Instance));
        return held is HeldTask.Read && node is InvocationExpression call && TaskResult.Awaits(call.Type) ? HeldTask.Watched : held;
    }

    public static IEnumerable<(Expression Argument, HeldTask Held)> PassedBy(object node)
    {
        var arguments = ArgumentsOf(node);
        for(var i = 0; i < arguments.Count; i++)
        {
            if(Of(node, i) is (HeldTask.Unread or HeldTask.Read or HeldTask.Watched) and var held)
            {
                foreach(var leaf in Operands.Selected(arguments[i]).Where(leaf => TaskResult.IsTask(OptionalUnion.InnerType(leaf.Type) ?? leaf.Type)))
                {
                    yield return (leaf, held);
                }
            }
        }
    }

    public static IEnumerable<(Expression Argument, HeldTask Held)> PassedIn(IEnumerable<object> scope)
    {
        var nodes = scope.ToList();
        var awaited = nodes.OfType<Expression>().Select(TaskResult.Dropped).OfType<Expression>().Select(Operands.Unwrapped).ToHashSet<object>(ReferenceEqualityComparer.Instance);
        var lifted = nodes.OfType<AsyncExpression>().Where(lift => lift.IsLift).Select(lift => Operands.Unwrapped(lift.Operand)).ToHashSet<object>(ReferenceEqualityComparer.Instance);
        return nodes.SelectMany(node => PassedBy(node).Select(passed => (passed.Argument, passed.Held switch
        {
            HeldTask.Watched when awaited.Contains(node) => HeldTask.Read,
            HeldTask.Read when lifted.Contains(node) => HeldTask.Watched,
            var held => held,
        })));
    }

    public static IEnumerable<(Expression Started, HeldTask Held)> StartedIn(IEnumerable<object> scope)
    {
        return PassedIn(scope).Where(passed => IsStarted(passed.Argument));
    }

    public static IEnumerable<(Expression Started, HeldTask Held)> StartedFor(object node)
    {
        return PassedBy(node).Where(passed => IsStarted(passed.Argument));
    }

    private static bool IsStarted(Expression argument)
    {
        return argument is AsyncExpression or AsyncBlockExpression || EndedValues.IsTemporary(argument);
    }

    private static HeldTask Of(object node, int index, HashSet<object> visited)
    {
        var tasks = Operands.Selected(ArgumentsOf(node)[index]).Where(leaf => TaskResult.IsTask(OptionalUnion.InnerType(leaf.Type) ?? leaf.Type)).ToList();
        if(tasks.Count == 0)
        {
            return HeldTask.Nothing;
        }

        var isLinear = tasks.Exists(leaf => TaskHolders.HoldsValueTask(leaf.Type));
        var callee = node switch
        {
            InvocationExpression call => call.Method,
            NewExpression creation => creation.Constructor,
            _ => null,
        };
        while(callee?.SourceDeclaration is { } source)
        {
            callee = source;
        }

        if(callee is null || (ValuePack.SlotOf(callee.ParametersList, ArgumentsOf(node).Count, index) is var slot && slot >= callee.ParametersList.Count))
        {
            return isLinear ? HeldTask.Nothing : HeldTask.Read;
        }

        var parameter = callee.ParametersList[slot];
        if(isLinear || parameter.Modifier.IsRef)
        {
            return parameter.Modifier is { IsRef: false, Ownership: OwnershipKind.Borrowed or OwnershipKind.Frozen } ? HeldTask.Unread : HeldTask.Nothing;
        }

        if(callee.Body is not { } body)
        {
            return parameter.Type is TypeParameter element && callee.DeclaringType?.TypeParametersList.Contains(element) == true ? HeldTask.HandedOn : HeldTask.Read;
        }

        var held = visited.Add(parameter) ? Within(callee, body, parameter, visited) : HeldTask.Unread;
        return held is HeldTask.Unread && !IsOnlyBody(callee) ? HeldTask.Read : held;
    }

    private static HeldTask Within(Method callee, Block body, Parameter parameter, HashSet<object> visited)
    {
        var chain = callee is Constructor constructor ? ChainCalls.Of(constructor) : null;
        var nodes = (chain is null ? [] : BodyWalker.DescendantsAndSelf(chain)).Concat(BodyWalker.DescendantsAndSelf(body)).ToList();
        var passed = new HashSet<object>(ReferenceEqualityComparer.Instance);
        var held = HeldTask.Unread;
        foreach(var node in nodes)
        {
            if(Stored(node).SelectMany(Carried).Any(leaf => TaskHolders.Names(leaf, parameter)))
            {
                return HeldTask.HandedOn;
            }

            var arguments = ArgumentsOf(node);
            for(var i = 0; i < arguments.Count; i++)
            {
                if(Operands.Unwrapped(arguments[i]) is var argument && TaskHolders.Names(argument, parameter))
                {
                    _ = passed.Add(argument);
                    held = Of(node, i, visited) switch
                    {
                        HeldTask.HandedOn => HeldTask.HandedOn,
                        HeldTask.Unread => held,
                        _ => HeldTask.Read,
                    };
                    if(held is HeldTask.HandedOn)
                    {
                        return held;
                    }
                }
            }
        }

        return nodes.Exists(node => TaskHolders.Names(node, parameter) && !passed.Contains(node)) ? HeldTask.Read : held;
    }

    private static IEnumerable<Expression> Stored(object node)
    {
        return node switch
        {
            ReturnStatement { Value: { } returned } => [returned],
            LambdaExpression { Result: { } result } => [result],
            AssignmentExpression { Target: not LocalReferenceExpression { Local: { IsRef: false, Parameter: null or { Modifier.IsRef: false } } } } assignment => [assignment.Value],
            ReplaceExpression replace => [replace.Value],
            ObjectInitializerAssignment entry => [entry.Value],
            NewExpression creation => creation.Initializer.Select(entry => entry.Value),
            _ => [],
        };
    }

    private static IEnumerable<Expression> Carried(Expression value)
    {
        return Operands.SelectedPayloads(value).Select(Operands.Unwrapped).SelectMany(leaf => leaf switch
        {
            TupleLiteralExpression tuple => tuple.Elements.SelectMany(Carried),
            ArrayLiteralExpression literal => literal.Elements.SelectMany(Carried),
            _ => [leaf],
        });
    }

    private static bool IsOnlyBody(Method callee)
    {
        return callee.Modifiers.IsStatic || callee.DeclaringType is not AbstractType;
    }

    private static IReadOnlyList<Expression> ArgumentsOf(object node)
    {
        return node switch
        {
            InvocationExpression call => call.Arguments,
            NewExpression creation => creation.Arguments,
            _ => [],
        };
    }
}