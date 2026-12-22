using Mist.Common.Diagnostics;
using Mist.Driver;
using Mist.Driver.Contracts;

namespace Mist.Tests.Driver;

[Trait("Tier", "2")]
public sealed class CSharpBuildReuseTests : IDisposable
{
    private const string PlainProject =
        "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup></Project>";

    private readonly string root = Path.Combine(Path.GetTempPath(), $"mist_csproj_reuse_{Guid.NewGuid():N}");
    private readonly string head;
    private readonly string project;
    private readonly string source;
    private readonly string output;
    private string? surroundings = "sdk 1";
    private int builds;
    private Action duringBuild = () => { };

    public CSharpBuildReuseTests()
    {
        head = Write("ref: refs/heads/main", ".git", "HEAD");
        _ = Write("commit 1", ".git", "refs", "heads", "main");
        project = Write(PlainProject, "Lib", "Lib.csproj");
        source = Write("class A;", "Lib", "Code", "A.cs");
        output = Path.Combine(root, "Lib", "bin", "Debug", "net10.0", "Lib.dll");
    }

    public void Dispose()
    {
        Directory.Delete(root, recursive: true);
    }

    [Fact]
    public void AnUnchangedProject_IsNotBuiltAgain_AndDescribesTheSameAssembly()
    {
        var first = Build();
        var second = Build();

        Assert.Equal(1, builds);
        Assert.Equal(output, second.Path);
        Assert.Equal<string>(first.Closure, second.Closure);
        Assert.Equal(first.RuntimeConfigPath, second.RuntimeConfigPath);
    }

    [Theory]
    [InlineData("source touched")]
    [InlineData("source edited")]
    [InlineData("source added")]
    [InlineData("source deleted")]
    [InlineData("project edited")]
    [InlineData("commit moved")]
    [InlineData("surroundings changed")]
    [InlineData("output replaced")]
    [InlineData("output deleted")]
    [InlineData("closure changed")]
    [InlineData("stamp damaged")]
    public void AChangedInputOrOutput_BuildsAgain(string change)
    {
        _ = Build();

        Change(change);
        _ = Build();

        Assert.Equal(2, builds);
    }

    [Theory]
    [InlineData("target added")]
    [InlineData("import restored")]
    [InlineData("user file added")]
    [InlineData("linked resource added")]
    [InlineData("surroundings unknown")]
    [InlineData("commit unreadable")]
    public void AnInputThatCannotBeChecked_BuildsEveryTime(string change)
    {
        _ = Build();

        Change(change);
        _ = Build();
        _ = Build();

        Assert.Equal(3, builds);
    }

    [Fact]
    public void AnEditMadeDuringTheBuild_BuildsAgain()
    {
        duringBuild = () => File.WriteAllText(source, "class EditedMeanwhile;");
        _ = Build();
        duringBuild = () => { };

        _ = Build();

        Assert.Equal(2, builds);
    }

    private void Change(string change)
    {
        switch(change)
        {
            case "source touched": File.SetLastWriteTimeUtc(source, File.GetLastWriteTimeUtc(source).AddSeconds(1)); break;
            case "source edited": File.WriteAllText(source, "class Edited;"); break;
            case "source added": _ = Write("class B;", "Lib", "B.cs"); break;
            case "source deleted": File.Delete(source); break;
            case "project edited": File.WriteAllText(project, PlainProject.Replace("net10.0<", "net10.0</TargetFramework><Nullable>enable</Nullable><TargetFramework>net10.0<")); break;
            case "commit moved": _ = Write("commit 2", ".git", "refs", "heads", "main"); break;
            case "surroundings changed": surroundings = "sdk 2"; break;
            case "output replaced": File.WriteAllText(output, "another configuration"); break;
            case "output deleted": File.Delete(output); break;
            case "closure changed": File.Delete(Path.Combine(Path.GetDirectoryName(output)!, "Dependency.dll")); break;
            case "stamp damaged": File.WriteAllText(Directory.GetFiles(Path.Combine(root, "Lib", "obj"), "*.mist-stamp").Single(), "?"); break;
            case "target added": File.WriteAllText(project, PlainProject.Replace("</Project>", "<Target Name=\"T\" /></Project>")); break;
            case "import restored": _ = Write("<Project />", "Lib", "obj", "Lib.csproj.tool.targets"); break;
            case "user file added": _ = Write("<Project />", "Lib", "Lib.csproj.user"); break;
            case "linked resource added": _ = Write("<root />", "Lib", "Strings.resx"); break;
            case "surroundings unknown": surroundings = null; break;
            case "commit unreadable": File.Delete(head); break;
            default: throw new ArgumentOutOfRangeException(nameof(change), change, null);
        }
    }

    private ExternalAssembly Build()
    {
        var diagnostics = new DiagnosticBag();
        var reference = new ExternalReference("Lib", project, ReferenceKind.CSharpProject, "/work/App/mist.toml");

        var assembly = CSharpProjectBuilder.Build(
            reference, "net10.0", "/work/App/mist.toml", diagnostics, Run, new CSharpBuildReuse(_ => surroundings));

        Assert.False(diagnostics.HasErrors);
        return Assert.IsType<ExternalAssembly>(assembly);
    }

    private DotnetOutcome Run(DotnetInvocation invocation)
    {
        if(!invocation.Arguments.StartsWith("build ", StringComparison.Ordinal))
        {
            return new DotnetOutcome(0, output, "", TimedOut: false);
        }

        builds++;
        duringBuild();
        _ = Write("", "Lib", "obj", "Lib.csproj.nuget.g.props");
        foreach(var name in new[] { "Lib.dll", "Dependency.dll", "Lib.runtimeconfig.json" })
        {
            _ = Write("built", "Lib", "bin", "Debug", "net10.0", name);
        }

        return new DotnetOutcome(0, "", "", TimedOut: false);
    }

    private string Write(string contents, params string[] path)
    {
        var file = Path.Combine([root, .. path]);
        _ = Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, contents);
        return file;
    }
}