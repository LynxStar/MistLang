using Mist.Backends.CSharpTranspiler.Staged.Data;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Staged.Facts.Provisional;

internal static class Endings
{
    public static bool IsOwned(IMistType type, CloneDerivation clones)
    {
        var unaliased = TypeClasses.Unaliased(type);
        if(TypeClasses.Payload(unaliased) is { } payload)
        {
            return OwesRelease(payload);
        }

        return TypeClasses.Kind(unaliased) is null && !OptionalUnion.IsVoid(unaliased) && !TypeClasses.IsPrimitive(unaliased) && !TaskResult.Awaits(unaliased)
            && (ProgramFacts.Discipline(unaliased) != SubstructuralDiscipline.None || ProgramFacts.OwnedValue(unaliased, clones));
    }

    public static bool OwesRelease(IMistType type)
    {
        return ProgramFacts.Discipline(TypeClasses.Unaliased(type)) is SubstructuralDiscipline.Linear or SubstructuralDiscipline.Relevant;
    }

    public static bool IsRelevant(IMistType type)
    {
        return ProgramFacts.Discipline(TypeClasses.Unaliased(type)) == SubstructuralDiscipline.Relevant;
    }

    public static bool Releases(IMistType type)
    {
        return TypeClasses.Payload(type) is { } payload ? Releases(payload) : TypeClasses.Awaited(type) is not null || OwesRelease(type);
    }

    public static Method? DropOf(IMistType type)
    {
        return TypeClasses.Declaration(type) is ConcreteType declared
            ? declared.MethodsList.FirstOrDefault(method => method is { Name: "Drop", ParametersList.Count: 0, Modifiers.IsStatic: false })
            : null;
    }

    private static IMistType? Yielded(IMistType type)
    {
        var next = TypeClasses.Payload(type) ?? TypeClasses.Awaited(type)
            ?? (DropOf(type) is { } drop ? new MethodKey(drop, type, []).Close().Result : null);
        return next is not null && Releases(next) ? TypeClasses.Unaliased(next) : null;
    }

    public static bool Recurs(IMistType start)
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