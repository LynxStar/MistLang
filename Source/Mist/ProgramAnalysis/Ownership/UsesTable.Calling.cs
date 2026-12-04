using System.Collections.Immutable;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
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
    internal readonly record struct CallReceiver(Stands Stands, object At, IMistType? Type)
    {
        public CallReceiver Again()
        {
            return this with { Stands = Stands with { First = [] } };
        }
    }

    internal readonly record struct CallArgument(Expression Value, Parameter Parameter, bool WrittenRef = false)
    {
        public Stands? Evaluated { get; init; }

        public bool IsSetterValue { get; init; }
    }

    private static CallArgument SetterValue(Expression value, IMistType type)
    {
        return new CallArgument(value, new Parameter("value", type)) { IsSetterValue = true };
    }

    internal readonly record struct CallResult(object Root, IMistType Type);

    internal static ImmutableArray<Call> CallOf(
        object? member, MemberSignature signature, CallReceiver? receiver, IReadOnlyList<CallArgument> arguments, object at, BodyView view,
        CallResult? result = null, ImmutableArray<object> releases = default)
    {
        var source = result?.Root as Expression;
        var hold = source is null ? null : HoldOf(source, view);
        var pending = source is not null && !ReferenceEquals(hold, source) && view.Taker(source) is not AsyncExpression { IsLift: true };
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
            var stands = argument.Evaluated ?? Operand(argument.Value, view);
            operands.Add(stands);
            take(Pass(argument, stands, member, view));
        }

        uses.AddRange(ContextArguments(ReadAt(signature, member, at), at, view, member));

        if(pending && hold is null && uses.FindIndex(use => OwnershipTable.Granted(use.Action) is not null) is var lent and >= 0)
        {
            refused.Add(new RowRefusal(RowReason.PendingTaskEscapes, at, Lending.By(uses[lent])));
        }

        var yielded = result is { } made && view.IsOwnedValue(made.Type) ? made : (CallResult?)null;

        if(yielded is { } owned && ForeignMembers.Is(member) && !ForeignMembers.SuppliesContract(member as Method) && !ClrBoundary.OwnsResult(member, owned.Type, view.Clones))
        {
            refused.Add(new RowRefusal(RowReason.ClrResultUnproven, at, member));
        }

        return Takes.After(operands, new Call
        {
            Releases = releases.IsDefault ? [] : releases,
            Uses = [.. uses.Select(use => use.Until is null && OwnershipTable.Granted(use.Action) is not null ? use with { Until = pending ? hold : null } : use)],
            Starts = yielded is { Root: var root } ? [new Place(root)] : [],
            Refused = [.. refused],
        });
    }

    internal static ImmutableArray<Call> Counted(
        CallReceiver? receiver, Property? count, object? member, IReadOnlyList<CallArgument> arguments, object at, BodyView view, CallResult? result = null)
    {
        var counted = count is null ? [] : CallOf(count, view.Signatures.OfGetter(count), receiver, [], at, view);

        if(member is null)
        {
            return counted;
        }

        var signature = member is Method ? view.Signatures.Of(member) : view.Signatures.OfGetter(member);

        return [.. counted, .. CallOf(member, signature, count is null ? receiver : receiver?.Again(), arguments, at, view, result)];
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

    internal static bool BindsPendingTask(LocalVariable local, BodyView view)
    {
        return Lender(local, view) is not null;
    }

    private static Lending? Lender(LocalVariable local, BodyView view)
    {
        var bound = (view.DeclarationOf(local) as LocalDeclarationStatement)?.Initializer;
        IEnumerable<Expression> tasks = bound switch
        {
            AsyncExpression lifted => [lifted.Operand, lifted],
            InvocationExpression or AsyncBlockExpression => [bound],
            _ => [],
        };

        return tasks.SelectMany(task => Of(Ran(task), view)).SelectMany(made => made.Uses).Where(use => ReferenceEquals(use.Until, local)).Select(use => (Lending?)Lending.By(use)).FirstOrDefault();
    }

    private static FlowStep Ran(Expression node)
    {
        return new FlowStep(node is NewExpression { Initializer.Count: > 0 } ? FlowStepKind.Run : FlowStepKind.Evaluate, node);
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
                return Refuse(RowReason.RefResultOutlivesFieldGrant, receiver.At, member);
            }

            if(!RunsInPlace(receiver.Type))
            {
                return ([], null);
            }

            return (For(Takes.Location(stands, RunOn(!CannotChange(member, signature), pending), receiver.At, view, role: UseRole.Receiver), member), null);
        }

        var level = Consumes(member, receiver.Type) ? ThisTier.Owned : signature.Level;

        return level == ThisTier.None
            ? Refuse(ForeignMembers.Is(member) ? RowReason.ClrMemberOnOwnedValue : RowReason.Shared, receiver.At, member)
            : (For(Takes.By(stands, OwnershipTable.Receiver(level), receiver.At, view, role: UseRole.Receiver), member), null);
    }

    private static UseAction RunOn(bool changes, bool pending)
    {
        return (changes, pending) switch
        {
            (true, true) => UseAction.Borrow,
            (true, false) => UseAction.Write,
            (false, true) => UseAction.LiveView,
            _ => UseAction.Read,
        };
    }

    private static (ImmutableArray<Use> Uses, RowRefusal? Refused) Pass(CallArgument argument, Stands stands, object? member, BodyView view)
    {
        var (value, parameter) = (argument.Value, argument.Parameter);

        if(parameter.Modifier.IsRef && LenderOf(value, view) is { } lender)
        {
            return Refuse(RowReason.PendingTaskEscapes, value, lender);
        }

        if(stands.As == StandsAs.Copy)
        {
            if(!parameter.Modifier.IsRef || stands.Places.IsEmpty)
            {
                return ([], null);
            }

            return ReturnsReference(member)
                ? Refuse(RowReason.RefResultOutlivesFieldGrant, value, member)
                : (For(Takes.Location(stands, parameter.Modifier.IsReadonly ? UseAction.LiveView : UseAction.Borrow, value, view), parameter), null);
        }

        if(stands.Places.IsEmpty)
        {
            return ([], null);
        }

        if(!ForeignMembers.Moves(value, view.Clones))
        {
            return (For(Takes.By(stands, parameter.Modifier is { IsRef: true, IsReadonly: false } ? UseAction.SlotBorrow : UseAction.Read, value, view), parameter), null);
        }

        var foreign = ForeignMembers.Is(member);

        if(!foreign && argument.IsSetterValue)
        {
            return Refuse(RowReason.Shared, value, new SetterInput(member!));
        }

        if(!foreign && !OwnedTypes.IsOwnedType(parameter.Type, view.Clones))
        {
            return Refuse(RowReason.Shared, value, parameter);
        }

        var taken = ForeignMembers.Taken(parameter, member, value, view.Clones, argument.WrittenRef);

        if(Levels.OfArgument(taken) is not { } action)
        {
            return Refuse(taken is { IsRef: true, Ownership: OwnershipKind.Unrestricted } ? RowReason.PassedByRef : RowReason.Shared, value, parameter);
        }

        if(foreign && action == UseAction.Move && Operands.Selected(value).Any(leaf => ClrBoundary.Obligation(leaf.Type)))
        {
            return Refuse(RowReason.ObligationPassedToClr, value, new Passed(member, parameter));
        }

        if(action == UseAction.SlotBorrow && (stands.As == StandsAs.Temporary || stands.Places.Contains(BodyView.ThisPlace)))
        {
            return Refuse(RowReason.NotAnOwningSlot, value, parameter);
        }

        return (For(Takes.By(stands, action, value, view), parameter), null);
    }

    private static (ImmutableArray<Use> Uses, RowRefusal? Refused) Refuse(RowReason reason, object at, object? subject)
    {
        return ([], new RowRefusal(reason, at, subject));
    }

    private static ImmutableArray<Use> For(ImmutableArray<Use> uses, object? made)
    {
        return [.. uses.Select(use => use with { For = made })];
    }

    private static bool ReturnsReference(object? member)
    {
        return member is Method { Modifiers.IsRef: true } or Property { Modifiers.IsRef: true } or Indexer { Modifiers.IsRef: true };
    }

    private static bool Consumes(object? member, IMistType? receiver)
    {
        return member is Method called && OwnedTypes.IsDrop(called) && receiver is not null
            && OwnedTypes.DisciplineOf(receiver) is SubstructuralDiscipline.Linear or SubstructuralDiscipline.Affine;
    }

    private static bool CannotChange(object? member, MemberSignature signature)
    {
        return signature.Readonly || signature.Level is ThisTier.ReadonlyRef or ThisTier.Frozen || member switch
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
            if(ValuePack.SlotOf(parameters, values.Count, index) is var slot && slot >= 0 && slot < parameters.Count)
            {
                passed.Add(new CallArgument(values[index], parameters[slot], index < writtenRef.Count && writtenRef[index]));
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