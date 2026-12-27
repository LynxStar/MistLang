using Convert = Mist.Backends.CSharpTranspiler.Staged.Data.Convert;
using Mist.Backends.CSharpTranspiler.Staged.Data;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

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
            if(TypeClasses.Releases(awaited))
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
        else if(!routine && Recurs(type))
        {
            var unit = facts.Unit ?? throw new UnsupportedConstructException("release: repeating chain without the unit type");
            Emit(new Evaluate(origin, new Call(origin, MemberBody.Routine(type, unit), held, [], unit)));
        }
        else if(DropOf(type) is { } drop)
        {
            var target = new MethodKey(drop, type, []);
            var yielded = target.Close().Result;
            var call = new Call(origin, target, held, [], yielded);
            if(TypeClasses.Releases(yielded))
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

    private LifetimeRelease Planned(LocalDeclarationStatement declaration, IMistType type)
    {
        if(TypeClasses.Awaited(type) is not null && duties.TaskOf(declaration) is HeldTask.Read or HeldTask.Watched or HeldTask.HandedOn)
        {
            throw new UnsupportedConstructException("release: a task that was read, watched or handed on");
        }

        return duties.Of(declaration, type);
    }

    private void EndValue(object origin, Operation value)
    {
        Emit(Ending(origin, new LocalPlace(origin, Capture(value).Local)));
    }

    private static Method? DropOf(IMistType type)
    {
        return TypeClasses.Declaration(type) is ConcreteType declared
            ? declared.MethodsList.FirstOrDefault(method => method is { Name: "Drop", ParametersList.Count: 0, Modifiers.IsStatic: false })
            : null;
    }

    private static IMistType? Yielded(IMistType type)
    {
        var next = TypeClasses.Payload(type) ?? TypeClasses.Awaited(type)
            ?? (DropOf(type) is { } drop ? new MethodKey(drop, type, []).Close().Result : null);
        return next is not null && TypeClasses.Releases(next) ? TypeClasses.Unaliased(next) : null;
    }

    private static bool Recurs(IMistType start)
    {
        var seen = new HashSet<IMistType>(Defaultability.ClosingComparer);
        for(var next = Yielded(start); next is not null && seen.Add(next); next = Yielded(next))
        {
            if(Defaultability.ClosingComparer.Equals(next, start))
            {
                return true;
            }
        }

        return false;
    }
}