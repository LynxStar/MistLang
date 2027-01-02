using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Model.Scopes;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "1")]
public sealed class OptionalApplicationRegistryTests
{
    private readonly HandBuiltModel model = new();
    private readonly OptionalApplicationRegistry registry = new();

    [Fact]
    public void AnApplicationKeepsTheTypeAsWrittenWithItsPlaceAndEveryRepeat()
    {
        var inner = model.Interner.GetOrCreateUnionType([model.Type("Int32"), model.Type("Void")]);
        var node = HandBuiltModel.Node(37);
        var scope = new Scope(null);

        registry.Record(inner, node, scope);
        registry.Record(inner, node, scope);

        Assert.Equal(2, registry.Applications.Count);
        Assert.NotSame(registry.Applications[0], registry.Applications[1]);
        Assert.All(registry.Applications, application =>
        {
            Assert.Same(inner, application.Inner);
            Assert.Same(node, application.Node);
            Assert.Same(scope, application.BoundIn);
        });
    }

    [Fact]
    public void AnAbsorbedTrialFollowsItsParentAndNeitherSeesTheOthersLaterRecords()
    {
        var (before, tried, after, late) = (model.Type("Int32"), model.Type("String"), model.Type("Boolean"), model.Type("Char"));
        var trial = new OptionalApplicationRegistry();
        var view = registry.Applications;
        registry.Record(before, HandBuiltModel.Node(1));
        trial.Record(tried, HandBuiltModel.Node(2));
        Assert.Same(before, Assert.Single(view).Inner);

        registry.Absorb(trial);
        registry.Record(after, HandBuiltModel.Node(3));
        trial.Record(late, HandBuiltModel.Node(4));

        Assert.Equal([before, tried, after], view.Select(application => application.Inner));
        Assert.Same(trial.Applications[0], view[1]);
        Assert.Equal([tried, late], trial.Applications.Select(application => application.Inner));
    }
}