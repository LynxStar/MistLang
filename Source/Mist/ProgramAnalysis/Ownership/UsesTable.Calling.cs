using System.Collections.Immutable;
using Mist.ProgramModel;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;

namespace Mist.ProgramAnalysis.Ownership;

/// <summary>
/// "A member is called here", written once. Every row that runs a member builds its step through
/// <see cref="CallOf"/>, so what a receiver, an argument, a context read and a pending task each come to is
/// decided in one place (ownership-v3 design, "Every call reads context" and "A pending task"). It is handed a
/// declaration and a signature and never a body, and its last call is always the member's own.
/// </summary>
internal static partial class UsesTable
{
    internal readonly record struct CallReceiver(Stands Stands, object At, IMistType? Type);

    internal readonly record struct CallArgument(Expression Value, Parameter Parameter, bool WrittenRef = false);

    internal static ImmutableArray<Call> CallOf(
        object? member, MemberSignature signature, CallReceiver? receiver, IReadOnlyList<CallArgument> arguments, object at, BodyView view, Expression? source = null)
    {
        var hold = source is null ? null : HoldOf(source, view);
        var pending = source is not null && !ReferenceEquals(hold, source);
        var operands = new List<Stands>();
        var uses = new List<Use>();
        var refused = new List<RowRefusal>();

        void take((ImmutableArray<Use> Uses, RowRefusal? Refused) taken)
        {
            uses.AddRange(taken.Uses);

            if(taken.Refused is { } refusal)
            {
                refused.Add(refusal);
            }
        }

        if(receiver is { } called)
        {
            operands.Add(called.Stands);
            take(Receive(called, member, signature, pending, view));
        }

        foreach(var argument in arguments)
        {
            var stands = Operand(argument.Value, view);
            operands.Add(stands);
            take(Pass(argument, stands, member, view));
        }

        uses.AddRange(ContextArguments(signature, at, view));

        if(pending && hold is null && uses.Exists(use => OwnershipTable.Granted(use.Action) is not null))
        {
            refused.Add(new RowRefusal(RowReason.PendingTaskEscapes, at));
        }

        var yielded = source is not null && view.IsOwnedValue(source.Type);

        if(yielded && ForeignMembers.Is(member) && !ClrBoundary.OwnsResult(member, source!.Type, view.Clones))
        {
            refused.Add(new RowRefusal(RowReason.ClrResultUnproven, at));
        }

        return Takes.After(operands, new Call
        {
            Uses = [.. uses.Select(use => use.Until is null && OwnershipTable.Granted(use.Action) is not null ? use with { Until = pending ? hold : null } : use)],
            Starts = yielded ? [new Place(source!)] : [],
            Refused = [.. refused],
        });
    }

    internal static object? HoldOf(Expression source, BodyView view)
    {
        var task = view.Taker(source) is AsyncExpression lifted ? lifted : source;

        if(task is not (AsyncExpression or AsyncBlockExpression or InvocationExpression) || (task is InvocationExpression && !TaskResult.IsTask(task.Type)))
        {
            return source;
        }

        return view.Taker(task) switch
        {
            MemberAccessExpression callee when view.Taker(callee) is InvocationExpression awaited && ReferenceEquals(TaskResult.Dropped(awaited), task) => source,
            LocalDeclarationStatement declaration => declaration.Local,
            ExpressionStatement statement => BlockOf(statement, view),
            _ => null,
        };
    }

    private static Block? BlockOf(Statement statement, BodyView view)
    {
        for(var at = view.Taker(statement); at is not null; at = view.Taker(at))
        {
            if(at is Block block)
            {
                return block;
            }
        }

        return null;
    }

    private static (ImmutableArray<Use> Uses, RowRefusal? Refused) Receive(CallReceiver receiver, object? member, MemberSignature signature, bool pending, BodyView view)
    {
        var stands = receiver.Stands;

        if(stands.Places.IsEmpty || (receiver.Type is { } task && TaskResult.Awaits(task) && !view.IsOwnedValue(task)))
        {
            return ([], null);
        }

        if(stands.As == StandsAs.Copy)
        {
            if(ReturnsReference(member))
            {
                return Refuse(RowReason.PassedByRef, receiver.At);
            }

            var inPlace = receiver.Type is { } held && OwnedTypes.IsValue(OwnedTypes.Unwrapped(held));
            var action = (inPlace && !CannotChange(member, signature), inPlace && pending) switch
            {
                (true, true) => UseAction.Borrow,
                (true, false) => UseAction.Write,
                (false, true) => UseAction.LiveView,
                _ => UseAction.Read,
            };

            return (Takes.By(stands, action, receiver.At, view, role: UseRole.Receiver), null);
        }

        var level = Consumes(member, receiver.Type) ? ThisTier.Owned : signature.Level;

        return level == ThisTier.None
            ? Refuse(ForeignMembers.Is(member) ? RowReason.ClrMemberOnOwnedValue : RowReason.Shared, receiver.At)
            : (Takes.By(stands, OwnershipTable.Receiver(level), receiver.At, view, role: UseRole.Receiver), null);
    }

