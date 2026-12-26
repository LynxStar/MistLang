using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel;
using Mist.ProgramModel.Model.Expressions;

namespace Mist.Lowering;

internal sealed partial class BodyLowering
{
    private readonly Dictionary<object, LoweredLocal> flags = new(ReferenceEqualityComparer.Instance);

    private readonly Dictionary<InvocationExpression, List<Store>> gated = new(ReferenceEqualityComparer.Instance);

    private void HoldMember()
    {
        if(facts.OwnedReceiver is { } owner && self is not null)
        {
            HoldUntilExit(owner, owner, new LocalPlace(owner, self), duties.OfReceiver(), true);
        }

        foreach(var parameter in method.ParametersList)
        {
            var place = new LocalPlace(parameter, locals[parameter]);
            if(!duties.Holds(parameter, place.Type))
            {
                continue;
            }

            var entry = duties.EntryOf(parameter);
            if(entry == (Holding.Owned | Holding.Unowned))
            {
                throw new UnsupportedConstructException("release: parameter ownership carried from a constructor chain");
            }

            HoldUntilExit(parameter, parameter, place, duties.Of(parameter, place.Type), entry == Holding.Owned);
        }

        foreach(var field in duties.ReplacedFields)
        {
            _ = Flag(field, duties.FieldHeldOnEntry(field) == true);
        }

        if(self is null)
        {
            return;
        }

        foreach(var (slot, _, release) in duties.OfStorage().Reverse())
        {
            var closed = Close(slot.Type);
            if(TaskResult.Awaits(closed))
            {
                throw new UnsupportedConstructException("release: requires awaiting");
            }

            _ = Supported(closed, "released storage");
            var place = new MemberPlace(slot.Member, SelfHolder(slot.Member), slot.Member, closed) { Storage = true };
            HoldUntilExit(slot.Member, slot.Member, place, release, true);
        }
    }

    private LoweredLocal Flag(object owner, bool initial)
    {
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
        var end = Ending(origin, place);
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
        if(loans.TryGetValue(expression, out var loan))
        {
            Emit(new Store(expression, new LocalPlace(expression, loan), Hold(operation)));
            Emit(new Store(expression, new LocalPlace(expression, flags[expression]), Answer(expression, true)));
            operation = new Copy(expression, new LocalValue(expression, loan));
        }

        var held = loans.ContainsKey(expression) ? LifetimeRelease.None : duties.OfHeld(expression, operation.Type);
        var holds = held != LifetimeRelease.None;
        var marks = duties.MarksAfter(expression);
        if(!holds && marks.Count == 0)
        {
            return operation;
        }

        if(!OptionalUnionIsUnit(operation.Type))
        {
            var value = Capture(operation);
            if(holds)
            {
                HoldUntilExit(expression, expression, new LocalPlace(expression, value.Local), held, true);
            }

            operation = new Copy(expression, value);
        }

        ApplyMarks(expression, marks);
        return operation;
    }

    private void MarkOwnership(Expression expression, bool atArgument = false)
    {
        ApplyMarks(expression, duties.MarksAfter(expression, atArgument));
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
                throw new UnsupportedConstructException("release: handoff depends on a selected argument");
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
        if(!duties.Replaces(assignment, target.Type, out var owner))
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