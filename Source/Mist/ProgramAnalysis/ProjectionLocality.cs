using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis;

internal static class ProjectionLocality
{
    public static MemberModifiers Declared(MemberModifiers modifiers, MemberType? owner)
    {
        return IsProven(owner) && !modifiers.IsIntrinsic
            ? modifiers with { IsLocal = false }
            : modifiers;
    }

    public static bool IsProven(MemberType? owner)
    {
        return owner is ClassType { DisciplineSlot: not null, IsOrdinaryProjection: false };
    }
}