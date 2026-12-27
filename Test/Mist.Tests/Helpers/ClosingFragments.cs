using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Storm.Runtime;

namespace Mist.Tests.Helpers;

internal static class ClosingFragments
{
    public static IEnumerable<(SyntaxNode Node, ClosedContainment.Violation Violation)> FindViolations(
        IEnumerable<TypeClosing> types, TypeInterner interner, IEnumerable<MemberClosing>? calls = null)
    {
        var uses = ClosingDependencies.Recorded(types, calls ?? [], [], interner).ToList();
        return ClosedContainment.FindViolations(new DeclarationClosings(CloneDerivation.Empty, new ClosingDependencies(uses), interner).Reach(uses), interner);
    }

    public static IEnumerable<ClosedContainment.Violation> ReachStorageViolations(ConstructedType type)
    {
        var use = new TypeUse(type, HandBuiltModel.Node(), null);
        var interner = new TypeInterner();
        return ClosedContainment.FindViolations(new DeclarationClosings(CloneDerivation.Empty, new ClosingDependencies([]), interner).Reach([use]), interner)
            .Select(finding => finding.Violation);
    }

    public static IEnumerable<ClosedContainment.Violation> JudgeStorage(ConstructedType type)
    {
        var use = new ClosedTypeUse(type, HandBuiltModel.Node(), null, "", Open: null, HoldsStorage: true);
        return ClosedContainment.FindViolations([use], new TypeInterner()).Select(finding => finding.Violation);
    }

    public static void AddStorage(ConcreteType owner, string name, IMistType type, bool property)
    {
        if(property)
        {
            AddProperty(owner, name, type, automatic: true, isStatic: false);
        }
        else
        {
            owner.FieldsList.Add(new Field(name, type, OwnershipKind.Unrestricted, default) { DeclaringType = owner });
        }
    }

    public static void AddProperty(ConcreteType owner, string name, IMistType type, bool automatic, bool isStatic)
    {
        owner.PropertiesList.Add(new Property(name, type, new MemberModifiers { IsStatic = isStatic })
        {
            DeclaringType = owner,
            Getter = new PropertyAccessor { IsAuto = automatic },
        });
    }
}