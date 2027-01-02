using Mist.ProgramModel.Construction.Scaffolding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.Tests.Construction;

[Trait("Tier", "1")]
public sealed class UnitRoutingTests
{
    [Theory]
    [InlineData(true, null, "standard")]
    [InlineData(true, "/lib/mist.toml", "standard")]
    [InlineData(false, null, "self")]
    [InlineData(false, "/lib/mist.toml", "reference /lib/mist.toml")]
    [InlineData(false, "", "reference ")]
    public void AUnitAsksForTheOneAssemblyItsOriginNames(bool isStandard, string? origin, string asked)
    {
        var present = new Routes(isStandard, origin, new MistAssembly("Found", MistAssemblyKind.Self));
        var absent = new Routes(isStandard, origin, null);

        Assert.Same(present.Found, UnitConstruction.Route(present));
        Assert.Same(absent.Fallback, UnitConstruction.Route(absent));

        Assert.Equal([asked], present.Asked);
        Assert.Equal([asked, $"missing {asked.Split(' ')[0]}"], absent.Asked.Select(entry => entry.ToLowerInvariant()));
    }

    [Theory]
    [InlineData(null, @"C:\work", "")]
    [InlineData("", @"C:\work", "")]
    [InlineData(@"C:\work\A.mist", null, "")]
    [InlineData(@"C:\work\A.mist", "", "")]
    [InlineData("A.mist", @"C:\work", "")]
    [InlineData(@"C:\work\A.mist", @"C:\work", "")]
    [InlineData(@"C:\work\Domain\Shapes\A.mist", @"C:\work", @"Domain\Shapes")]
    [InlineData(@"C:\other\A.mist", @"C:\work", @"..\other")]
    public void AUnitsFolderIsThePlatformsAnswerExceptAtTheProjectRoot(string? path, string? folder, string expected)
    {
        Assert.Equal(expected, SourcePaths.RelativeFolder(path, folder, new DrivePaths()));
    }

    [Theory]
    [InlineData("Box<T>", @"C:\work\Lib.mist", 1, "BoxExtensions_Lib_1")]
    [InlineData("<,>", @"C:\work\---.mist", 0, "XExtensions_X_0")]
    [InlineData("3D", @"C:\work\2024-notes.v2.mist", 10, "_3DExtensions__2024notesv2_10")]
    [InlineData("_Größe", @"C:\work\名前_1.mist", 0, "_GrößeExtensions_名前_1_0")]
    [InlineData("Wave\U0001D11E", @"C:\work\٣.mist", 0, "WaveExtensions__٣_0")]
    [InlineData("Greeting", null, 0, "GreetingExtensions_X_0")]
    public void ACarrierKeepsOnlyIdentifierCharactersOfItsReceiverAndFile(string receiver, string? path, int ordinal, string expected)
    {
        var type = new ClassType(receiver, "App", new Scope(null), null, null);

        Assert.Equal(expected, CarrierName.For(type, path, ordinal, new DrivePaths()));
    }

    private sealed class Routes(bool isStandard, string? origin, MistAssembly? found) : IAssemblyRoutes
    {
        public MistAssembly? Found { get; } = found;
        public MistAssembly Fallback { get; } = new("Missing", MistAssemblyKind.Self);
        public List<string> Asked { get; } = [];

        public bool IsStandard()
        {
            return isStandard;
        }

        public string? OriginProject()
        {
            return origin;
        }

        public IAssembly? StandardAssembly()
        {
            return Ask("standard");
        }

        public IAssembly? SelfAssembly()
        {
            return Ask("self");
        }

        public IAssembly? ReferenceAssembly(string projectPath)
        {
            return Ask($"reference {projectPath}");
        }

        public IAssembly Missing(UnitBoundary boundary)
        {
            Asked.Add($"missing {boundary}");
            return Fallback;
        }

        private MistAssembly? Ask(string name)
        {
            Asked.Add(name);
            return Found;
        }
    }

    private sealed class DrivePaths : ISourcePaths
    {
        public string? FolderOf(string path)
        {
            var end = path.LastIndexOf('\\');
            return end < 0 ? "" : path[..end];
        }

        public string RelativeTo(string folder, string path)
        {
            if(path == folder)
            {
                return ".";
            }

            return path.StartsWith(folder + @"\", StringComparison.Ordinal) ? path[(folder.Length + 1)..] : @"..\" + path[(path.LastIndexOf('\\') + 1)..];
        }

        public string StemOf(string path)
        {
            var name = path[(path.LastIndexOf('\\') + 1)..];
            var end = name.LastIndexOf('.');
            return end < 0 ? name : name[..end];
        }
    }
}