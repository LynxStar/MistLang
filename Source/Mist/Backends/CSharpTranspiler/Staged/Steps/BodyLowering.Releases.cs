using Mist.Backends.CSharpTranspiler.Staged.Data;
using Mist.Backends.CSharpTranspiler.Staged.Facts;
using Mist.ProgramModel;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;

namespace Mist.Backends.CSharpTranspiler.Staged.Steps;

internal sealed partial class BodyLowering
{
    private readonly Dictionary<object, LoweredLocal> flags = new(ReferenceEqualityComparer.Instance);

    private readonly Dictionary<InvocationExpression, List<Store>> gated = new(ReferenceEqualityComparer.Instance);

    private readonly List<LoweredLocal> filled = [];

    private void HoldParameters()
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
            if(entry == OwnershipState.Conditional)
            {
                throw new UnsupportedConstructException("release: parameter ownership carried from a constructor chain");
            }

            HoldUntilExit(parameter, parameter, place, duties.Of(parameter, place.Type), entry == OwnershipState.Owned);
        }
    }

    private void HoldStorage()
    {
        var storage = self is null ? [] : duties.OfStorage().Reverse().ToList();
        foreach(var field in duties.ReplacedFields.Where(field => !storage.Exists(slot => ReferenceEquals(slot.Slot.Member, field))))
        {
            _ = Flag(field, duties.FieldHeldOnEntry(field) == true);
        }

        foreach(var (slot, _, release) in storage)
        {
            var closed = Close(slot.Type);
            if(TaskResult.Awaits(closed))
            {
                throw new UnsupportedConstructException("release: requires awaiting");
            }

            _ = Supported(closed, "released storage");
            var place = new MemberPlace(slot.Member, SelfHolder(slot.Member), slot.Member, closed) { Storage = true };
            HoldUntilExit(slot.Member, slot.Member, place, release, duties.FieldHeldOnEntry(slot.Member) ?? true);
            if(method is Constructor && flags.TryGetValue(slot.Member, out var built))
            {
                filled.Add(built);
            }
        }
    }

    private void Deliver(object origin)
    {
        foreach(var flag in filled)
        {
            Emit(new Store(origin, new LocalPlace(origin, flag), Answer(origin, false)));
        }
    }

    private LoweredLocal? Filling(AssignmentExpression assignment)
    {
        return method is Constructor && facts.Content.FilledSlot(assignment) is { } member && flags.TryGetValue(member, out var flag) ? flag : null;
    }

    private LoweredLocal Flag(object owner, bool initial)
    {
        var flag = new LoweredLocal($"owns{++temporaries}", Truth, LoweredLocalKind.OwnershipFlag, owner);
        flags[owner] = flag;
        Emit(new Declare(owner, flag, new Copy(owner, Answer(owner, initial))));
        return flag;
    }

    private void HoldUntilExit(object origin, object owner, Place place, ReleaseWhen release, bool acquired)
    {
        if(release == ReleaseWhen.None)
        {
            return;
        }

        var guard = release == ReleaseWhen.Guarded ? Flag(owner, acquired) : null;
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

        var held = loans.ContainsKey(expression) ? ReleaseWhen.None : duties.OfHeld(expression, operation.Type);
        var holds = held != ReleaseWhen.None;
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

    private void ApplyMarks(Expression expression, IReadOnlyList<OwnershipMark> marks)
    {
        foreach(var mark in marks)
        {
            if(!flags.TryGetValue(mark.Owner, out var flag))
            {
                continue;
            }

            var update = new Store(expression, new LocalPlace(expression, flag), Answer(expression, mark.Owned));
            if(mark.Conditional)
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

    /// <summary>
    /// Whether the place already holds a value to end is the answer analysis gives for this assignment. Empty stores and
    /// ends nothing, constructed ends the old value, and where the answer depends on the path the flag of the place is
    /// tested before the old value is read, because a place that was never stored has no value to read.
    /// </summary>
    private void Assign(AssignmentExpression assignment, Place target, Operand value)
    {
        var before = duties.ConstructionBefore(assignment);
        var flag = Filling(assignment);
        if(before == ConstructionState.Empty || !duties.Replaces(assignment, target.Type, out var owner))
        {
            Emit(new Store(assignment, target, value));
            if(flag is not null)
            {
                Emit(new Store(assignment, new LocalPlace(assignment, flag), Answer(assignment, true)));
            }

            return;
        }

        flag ??= owner is null ? null : flags.GetValueOrDefault(owner);
        var guard = before == ConstructionState.Constructed ? null : flag;
        if(guard is null && before == ConstructionState.PathDependent && KeepsItsStateBeside(target))
        {
            throw new UnsupportedConstructException("construction: a static field or an array element whose first store is known only at run time");
        }

        var incoming = Capture(new Copy(assignment, value));
        var during = Scope(assignment, () =>
        {
            if(guard is null)
            {
                EndOld(assignment, target);
            }
            else
            {
                Emit(new Branch(assignment, new LocalValue(assignment, guard), Scope(assignment, () => EndOld(assignment, target)), null));
            }
        });
        var install = Scope(assignment, () =>
        {
            Emit(new Store(assignment, target, incoming));
            if(flag is not null)
            {
                Emit(new Store(assignment, new LocalPlace(assignment, flag), Answer(assignment, true)));
            }
        });
        Emit(new OnExit(assignment, during, install));
    }

    private void EndOld(AssignmentExpression assignment, Place target)
    {
        var old = Capture(new Read(assignment, target));
        var place = new LocalPlace(assignment, old.Local);
        if(ClassOf(target.Type) == TypeClass.Reference)
        {
            var present = Hold(new Test(assignment, TestKind.IsPresent, old, null, Truth));
            Emit(new Branch(assignment, present, Scope(assignment, () => Emit(Ending(assignment, place))), null));
        }
        else
        {
            Emit(Ending(assignment, place));
        }
    }

    private bool KeepsItsStateBeside(Place target)
    {
        return ClassOf(target.Type) == TypeClass.Value && ProgramFacts.OwesRelease(target.Type)
            && target is ElementPlace or StaticPlace { Field.Initializer: null };
    }
}