using Mist.Backends.CSharpTranspiler.Staged.Data;
using Mist.Backends.CSharpTranspiler.Staged.Facts;
using Convert = Mist.Backends.CSharpTranspiler.Staged.Data.Convert;

namespace Mist.Backends.CSharpTranspiler.Staged.Steps;

internal sealed partial class BodyLowering
{
    private Release Ending(object origin, Place place)
    {
        return new Release(origin, place, Scope(origin, () =>
        {
            if(place is LocalPlace || ClassOf(place.Type) == TypeClass.Value)
            {
                EndSteps(origin, place, routine: false);
            }
            else
            {
                EndValue(origin, new Read(origin, place));
            }
        }));
    }

    /// <summary>
    /// A value yielded by ending another is ended in turn, with no limit on how far that goes. Where a type can come
    /// round to itself the steps cannot be written out, so that type's ending is one member that calls itself.
    /// </summary>
    private void EndSteps(object origin, Operand held, bool routine)
    {
        var type = TypeClasses.Unaliased(held.Type);
        var ending = duties.Ending(type);
        switch(ending)
        {
            case ReleaseAction.Present present:
                var test = Hold(new Test(origin, TestKind.IsPresent, held, null, Truth));
                Emit(new Branch(origin, test, Scope(origin, () => EndValue(origin, new Convert(origin, ConvertKind.Unwrap, held, present.Payload))), null));
                break;

            case ReleaseAction.Await wait:
                var result = wait.EndResult ? Temporary(wait.Result, origin) : null;
                Emit(new Suspend(origin, new Copy(origin, held), result));
                if(result is not null)
                {
                    Emit(Ending(origin, new LocalPlace(origin, result)));
                }

                break;

            case ReleaseAction.Call { Recursive: true } when !routine:
            case ReleaseAction.Storage when !routine:
                var unit = facts.Unit ?? throw new UnsupportedConstructException("release: " +
                    (ending is ReleaseAction.Storage ? "storage ended" : "repeating chain") + " without the unit type");
                Emit(new Evaluate(origin, new Call(origin, MemberBody.Routine(type, unit), held, [], unit)));
                break;

            case ReleaseAction.Call action:
                var call = new Call(origin, new MethodKey(action.Drop, type, []), held, [], action.Result);
                if(action.EndResult)
                {
                    EndValue(origin, call);
                }
                else
                {
                    Emit(new Evaluate(origin, call));
                }

                break;
        }
    }

    private void EndValue(object origin, Operation value)
    {
        Emit(Ending(origin, new LocalPlace(origin, Capture(value).Local)));
    }
}