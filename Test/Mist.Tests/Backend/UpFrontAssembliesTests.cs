using System.Reflection;
using Mist.Backends.CSharpTranspiler.AmbientProvider;
using Mist.Common.Diagnostics;
using Mist.Tests.Driver;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class UpFrontAssembliesTests : IDisposable
{
    private readonly string directory = Path.Combine(Path.GetTempPath(), "mist-up-front-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Directory.Delete(directory, recursive: true);
    }

    [Theory]
    [InlineData("registered", new string[0])]
    [InlineData("resolved alone", new[] { "Bridge", "Far" })]
    [InlineData("absent", new[] { "Bridge", "Far" })]
    public void AnAssemblyWaits_OnlyWhereEveryTypeItReachesIsRegistered(string library, string[] expected)
    {
        var lib = SyntheticAssembly.Write(library == "absent" ? Path.Combine(directory, "elsewhere") : directory, "Lib", "Lib", "Thing");
        string[] registered =
        [
            SyntheticAssembly.Write(directory, "Alone", "Alone", "Widget"),
            SyntheticAssembly.Write(directory, "Bridge", "Bridge", "Runner", ("Lib", "Lib", "Thing")),
            SyntheticAssembly.Write(directory, "Far", "Far", "Caller", ("Bridge", "Bridge", "Runner")),
        ];

        Assert.Equal(expected, UpFront(library == "registered" ? [.. registered, lib] : registered, library == "resolved alone" ? [lib] : []));
    }

    [Fact]
    public void AParamsCollectionJudgedByItsMembers_PutsEveryAssemblyUpFront()
    {
        var alone = SyntheticAssembly.Write(directory, "Alone", "Alone", "Widget");
        var gathering = typeof(UpFrontAssembliesTests).Assembly.Location;

        Assert.Contains("Alone", UpFront([alone, gathering], []));
    }

    public static int Gathered(params List<int> values)
    {
        return values.Count;
    }

    private static List<string> UpFront(string[] registered, string[] resolvedAlone)
    {
        string[] runtime = [typeof(object).Assembly.Location, Path.Combine(Path.GetDirectoryName(typeof(object).Assembly.Location)!, "System.Runtime.dll")];
        using var context = new MetadataLoadContext(new PathAssemblyResolver([.. runtime, .. registered, .. resolvedAlone]));
        var assemblies = AmbientTypeProviderV2Factory.LoadAssemblies([.. runtime, .. registered], context, new DiagnosticBag());

        return [.. UpFrontAssemblies.Of(assemblies, context, new ClrMetadataRows()).Select(assembly => assembly.GetName().Name!).Order(StringComparer.Ordinal)];
    }
}