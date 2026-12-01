using Mist.Common.Diagnostics;
using Mist.Common.Source;
using Mist.Generated;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Scaffolding;
using Mist.ProgramModel.Construction.Types;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Generators;
using Mist.Tests.Helpers;
using Model = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.Tests.Construction;

/// <summary>
/// A file with no file-scoped namespace takes its namespace from its folder relative to the
/// project folder (inferred-namespaces Requirement 3.2-3.6). Only string paths are handed in; no
/// file is read.
/// </summary>
[Trait("Tier", "2")]
public sealed class InferredNamespaceFolderTests
{
    private const string Root = "Root";

    private static readonly string ProjectFolder = Path.GetFullPath("/project");

    [Theory]
    [InlineData("", "Root")]
    [InlineData("Entities", "Root.Entities")]
    [InlineData("Models/Game", "Root.Models.Game")]
    public void EachFolderBetweenTheProjectAndTheFileBecomesASegment(string folders, string expected)
    {
        var path = Path.Combine([ProjectFolder, .. folders.Split('/', StringSplitOptions.RemoveEmptyEntries), "Value.mist"]);
        var f = new Construction();

        var (fileNamespace, type) = f.Build(path, ProjectFolder);

        Assert.Equal(expected, fileNamespace);
        Assert.Equal($"{expected}.Value", type.FullyQualifiedName);
        Assert.Equal([expected], f.Model.Namespaces.Keys);
    }

    /// <summary>
    /// The path is spelled with the platform's alternate separator after a natively spelled
    /// project folder. On Windows that is '/' against '\'; where the two separators coincide this
    /// repeats the nested row above.
    /// </summary>
    [Fact]
    public void AlternateSeparatorsInTheSourcePathBecomeDots()
    {
        var path = string.Join(Path.AltDirectorySeparatorChar, ProjectFolder, "Models", "Game", "Value.mist");
        var f = new Construction();

        var (fileNamespace, _) = f.Build(path, ProjectFolder);

        Assert.Equal("Root.Models.Game", fileNamespace);
    }

    /// <summary>The CLI passes <c>Path.GetFullPath</c> of the folder it was given, which keeps a trailing separator.</summary>
    [Theory]
    [InlineData("", "Root")]
    [InlineData("Models/Game", "Root.Models.Game")]
    public void ATrailingSeparatorOnTheProjectFolderAddsNothing(string folders, string expected)
    {
        var projectFolder = ProjectFolder + Path.DirectorySeparatorChar;
        var path = Path.Combine([ProjectFolder, .. folders.Split('/', StringSplitOptions.RemoveEmptyEntries), "Value.mist"]);
        var f = new Construction();

        var (fileNamespace, _) = f.Build(path, projectFolder);

        Assert.Equal(expected, fileNamespace);
    }

    private sealed class Construction
    {
        public Model Model { get; } = new();
        public DiagnosticBag Diagnostics { get; } = new();
        private readonly BuilderContext context;

        public Construction()
        {
            context = new BuilderContext(Model, Diagnostics, NullAmbientTypeProvider.Instance);
            _ = Model.AddSelfAssembly("Test");
        }

        /// <summary>Builds a file holding one top-level class, <c>Value</c>, and no namespace declaration.</summary>
        public (string Namespace, DeclaredType Type) Build(string path, string projectFolder)
        {
            var ast = new CompilationUnitNode
            {
                Items =
                [
                    new TypeItemTopLevelItemNode
                    {
                        TypeDeclaration = new BodyTypeTypeDeclarationNode
                        {
                            TypeBody = new TypeBodyDeclarationNode
                            {
                                Keyword = new ClassKeywordTypeKeywordNode(),
                                Name = MistTypeGenerator.MakeToken("Value"),
                                Members = [],
                            },
                        },
                    },
                ],
            };
            var file = new FileScope(context.ScopeFor(Model.SelfAssembly!), Model, Diagnostics);
            var fileNamespace = Assert.IsType<string>(new NamespaceBuilder(context).Build(file, ast, new SourceText(path, ""), Root, projectFolder));
            var type = Assert.Single(new TypeBuilder(context).Build(file, fileNamespace, ast, Model.SelfAssembly!).Types);
            Assert.Empty(Diagnostics.ToImmutableArray());
            return (fileNamespace, type);
        }
    }
}