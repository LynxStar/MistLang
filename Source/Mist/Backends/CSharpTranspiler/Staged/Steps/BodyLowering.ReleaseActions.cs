using Mist.Backends.CSharpTranspiler.Staged.Data;
using Mist.Backends.CSharpTranspiler.Staged.Facts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Statements;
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
        if(TypeClasses.Payload(type) is { } payload)
        {
            var present = Hold(new Test(origin, TestKind.IsPresent, held, null, Truth));
            Emit(new Branch(origin, present, Scope(origin, () => EndValue(origin, new Convert(origin, ConvertKind.Unwrap, held, payload))), null));
        }
        else if(TypeClasses.Awaited(type) is { } awaited)
        {
            if(ProgramFacts.Releases(awaited))
            {
                var result = Temporary(awaited, origin);
                Emit(new Suspend(origin, new Copy(origin, held), result));
                Emit(Ending(origin, new LocalPlace(origin, result)));
            }
            else
            {
                Emit(new Suspend(origin, new Copy(origin, held), null));
            }
        }
        else if(!routine && ProgramFacts.Recurs(type))
        {
            var unit = facts.Unit ?? throw new UnsupportedConstructException("release: repeating chain without the unit type");
            Emit(new Evaluate(origin, new Call(origin, MemberBody.Routine(type, unit), held, [], unit)));
        }
        else if(ProgramFacts.DropOf(type) is { } drop)
        {
            var target = new MethodKey(drop, type, []);
            var yielded = target.Close().Result;
            var call = new Call(origin, target, held, [], yielded);
            if(ProgramFacts.Releases(yielded))
            {
                EndValue(origin, call);
            }
            else
            {
                Emit(new Evaluate(origin, call));
            }
        }
        else if(!routine && duties.EndsStorage(type))
        {
            var unit = facts.Unit ?? throw new UnsupportedConstructException("release: storage ended without the unit type");
            Emit(new Evaluate(origin, new Call(origin, MemberBody.Routine(type, unit), held, [], unit)));
        }
    }

    private ReleaseWhen Planned(LocalDeclarationStatement declaration, IMistType type)
    {
        if(TypeClasses.Awaited(type) is not null && duties.TaskUsed(declaration))
        {
            throw new UnsupportedConstructException("release: a task that was read, watched or handed on");
        }

        return duties.Of(declaration, type);
    }

    private void EndValue(object origin, Operation value)
    {
        Emit(Ending(origin, new LocalPlace(origin, Capture(value).Local)));
    }
}