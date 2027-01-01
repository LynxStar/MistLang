using Mist.ProgramAnalysis.Content;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class InheritedDisposalTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FieldCleanupExcludesInheritedDisposalButKeepsADeclaredDrop(bool constructed)
    {
        var parent = HandBuiltModel.Class("Parent");
        parent.IsDisposableDrop = true;
        var derived = HandBuiltModel.Class("Resource<>", parent);
        derived.IsDisposableDrop = true;
        var unit = new HandBuiltModel().Type("Void");
        derived.MethodsList.Add(new Method("Dispose", unit, [], default));
        IMistType field = constructed ? new ConstructedType(derived, [HandBuiltModel.Class("Item")]) : derived;
        var owner = HandBuiltModel.Class("Holder");
        var resource = HandBuiltModel.Class("Explicit");
        var drop = new Method("Drop", unit, [], default);
        resource.MethodsList.Add(drop);

        Assert.Empty(ReleaseCalls.FieldDrops(CloneDerivation.Empty, field, owner, null, [], false, null));
        Assert.Same(drop, Assert.Single(ReleaseCalls.FieldDrops(CloneDerivation.Empty, resource, owner, null, [], false, null)).Drop);
    }
}