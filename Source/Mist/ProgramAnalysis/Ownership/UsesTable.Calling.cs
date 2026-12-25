using System.Collections.Immutable;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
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
    internal readonly record struct CallReceiver(Stands Stands, object At, IMistType? Type, IMistType? BoundType = null)
    {
        public CallReceiver Again()
        {
            return this with { Stands = Stands with { First = [] } };
        }
    }

    internal readonly record struct CallArgument(Expression Value, Parameter Parameter, bool WrittenRef = false, IMistType? ReportType = null)
    {
        public Stands? Evaluated { get; init; }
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

        (Place Source, Place Destination, object At)? forward = null;
        var returnedLoan = member is Method method ? (method.SourceDeclaration ?? method).ReturnedLoanParameter : null;
        for(var i = 0; i < arguments.Count; i++)
        {
            var argument = arguments[i];
            var stands = argument.Evaluated ?? Operand(argument.Value, view);
            operands.Add(stands);
            var passed = Pass(argument, stands, member, view);
            if(argument.Parameter.IsRetainedByReceiver && passed.Refused is null)
            {
                if(argument.Parameter.RetainedOwnership == OwnershipKind.Owned)
                {
                    var target = member is Constructor && result is { } created
                        ? new RetainedDestination(created.Root, _ => true)
                        : receiver?.Stands.Places is [var place] && signature.Level != ThisTier.Owned ? Destination(place, view) : null;
                    passed = ([.. passed.Uses.Select(input => input with { Destination = target })], null);
                }
                else if(member is Constructor && result is { } constructed && passed.Uses is [var use] && OwnershipTable.Granted(use.Action) is not null)
                {
                    var grant = Levels.OfArgument(ParameterModifier.ForQualification(argument.Parameter.RetainedOwnership))!.Value;
                    passed = ([use with { Until = new RetainedBy(new Place(constructed.Root), OwnershipTable.Granted(grant)!.Value) }], null);
                }
                else
                {
                    passed = RetainedArgument(receiver, argument, passed.Uses, signature.Level, view);
                }
            }

            if(i == returnedLoan && member is Method { ReturnsWholeLoan: true } && passed.Refused is null)
            {
                if(passed.Uses is [{ Action: UseAction.Borrow } lending] && result?.Root is Expression expression
                    && view.Taker(expression) is LocalDeclarationStatement { Local: var binding }
                    && view.TierOf(binding) == Holder.Borrowed)
                {
                    forward = (lending.Place, new Place(binding), at);
                }
                else
                {
                    passed = Refuse(RowReason.RetainedArrayLease, argument.Value, "a returned whole-value loan requires a borrowed binding");
                }
            }
            else if(i == returnedLoan && passed.Refused is null)
            {
                passed = result is { } produced && passed.Uses is [var use] && OwnershipTable.Granted(use.Action) is { } tier
                    ? ((ImmutableArray<Use> Uses, RowRefusal? Refused))([use with { Until = new RetainedBy(new Place(produced.Root), tier) }], null)
                    : Refuse(RowReason.RetainedArrayLease, argument.Value, "the result requires a trackable loan");
            }

            take(passed);
        }

        uses.AddRange(ContextArguments(ReadAt(signature, member, at), at, view, member));

        if(source is not null && pending && hold is null && uses.FindIndex(use => OwnershipTable.Granted(use.Action) is not null) is var lent and >= 0)
        {
            refused.Add(EscapingTask(at, Lending.By(uses[lent]), EscapingThrough(source, view)));
        }

        var yielded = member is not Method { ReturnsWholeLoan: true } && result is { } made && view.IsOwnedValue(made.Type) ? made : (CallResult?)null;

        if(yielded is { } owned && ForeignMembers.Is(member) && !ForeignMembers.SuppliesContract(member as Method) && !ClrBoundary.OwnsResult(member, owned.Type, view.Clones))
        {
            refused.Add(new RowRefusal(RowReason.ClrResultUnproven, at, member, owned.Type));
        }

        return Takes.After(operands, new Call
        {
            Releases = releases.IsDefault ? [] : releases,
            Uses = [.. uses.Select(use => use.Until is null && OwnershipTable.Granted(use.Action) is not null ? use with { Until = pending ? hold : null } : use)],
            Starts = yielded is { Root: var root } ? [new Place(root)] : [],
            MayCarryFrom = yielded is not null && returnedLoan is null
                ? [.. uses.Where(use => use.Action == UseAction.Borrow && use.Until is null).Select(use => use.Place)]
                : [],
            ForwardLoan = forward,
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
                return ([], new RowRefusal(RowReason.RefResultOutlivesFieldGrant, receiver.At, member, ValueName: ReportOperand.Name(receiver.At)));
            }

            if(!RunsInPlace(receiver.Type))
            {
                return ([], null);
            }

            var action = receiver.Type is { } type && LentInPlace(type, stands, view) && signature.Level is not (ThisTier.None or ThisTier.Owned)
                ? OwnershipTable.Receiver(signature.Level)
                : RunOn(!CannotChange(member, signature), pending);
            return (For(Takes.Location(stands, action, receiver.At, view, role: UseRole.Receiver), member), null);
        }

        var level = Consumes(member, receiver.Type) ? ThisTier.Owned : signature.Level;

        if(level != ThisTier.None)
        {
            var uses = For(Takes.By(stands, OwnershipTable.Receiver(level), receiver.At, view, role: UseRole.Receiver), member);
            if(level == ThisTier.Owned && member is Method drop && Consumes(drop, receiver.Type) && OptionalUnion.IsVoid(drop.ReturnType))
            {
                uses = [.. uses.Select(use => use with { EndsRetention = true })];
            }

            return (uses, null);
        }

        var target = member switch
        {
            Method method => method.DeclaringBlock?.ResolvedReceiverType ?? method.DeclaringType,
            Property property => property.DeclaringBlock?.ResolvedReceiverType ?? property.DeclaringType,
            Indexer indexer => indexer.DeclaringType,
            _ => null,
        };

        var name = stands.Places is [var place] && place == BodyView.ThisPlace ? "this" : ReportOperand.Name(receiver.At);

        var offered = receiver.BoundType ?? receiver.Type;

        return ForeignMembers.Is(member)
            ? ([], new RowRefusal(RowReason.ClrMemberOnOwnedValue, receiver.At, member, offered, ValueName: name))
            : ([], new RowRefusal(RowReason.Shared, receiver.At, member, offered, target ?? offered, name));
    }

    private static bool LendsComposite(Parameter parameter)
    {
        return LocalTiers.Composite(parameter.Type) && LocalTiers.WritesLease(parameter.Modifier);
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
            return ([], EscapingTask(value, lender, "pass"));
        }

        if(stands.As == StandsAs.Copy)
        {
            if((LendingConvention.LocatedStruct(value.Type) || (LendingConvention.Located(value.Type) && LendsComposite(parameter)))
                && Levels.OfArgument(parameter.Modifier) is { } grant && OwnershipTable.Granted(grant) is not null)
            {
                return (For(Takes.Location(stands.Places.IsEmpty ? LentStorage(value, view, stands) : stands, grant, value, view), parameter), null);
            }

            if(!parameter.Modifier.IsRef || stands.Places.IsEmpty)
            {
                return ([], null);
            }

            return ReturnsReference(member)
                ? ([], new RowRefusal(RowReason.RefResultOutlivesFieldGrant, value, member, ValueName: ReportOperand.Name(value)))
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

        var destination = argument.ReportType ?? parameter.Type;

        if(!foreign && !OwnedTypes.IsOwnedType(parameter.Type, view.Clones))
        {
            return ([], Sharing(value, parameter, destination, view));
        }

        var taken = ForeignMembers.Taken(parameter, member, value, view.Clones, argument.WrittenRef);

        if(Levels.OfArgument(taken) is not { } action)
        {
            if(taken is { IsRef: true, Ownership: OwnershipKind.Unrestricted })
            {
                var holder = stands.Places is [var place] ? view.HolderOf(place) : (Holder?)null;

                var kind = Operands.Unwrapped(value) switch
                {
                    LocalReferenceExpression => RefOperandKind.Binding,
                    ThisExpression => RefOperandKind.Receiver,
                    FieldReferenceExpression { Field: var field } when OwnedSlots.IsOwned(field.StorageSource ?? field, field.DeclaringType, view.Clones)
                        => RefOperandKind.OwningField,
                    MemberAccessExpression { Member: FieldResult { Field: var field } } access
                        when OwnedSlots.IsOwned(field.StorageSource ?? field, access.BoundReceiverType ?? access.Receiver.Type, view.Clones)
                        => RefOperandKind.OwningField,
                    BackingFieldReferenceExpression { Property: { Modifiers.IsStatic: false, DeclaringType: var declaring } } when OwnedDeclarations.IsOwned(declaring)
                        => RefOperandKind.OwningField,
                    _ => RefOperandKind.Other,
                };

                return ([], new RowRefusal(RowReason.PassedByRef, value, parameter, ValueName: ReportOperand.Name(value), Holder: holder, RefOperand: kind));
            }

            return ([], Sharing(value, parameter, destination, view));
        }

        if(foreign && action == UseAction.Move && Operands.Selected(value).FirstOrDefault(leaf => ClrBoundary.Obligation(leaf.Type)) is { } owed)
        {
            var source = value;

            while(source is ImplicitConversionExpression { Operator: null } conversion)
            {
                source = conversion.Operand;
            }

            var sourceType = source.Type;
            var sourceCarriesObligation = ClrBoundary.Obligation(sourceType);

            return ([], new RowRefusal(RowReason.ObligationPassedToClr, value, new Passed(member, parameter),
                sourceCarriesObligation ? sourceType : owed.Type, ValueName: sourceCarriesObligation ? ReportOperand.Name(source) : null, ValueRole: sourceCarriesObligation ? null : "a value selected by this expression"));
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

    private static ImmutableArray<Use> MoveTo(Stands source, object from, BodyView view, string action, string destination)
    {
        return For(Takes.By(source, UseAction.Move, from, view), new MoveDestination(action, destination));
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
            && OwnedTypes.DisciplineOf(receiver is IQualifiedType loan ? loan.ReferentType : receiver) is SubstructuralDiscipline.Linear or SubstructuralDiscipline.Affine;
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

    private static List<CallArgument> Arguments(
        IReadOnlyList<Expression> values, IReadOnlyList<Parameter>? parameters, IReadOnlyList<bool> writtenRef,
        IReadOnlyList<IMistType>? boundTypes = null, IReadOnlyList<Parameter>? declared = null)
    {
        var passed = new List<CallArgument>();

        for(var index = 0; parameters is { Count: > 0 } && index < values.Count; index++)
        {
            if(ValuePack.SlotOf(parameters, values.Count, index) is var slot && slot >= 0 && slot < parameters.Count)
            {
                var parameter = parameters[slot];
                var bound = boundTypes is not null && slot < boundTypes.Count ? boundTypes[slot] : parameter.Type;
                var destination = ArgumentDestination(values[index], declared?[slot] ?? parameter, bound, values.Count - (parameters.Count - 1));

                passed.Add(new CallArgument(values[index], parameter, index < writtenRef.Count && writtenRef[index], destination));
            }
        }

        return passed;
    }

    private static IMistType ArgumentDestination(Expression value, Parameter parameter, IMistType bound, int collected)
    {
        if(parameter.IsFlattened && ParamsCollection.ElementOf(parameter.Type) is { } element && TypeParameterOccurrences.In(element).Count == 0
            && !(collected == 1 && (ConversionRelation.IsImplicit(value.Type, bound) || ConstantConversion.Fits(value, bound))))
        {
            return element;
        }

        return parameter.Type;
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