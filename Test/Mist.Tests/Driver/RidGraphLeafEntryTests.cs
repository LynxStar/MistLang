using Mist.Driver;

namespace Mist.Tests.Driver;

[Trait("Tier", "2")]
public sealed class RidGraphLeafEntryTests
{
    [Fact]
    public void AnEntryWithoutImports_IsContainedAndEndsOnlyItsOwnBranch()
    {
        var graph = RidGraph.Parse("""
            {
              "runtimes": {
                "target": { "#import": ["base", "sibling"] },
                "base": {},
                "sibling": { "#import": ["other"] },
                "other": { "#import": [] }
              }
            }
            """);

        Assert.NotNull(graph);
        Assert.True(RidGraph.Contains(graph, "base"));
        Assert.Equal<string>(["base"], RidGraph.FallbackOrder(graph, "base"));
        Assert.Equal<string>(["target", "base", "sibling", "other"], RidGraph.FallbackOrder(graph, "target"));
    }
}