    private static (ImmutableArray<Use> Uses, RowRefusal? Refused) Pass(CallArgument argument, Stands stands, object? member, BodyView view)
    {
        var (value, parameter) = (argument.Value, argument.Parameter);

        if(stands.Places.IsEmpty)
        {
            return ([], null);
        }

        if(stands.As == StandsAs.Copy)
        {
            if(!parameter.Modifier.IsRef)
            {
                return ([], null);
            }

            return ReturnsReference(member)
                ? Refuse(RowReason.PassedByRef, value)
                : (Takes.By(stands, parameter.Modifier.IsReadonly ? UseAction.LiveView : UseAction.Borrow, value, view), null);
        }

        if(!ForeignMembers.Moves(value, view.Clones))
        {
            return (Takes.By(stands, parameter.Modifier is { IsRef: true, IsReadonly: false } ? UseAction.SlotBorrow : UseAction.Read, value, view), null);
        }

        var foreign = ForeignMembers.Is(member);

        if(!foreign && !OwnedTypes.IsOwnedType(parameter.Type, view.Clones))
        {
            return Refuse(RowReason.Shared, value);
        }

        var taken = ForeignMembers.Taken(parameter, member, value, view.Clones, argument.WrittenRef);

        if(Levels.OfArgument(taken) is not { } action)
        {
            return Refuse(taken is { IsRef: true, Ownership: OwnershipKind.Unrestricted } ? RowReason.PassedByRef : RowReason.Shared, value);
        }

        if(foreign && action == UseAction.Move && Operands.Selected(value).Any(leaf => ClrBoundary.Obligation(leaf.Type)))
        {
            return Refuse(RowReason.ObligationPassedToClr, value);
        }

        if(action == UseAction.SlotBorrow && (stands.As == StandsAs.Temporary || stands.Places.Contains(BodyView.ThisPlace)))
        {
            return Refuse(RowReason.NotAnOwningSlot, value);
        }

        return (Takes.By(stands, action, value, view), null);
    }

    private static (ImmutableArray<Use> Uses, RowRefusal? Refused) Refuse(RowReason reason, object at)
    {
        return ([], new RowRefusal(reason, at));
    }

    private static bool ReturnsReference(object? member)
    {
        return member is Method { Modifiers.IsRef: true } or Property { Modifiers.IsRef: true } or Indexer { Modifiers.IsRef: true };
    }

    private static bool Consumes(object? member, IMistType? receiver)
    {
        return member is Method { Name: "Drop", ParametersList.Count: 0, Modifiers.IsStatic: false } && receiver is not null
            && OwnedTypes.DisciplineOf(receiver) is SubstructuralDiscipline.Linear or SubstructuralDiscipline.Affine;
    }

    private static bool CannotChange(object? member, MemberSignature signature)
    {
        return signature.Level is ThisTier.ReadonlyRef or ThisTier.Frozen || member switch
        {
            Method method => method.Modifiers.IsReadonly || method.DeclaringType is { Modifiers.IsReadonly: true },
            Property property => property.Modifiers.IsReadonly || property.DeclaringType is { Modifiers.IsReadonly: true },
            Indexer indexer => indexer.Modifiers.IsReadonly || indexer.DeclaringType is { Modifiers.IsReadonly: true },
            _ => false,
        };
    }

    private static List<CallArgument> Arguments(IReadOnlyList<Expression> values, IReadOnlyList<Parameter>? parameters, IReadOnlyList<bool> writtenRef)
    {
        var passed = new List<CallArgument>();

        for(var index = 0; parameters is { Count: > 0 } && index < values.Count; index++)
        {
            var parameter = index < parameters.Count ? parameters[index] : parameters[^1];

            if(index < parameters.Count || parameter.IsFlattened)
            {
                passed.Add(new CallArgument(values[index], parameter, index < writtenRef.Count && writtenRef[index]));
            }
        }

        return passed;
    }

    private static (object? Member, Parameter Parameter)? SlotOf(Expression argument, BodyView view)
    {
        (Method? Member, IReadOnlyList<Expression> Values, IReadOnlyList<Parameter>? Parameters) taker = view.Taker(argument) switch
        {
            InvocationExpression call => (call.Method, call.Arguments, call.Parameters),
            NewExpression creation => (creation.Constructor, creation.Arguments, creation.Constructor?.ParametersList),
            _ => (null, [], null),
        };

        foreach(var passed in Arguments(taker.Values, taker.Parameters, []))
        {
            if(ReferenceEquals(passed.Value, argument))
            {
                return (taker.Member, passed.Parameter);
            }
        }

        return null;
    }
}