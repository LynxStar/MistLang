using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel;

/// <summary>
/// A union, an optional included, stands for the member it holds (ownership-v3 Requirement 19), so the
/// questions a member's discipline answers are answered for the union from its members.
/// </summary>
internal static class UnionMembers
{
    public static IReadOnlyList<IMistType>? Of(IMistType type)
    {
        return Union(type)?.Constituents;
    }

    public static UnionType? Union(IMistType type)
    {
        return Unwrapped(type) as UnionType;
    }

    public static SubstructuralDiscipline Strictest(IEnumerable<SubstructuralDiscipline> disciplines)
    {
        var all = disciplines.ToList();
        var affine = all.Contains(SubstructuralDiscipline.Affine);
        var relevant = all.Contains(SubstructuralDiscipline.Relevant);
        return all.Contains(SubstructuralDiscipline.Linear) || (affine && relevant) ? SubstructuralDiscipline.Linear
            : affine ? SubstructuralDiscipline.Affine
            : relevant ? SubstructuralDiscipline.Relevant
            : SubstructuralDiscipline.None;
    }

    internal static IMistType Unwrapped(IMistType type)
    {
        return type switch
        {
            TypeAlias { AliasedType: { } aliased } => Unwrapped(aliased),
            RefinedType refined => Unwrapped(refined.BaseType),
            _ => type,
        };
    }
}