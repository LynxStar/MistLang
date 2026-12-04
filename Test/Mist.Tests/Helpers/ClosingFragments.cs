using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Model.Types;
using Storm.Runtime;

namespace Mist.Tests.Helpers;

internal static class ClosingFragments
{
    public static IEnumerable<(SyntaxNode Node, ClosedContainment.Violation Violation)> FindViolations(
        IEnumerable<TypeClosing> types, TypeInterner interner, IEnumerable<MemberClosing>? calls = null)
    {
        var uses = ClosingDependencies.Recorded(types, calls ?? [], [], interner).ToList();
        return ClosedContainment.FindViolations(new DeclarationClosings(new ClosingDependencies(uses), interner).Reach(uses), interner);
    }

    public static IEnumerable<ClosedContainment.Violation> Violations(ConstructedType type)
    {
        var use = new TypeUse(type, HandBuiltModel.Node(), null);
        var interner = new TypeInterner();
        return ClosedContainment.FindViolations(new DeclarationClosings(new ClosingDependencies([]), interner).Reach([use]), interner)
            .Select(finding => finding.Violation);
    }
}