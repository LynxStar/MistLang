using SnippetEmitter;

namespace Mist.Tests.Tools;

[Trait("Tier", "1")]
public sealed class SnippetWorkerResponseTests
{
    [Fact]
    public void AcceptsResultsInAssignedOrder()
    {
        SnippetWorkers.ValidateResponse(["second.mist", "first.mist"],
            [Result("second.mist"), Result("first.mist")], 0);
    }

    [Fact]
    public void RefusesMissingResult()
    {
        _ = Assert.Throws<IOException>(() => SnippetWorkers.ValidateResponse(["second.mist", "first.mist"],
            [Result("second.mist")], 0));
    }

    [Theory]
    [InlineData("second.mist", "other.mist")]
    [InlineData("first.mist", "second.mist")]
    public void RefusesResultsThatDoNotMatchAssignedPathsInOrder(string first, string second)
    {
        _ = Assert.Throws<IOException>(() => SnippetWorkers.ValidateResponse(["second.mist", "first.mist"],
            [Result(first), Result(second)], 0));
    }

    private static SnippetResult Result(string path)
    {
        return new SnippetResult(path, "class Example {}", "", 0, 1, []);
    }
}