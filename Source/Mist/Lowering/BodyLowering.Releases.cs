using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Lowering;

internal sealed partial class BodyLowering
{
    private readonly Dictionary<object, LoweredLocal> flags = new(ReferenceEqualityComparer.Instance);

    private readonly Dictionary<InvocationExpression, List<Store>> gated = new(ReferenceEqualityComparer.Instance);

    private bool NeedsPlan(IMistType written, IMistType closed)
    {
        return Owned(closed) || (facts.Milestone >= 3 && TypeParameterOccurrences.In(written).Count > 0 && ClassOf(closed) != TypeClass.Unsupported);
    }

    private LifetimeRelease ClosedRelease(IMistType type, LifetimeRelease release, IMistType written)
    {
        if(release == LifetimeRelease.None || TypeParameterOccurrences.In(written).Count == 0)
        {
            return release;
        }

        var owed = TypeClasses.OwesRelease(type) && facts.Droppable?.Invoke(type) != false;
        Decide(owed ? "release: owed because of the type arguments" : "release: owed by other type arguments, not by these");
        return owed ? release : LifetimeRelease.None;
    }

    private void HoldMember()
    {
        if(facts.OwnedReceiver is { } owner && self is not null)
        {
            HoldUntilExit(owner, owner, new LocalPlace(owner, self), Lifetimes.ReleaseOf(owner), true);
        }

        foreach(var parameter in method.ParametersList)
        {
            var place = new LocalPlace(parameter, locals[parameter]);
            if(!NeedsPlan(parameter.Type, place.Type) || parameter.Modifier is { IsRef: true } or { Ownership: OwnershipKind.Frozen or OwnershipKind.Borrowed })
            {
                continue;
            }

            var release = Lifetimes.ReleaseOf(parameter);
            if(TypeClasses.IsRelevant(place.Type) && (!Lifetimes.Covers(parameter) || Lifetimes.Follows(parameter))
                && facts.Droppable?.Invoke(place.Type) != false)
            {
                release = Lifetimes.Narrowed(parameter, LifetimeRelease.AtExit);
            }

            var entry = Lifetimes.EntryOf(parameter);
            if(entry == (Holding.Owned | Holding.Unowned))
            {
                Refuse("release: parameter ownership carried from a constructor chain");
            }

            HoldUntilExit(parameter, parameter, place, ClosedRelease(place.Type, release, parameter.Type), entry == Holding.Owned);
        }

        if(method is Constructor constructor && plan is not null)
        {
            foreach(var field in plan.ReplacementFields)
            {
                _ = Flag(field, field.Initializer is not null || constructor.ChainKind == ConstructorChainKind.This);
            }
        }

        if(method is not { Name: "Drop", ParametersList.Count: 0, DeclaringType: ConcreteType type } || self is null)
        {
            return;
        }

        // The innermost cleanup runs first. Storage ends in declaration order, unlike parameters and locals.
        var slots = InstanceStorage.Of(type).OrderBy(slot => slot.DeclarationNode?.Span.Start ?? int.MaxValue);
        foreach(var slot in slots.Reverse())
        {
            var closed = Close(slot.Type);
            var release = Lifetimes.ReleaseOf(slot.Member);
            if(!Lifetimes.Covers(slot.Member) && facts.Droppable?.Invoke(closed) == true)
            {
                release = LifetimeRelease.AtExit;
            }

            if(release == LifetimeRelease.None)
            {
                continue;
            }

            if(TaskResult.Awaits(closed))
            {
                Refuse("release: requires awaiting");
                continue;
            }

            _ = Supported(closed, "released storage");
            var place = new MemberPlace(slot.Member, SelfHolder(slot.Member), slot.Member, closed) { Storage = true };
            HoldUntilExit(slot.Member, slot.Member, place, release, true);
        }
    }

    private LoweredLocal Flag(object owner, bool initial)
    {
        if(facts.Truth is null)
        {
            Refuse("release: missing truth type for ownership flag");
        }

        var flag = new LoweredLocal($"owns{++temporaries}", Truth, LoweredLocalKind.OwnershipFlag, owner);
        flags[owner] = flag;
        Emit(new Declare(owner, flag, new Copy(owner, Answer(owner, initial))));
        return flag;
    }

