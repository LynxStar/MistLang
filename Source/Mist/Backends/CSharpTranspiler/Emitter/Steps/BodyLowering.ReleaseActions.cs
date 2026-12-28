using Mist.Backends.CSharpTranspiler.Emitter.Data;
using Mist.ProgramAnalysis.Content;
using Convert = Mist.Backends.CSharpTranspiler.Emitter.Data.Convert;

namespace Mist.Backends.CSharpTranspiler.Emitter.Steps;

internal sealed partial class BodyLowering
{
    private Release Ending(StepScope frame, object origin, Place place)
    {
        return new Release(origin, place, Scope(origin, () =>
        {
            if(place is LocalPlace || ClassOf(place.Type) == TypeClass.Value)
            {
                EndSteps(frame, origin, place, routine: false);
            }
            else
            {
                EndValue(frame, origin, new Read(origin, place));
            }
        }));
    }

    /// <summary>
    /// A value yielded by ending another is ended in turn, with no limit on how far that goes. Where a type can come
    /// round to itself the steps cannot be written out, so that type's ending is one member that calls itself.
    /// </summary>
    private void EndSteps(StepScope frame, object origin, Operand held, bool routine)
    {
        var type = TypeClasses.Unaliased(held.Type);
        var ending = duties.Ending(type);
        var subtypes = routine ? [] : duties.CollectionSubtypes(type).ToList();
        void dispatch(int index)
        {
            if(index == subtypes.Count)
            {
                EndStatic(frame, origin, held, ending, routine);
                return;
            }

            var child = subtypes[index];
            var matches = RuntimeTest(frame, origin, held, child);
            var found = Scope(origin, () => EndValue(frame, origin, new Convert(origin, ConvertKind.Take, held, child)));
            Emit(new Branch(origin, matches, found, Scope(origin, () => dispatch(index + 1))));
        }

        dispatch(0);
    }

    private void EndStatic(StepScope frame, object origin, Operand held, ValueEnding? ending, bool routine)
    {
        var type = TypeClasses.Unaliased(held.Type);
        switch(ending)
        {
            case ValueEnding.Elements elements:
                var list = held is LocalPlace place ? new LocalValue(origin, place.Local) : held;
                var length = Hold(elements.Count is { } count ? GetterCall(origin, count, list, facts.Integer)
                    : new ArrayLength(origin, list, facts.Integer));
                IndexedLoop(origin, length, index =>
                    EndValue(frame, origin, new Read(origin, new ElementPlace(origin, list, index, elements.Element))), finishOnFailure: true);
                break;

            case ValueEnding.Present present:
                var test = Hold(new Test(origin, TestKind.IsPresent, held, null, Truth));
                Emit(new Branch(origin, test, Scope(origin, () => EndValue(frame, origin, new Convert(origin, ConvertKind.Unwrap, held, present.Payload))), null));
                break;

            case ValueEnding.Alternatives alternatives:
                void endAlternative(int index)
                {
                    var payload = alternatives.Payloads[index];
                    var matches = RuntimeTest(frame, origin, held, payload);
                    var found = Scope(origin, () => EndValue(frame, origin, new Convert(origin, ConvertKind.Take, held, payload)));
                    var rest = index + 1 < alternatives.Payloads.Count ? Scope(origin, () => endAlternative(index + 1)) : null;
                    Emit(new Branch(origin, matches, found, rest));
                }

                if(alternatives.Payloads.Count > 0)
                {
                    endAlternative(0);
                }

                break;

            case ValueEnding.ResultPayload outcome:
                var tag = Hold(new Convert(origin, ConvertKind.ResultTag, held, Truth));
                var success = Scope(origin, () =>
                {
                    if(outcome.Success is { } value)
                    {
                        EndValue(frame, origin, new Convert(origin, ConvertKind.ResultValue, held, value));
                    }
                });
                var failure = outcome.Failure is { } error
                    ? Scope(origin, () => EndValue(frame, origin, new Convert(origin, ConvertKind.ResultValue, held, error))) : null;
                Emit(new Branch(origin, tag, success, failure));
                break;

            case ValueEnding.Await wait:
                var result = wait.EndResult ? Temporary(wait.Result, origin) : null;
                Emit(new Suspend(origin, new Copy(origin, held), result));
                if(result is not null)
                {
                    Emit(Ending(frame, origin, new LocalPlace(origin, result)));
                }

                break;

            case ValueEnding.Call { Recursive: true } when !routine:
            case ValueEnding.Storage when !routine:
                var unit = facts.Unit ?? throw new UnsupportedConstructException("release: " +
                    (ending is ValueEnding.Storage ? "storage ended" : "repeating chain") + " without the unit type");
                Emit(new Evaluate(origin, new Call(origin, MemberBody.Routine(type, unit), held, [], unit)));
                break;

            case ValueEnding.Call action:
                var call = new Call(origin, new MethodKey(action.Drop, type, []), held, [], action.Result);
                if(action.EndResult)
                {
                    EndValue(frame, origin, call);
                }
                else
                {
                    Emit(new Evaluate(origin, call));
                }

                break;
        }
    }

    private void EndValue(StepScope frame, object origin, Operation value)
    {
        Emit(Ending(frame, origin, new LocalPlace(origin, Capture(value).Local)));
    }
}