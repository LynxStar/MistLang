using Mist.ProgramAnalysis.Content;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "1")]
public sealed class AsyncDropReleaseTests
{
    private readonly LifetimeFragments f = new();

    [Fact]
    public void TheDropOfADropsTaskResultIsAnEffectOfTheRelease()
    {
        var boxed = Dropping("Boxed", f.TaskOf(f.Shared));

        Assert.Equal([boxed.MethodsList[0], f.Shared.MethodsList[0]], ReleaseCalls.Drops(CloneDerivation.Empty, boxed, awaitable: false).Select(drop => drop.Drop));
    }

    private static ClassType Dropping(string name, IMistType returned)
    {
        var type = HandBuiltModel.Class(name);
        type.Modifiers = new MemberModifiers { Discipline = SubstructuralDiscipline.Relevant };
        type.MethodsList.Add(new Method("Drop", returned, [], default) { DeclaringType = type });
        return type;
    }
}