using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;

namespace Mist.ProgramModel.Construction.Binding;

/// <summary>
/// C# leaves a protected overload its receiver cannot reach out of the choice, so an accessible sibling
/// answers. Where every overload is out of reach the caller keeps them, and Stage 5 refuses the one chosen.
/// </summary>
internal static class ReceiverAccess
{
    public static IReadOnlyList<T> Reachable<T>(
        IReadOnlyList<T> candidates, Func<T, MemberModifiers> modifiers, IMistType receiver, Scope scope) where T : IOverload
    {
        if(!candidates.Any(candidate => modifiers(candidate).Accessibility == Accessibility.Protected))
        {
            return candidates;
        }

        var (owner, assembly) = AccessSite.Of(scope);
        return [.. candidates.Where(candidate => modifiers(candidate).IsStatic || candidate.DeclaringType is not { } declaring
            || !MemberAccess.ReceiverRefuses(owner, assembly, modifiers(candidate).Accessibility, declaring, receiver))];
    }

    public static IReadOnlyList<Constructor> Creatable(IReadOnlyList<Constructor> candidates, Scope scope)
    {
        if(!candidates.Any(candidate => candidate.Modifiers.Accessibility == Accessibility.Protected))
        {
            return candidates;
        }

        var (owner, assembly) = AccessSite.Of(scope);
        List<Constructor> creatable = [.. candidates.Where(candidate => candidate.DeclaringType is not { } declaring
            || !MemberAccess.CreationRefuses(owner, assembly, candidate.Modifiers.Accessibility, declaring))];
        return creatable.Count == 0 ? candidates : creatable;
    }
}