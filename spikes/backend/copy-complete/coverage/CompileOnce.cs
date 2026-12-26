using System.Reflection;
using Xunit;

namespace Spike.Coverage;

public sealed class CompileOnce
{
    /// <summary>
    /// Runs the CLI's own entry point once, in this process, so the collector sees every backend line the compile reaches.
    /// MIST_SPIKE_SPECIALIZE_ALL is read from the environment the test host was started with.
    /// </summary>
    [Fact]
    public void AllFeaturesV2()
    {
        var root = AppContext.BaseDirectory;
        while(!File.Exists(Path.Combine(root, "Mist.slnx")))
        {
            root = Path.GetDirectoryName(root) ?? throw new InvalidOperationException("repository root not found");
        }

        // MIST_SPIKE_COVERAGE_PROJECT names another project, relative to the repository root.
        var project = Environment.GetEnvironmentVariable("MIST_SPIKE_COVERAGE_PROJECT") ?? Path.Combine("samples", "AllFeaturesV2");
        var entry = Assembly.Load("mist").EntryPoint ?? throw new InvalidOperationException("the CLI has no entry point");
        var exit = (int)entry.Invoke(null, [new[] { "build", Path.Combine(root, project), "--quiet" }])!;
        Assert.Equal(0, exit);
    }
}
