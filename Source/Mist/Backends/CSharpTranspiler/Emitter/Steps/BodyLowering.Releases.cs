using Mist.Backends.CSharpTranspiler.Emitter.Data;
using Mist.Backends.CSharpTranspiler.Emitter.Facts;
using Mist.ProgramAnalysis.Content;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter.Steps;

internal sealed partial class BodyLowering
{
    private readonly Dictionary<object, LoweredLocal> flags = new(ReferenceEqualityComparer.Instance);

    private readonly Dictionary<InvocationExpression, List<LoweredStatement>> gated = new(ReferenceEqualityComparer.Instance);

    private readonly List<LoweredLocal> filled = [];

    private void HoldBindings(StepScope frame, object scope)
    {
        foreach(var move in duties.Bindings(scope))
        {
            if(move.Resumes)
            {
                throw new UnsupportedConstructException("pattern: resuming a temporary after a failed guard");
            }

            if(move.Release.IsOwed)
            {
                var place = BindingPlace(frame, move.Binding, move.Pattern);
                HoldUntilExit(frame, move.Pattern, move.Binding, place, move.Release.IsGuarded, false);
            }
        }
    }

    private void TransferBinding(PatternHold move)
    {
        if(move.Source is { } source && flags.TryGetValue(source, out var flag))
        {
            Emit(new Store(move.Pattern, new LocalPlace(move.Pattern, flag), Answer(move.Pattern, false)));
        }

        if(move.Release.IsGuarded)
        {
            if(!flags.ContainsKey(move.Binding))
            {
                throw new UnsupportedConstructException("pattern: release outside the binding scope");
            }

            Acquired(move.Pattern, move.Binding);
        }
    }

    private void HoldParameters(StepScope frame)
    {
        foreach(var (owner, release, state) in duties.Entry())
        {
            var local = ReferenceEquals(owner, facts.OwnedReceiver) ? Self : locals[owner];
            if(local is null)
            {
                continue;
            }

            if(state.IsConditional)
            {
                throw new UnsupportedConstructException("release: parameter ownership carried from a constructor chain");
            }

            if(release.IsOwed)
            {
                HoldUntilExit(frame, owner, owner, new LocalPlace(owner, local), release.IsGuarded, state.IsOwned);
            }
        }
    }

