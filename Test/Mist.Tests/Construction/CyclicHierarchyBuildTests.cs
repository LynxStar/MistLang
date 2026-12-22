using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Construction;

[Trait("Tier", "3")]
public sealed class CyclicHierarchyBuildTests : ProgramModelProbe
{
    public CyclicHierarchyBuildTests()
        : base("MistCyclicHierarchyBuild_")
    {
    }

    protected override string Fixtures { get; } = "";

    protected override string Preamble { get; } = "";

    [Theory]
    [InlineData("public class First { } public class Second : First { }", true)]
    [InlineData("public class First : Second { } public class Second : First { }", false)]
    [InlineData("public abstract First : Second { } public abstract Second : First { }", false)]
    public void ABodyBindsOnlyWhereEveryBaseChainEnds(string hierarchy, bool binds)
    {
        var model = BuildModel("var one = 1;", hierarchy, "", out _);

        var probe = Assert.IsType<ClassType>(model.TypesByFQN["Probe.Probe"]);
        var body = Assert.Single(probe.MethodsList, method => method.Name == "Run").Body;
        Assert.NotNull(body);
        Assert.Equal(binds, body.Statements.Count > 0);
    }
}