    private void HoldUntilExit(object origin, object owner, Place place, LifetimeRelease release, bool acquired)
    {
        if(release == LifetimeRelease.None)
        {
            return;
        }

        var guard = release == LifetimeRelease.Guarded ? Flag(owner, acquired) : null;
        var during = new LoweredBlock(origin);
        var cleanup = Scope(origin, () => End(origin, place, guard));
        Emit(new OnExit(origin, during, cleanup));
        current = during.Statements;
    }

    private void End(object origin, Place place, LoweredLocal? guard)
    {
        var end = new Release(origin, place);
        if(guard is null)
        {
            Emit(end);
            return;
        }

        Emit(new Branch(origin, new LocalValue(origin, guard), Scope(origin, () => Emit(end)), null));
    }

    private LocalValue Capture(Operation operation)
    {
        var local = Temporary(operation.Type, operation.Origin);
        Emit(new Declare(operation.Origin, local, operation));
        return new LocalValue(operation.Origin, local);
    }

    private Operation AfterEvaluation(Expression expression, Operation operation)
    {
        if(plan is null)
        {
            return operation;
        }

        if(loans.TryGetValue(expression, out var loan))
        {
            Emit(new Store(expression, new LocalPlace(expression, loan), Hold(operation)));
            Emit(new Store(expression, new LocalPlace(expression, flags[expression]), Answer(expression, true)));
            operation = new Copy(expression, new LocalValue(expression, loan));
        }

        var holds = !loans.ContainsKey(expression) && plan.HoldsOperand(expression) && TypeClasses.OwesRelease(operation.Type);
        var marks = plan.MarksAfter(expression);
        if(!holds && marks.Count == 0)
        {
            return operation;
        }

        if(!OptionalUnionIsUnit(operation.Type))
        {
            var value = Capture(operation);
            if(holds)
            {
                HoldUntilExit(expression, expression, new LocalPlace(expression, value.Local), plan.ReleaseOf(expression), true);
            }

            operation = new Copy(expression, value);
        }

        ApplyMarks(expression, marks);
        return operation;
    }

    private void MarkOwnership(Expression expression, bool atArgument = false)
    {
        if(plan is not null)
        {
            ApplyMarks(expression, plan.MarksAfter(expression, atArgument));
        }
    }

    private void ApplyMarks(Expression expression, IReadOnlyList<LifetimeMark> marks)
    {
        foreach(var mark in marks)
        {
            if(!flags.TryGetValue(mark.Owner, out var flag))
            {
                continue;
            }

            var update = new Store(expression, new LocalPlace(expression, flag), Answer(expression, mark.Owned));
            if(mark.Choice is not null)
            {
                Refuse("release: handoff depends on a selected argument");
            }
            else if(mark.Gate is { } call)
            {
                if(!gated.TryGetValue(call, out var pending))
                {
                    gated.Add(call, pending = []);
                }

                pending.Add(update);
            }
            else
            {
                Emit(update);
            }
        }
    }

    private void Assign(AssignmentExpression assignment, Place target, Operand value)
    {
        if(plan is null || !plan.Replaces(assignment, out var owner) || !TypeClasses.OwesRelease(target.Type))
        {
            Emit(new Store(assignment, target, value));
            Wrote(target);
            return;
        }

        var incoming = Capture(new Copy(assignment, value));
        var old = Capture(new Read(assignment, target));
        var guard = owner is null ? null : flags.GetValueOrDefault(owner);
        var during = Scope(assignment, () =>
        {
            var place = new LocalPlace(assignment, old.Local);
            if(ClassOf(target.Type) == TypeClass.Reference)
            {
                var present = Hold(new Test(assignment, TestKind.IsPresent, old, null, Truth));
                Emit(new Branch(assignment, present, Scope(assignment, () => End(assignment, place, guard)), null));
            }
            else
            {
                End(assignment, place, guard);
            }
        });
        var install = Scope(assignment, () =>
        {
            Emit(new Store(assignment, target, incoming));
            Wrote(target);
            if(guard is not null)
            {
                Emit(new Store(assignment, new LocalPlace(assignment, guard), Answer(assignment, true)));
            }
        });
        Emit(new OnExit(assignment, during, install));
    }
}