    private void HoldStorage(StepScope frame)
    {
        if(Self is not null && method is MemberBody { Origin: MemberType } && ReleaseDuties.Collection(Self.Type) is { } elements)
        {
            var source = new ReleasedInput(method);
            output.Protect(method, Scope(method, () => EndStatic(frame, source, SelfHolder(method), elements, true)));
        }

        var storage = Self is null ? [] : duties.Storage.Reverse().ToList();
        foreach(var field in duties.ReplacedFields.Where(field => !storage.Exists(slot => ReferenceEquals(slot.Slot.Member, field))))
        {
            _ = Flag(field, duties.FieldHeldOnEntry(field) == true);
        }

        foreach(var (slot, _, release) in storage)
        {
            var closed = Close(slot.Type);
            _ = Supported(closed, "released storage");
            var place = new MemberPlace(slot.Member, SelfHolder(slot.Member), slot.Member, closed) { Storage = true };
            HoldUntilExit(frame, slot.Member, slot.Member, place, release.IsGuarded, duties.FieldHeldOnEntry(slot.Member) ?? true);
            if(duties.Builds(slot.Member) && flags.TryGetValue(slot.Member, out var built))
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

    private void HoldUntilExit(StepScope frame, object origin, object owner, Place place, bool guarded, bool acquired)
    {
        var guard = guarded ? Flag(owner, acquired) : null;
        var cleanup = Scope(origin, () => End(frame, origin, place, guard));
        output.Protect(origin, cleanup);
    }

    private void End(StepScope frame, object origin, Place place, LoweredLocal? guard)
    {
        var end = Ending(frame, origin, place);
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

    private Operation AfterEvaluation(StepScope frame, Expression expression, Operation operation)
    {
        if(loans.TryGetValue(expression, out var loan))
        {
            Emit(new Store(expression, new LocalPlace(expression, loan), Hold(operation)));
            Acquired(expression, expression);
            operation = new Copy(expression, new LocalValue(expression, loan));
        }

        if(duties.ChoiceAt(expression) is { } choice)
        {
            operation = new Copy(expression, Capture(operation));
            Emit(new Store(expression, new LocalPlace(expression, locals[choice.Selection]), new Constant(expression, choice.OwnerIndex, facts.Integer)));
        }

        var held = loan is null ? duties.OfHeld(expression) : default;
        var marks = duties.MarksAfter(expression);
        if(!held.IsOwed && marks.Count == 0)
        {
            return operation;
        }

        if(!OptionalUnionIsUnit(operation.Type))
        {
            var value = Capture(operation);
            if(held.IsOwed)
            {
                HoldUntilExit(frame, expression, expression, new LocalPlace(expression, value.Local), held.IsGuarded, true);
            }

            operation = new Copy(expression, value);
        }

        ApplyMarks(expression, marks);
        return operation;
    }

    private void Acquired(object origin, object owner)
    {
        Emit(new Store(origin, new LocalPlace(origin, flags[owner]), Answer(origin, true)));
    }

    private void ApplyGatedMarks(InvocationExpression invocation, Operand? receiver)
    {
        if(receiver is not null && gated.Remove(invocation, out var updates))
        {
            var present = Hold(new Test(invocation, TestKind.IsPresent, receiver, null, Truth));
            Emit(new Branch(invocation, present, Scope(invocation, () => updates.ForEach(Emit)), null));
        }
    }

    private void SwapFlags(SwapExpression swap)
    {
        var changes = new List<Store>();
        foreach(var side in duties.SwappedAt(swap))
        {
            if(!flags.TryGetValue(side.Owner, out var target))
            {
                continue;
            }

            var held = side.Holding switch
            {
                { IsOwned: true } => Answer(swap, true),
                { IsUnowned: true } => Answer(swap, false),
                _ when side.Source is not null && flags.TryGetValue(side.Source, out var source) => Snapshot(new LocalValue(swap, source)),
                _ => throw new UnsupportedConstructException("swap: source ownership unavailable"),
            };
            changes.Add(new Store(swap, new LocalPlace(swap, target), held));
        }

        changes.ForEach(Emit);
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

            var store = new Store(expression, new LocalPlace(expression, flag), Answer(expression, mark.Owned));
            LoweredStatement update = store;
            if(mark.Choice is { } choice)
            {
                var index = new LocalValue(expression, locals[choice.Selection]);
                var selected = Hold(new BinaryOperation(expression, BinaryOperatorKind.Equal, index, new Constant(expression, choice.OwnerIndex, facts.Integer), Truth));
                update = new Branch(expression, selected, Scope(expression, () => Emit(store)), null);
            }

            if(mark.Gate is { } call)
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
    private void Assign(StepScope frame, AssignmentExpression assignment, Place target, Operand value)
    {
        var flag = Filling(assignment);
        void install(Operand incoming)
        {
            Emit(new Store(assignment, target, incoming));
            if(flag is not null)
            {
                Emit(new Store(assignment, new LocalPlace(assignment, flag), Answer(assignment, true)));
            }
        }

        if(duties.ReplacementOf(assignment) is not { } replacement)
        {
            install(value);
            return;
        }

        flag ??= replacement.Owner is { } owner ? flags.GetValueOrDefault(owner) : null;
        var guard = replacement.Conditional ? flag : null;
        if(guard is null && replacement.Conditional && KeepsItsStateBeside(target))
        {
            throw new UnsupportedConstructException("construction: a static field or an array element whose first store is known only at run time");
        }

        var incoming = Capture(new Copy(assignment, value));
        var during = Scope(assignment, () =>
        {
            if(guard is null)
            {
                EndOld(frame, assignment, target, replacement.TestPresence);
            }
            else
            {
                Emit(new Branch(assignment, new LocalValue(assignment, guard), Scope(assignment, () => EndOld(frame, assignment, target, replacement.TestPresence)), null));
            }
        });
        var installation = Scope(assignment, () => install(incoming));

        if(replacement.InstallOnFailure)
        {
            Emit(new OnExit(assignment, during, installation));
        }
        else
        {
            Emit(during);
            Emit(installation);
        }
    }

    private void EndOld(StepScope frame, AssignmentExpression assignment, Place target, bool testPresence)
    {
        var old = Capture(new Read(assignment, target));
        var place = new LocalPlace(assignment, old.Local);
        if(testPresence)
        {
            var present = Hold(new Test(assignment, TestKind.IsPresent, old, null, Truth));
            Emit(new Branch(assignment, present, Scope(assignment, () => Emit(Ending(frame, assignment, place))), null));
        }
        else
        {
            Emit(Ending(frame, assignment, place));
        }
    }

    private bool KeepsItsStateBeside(Place target)
    {
        return ClassOf(target.Type) == TypeClass.Value
            && target is ElementPlace or StaticPlace { Field.Initializer: null };
    }
}