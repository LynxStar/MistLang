using System.Collections.Immutable;
using Mist.Backends.Contracts;
using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Common.Diagnostics;
using Mist.Driver.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

using CompilationUnit = Mist.ProgramModel.Model.CompilationUnit;

namespace Mist.Tests.Backend;

public sealed class UncopiedUnionEmissionTests : IDisposable
{
    private static readonly MemberModifiers Public = new() { Accessibility = Accessibility.Public };

    private readonly string outputDir = Path.Combine(Path.GetTempPath(), "mist-uncopied-union-emission-" + Guid.NewGuid().ToString("N"));
    private readonly HandBuiltModel built = new();
    private readonly DiagnosticBag diagnostics = new(PipelineStage.Backend);

    public void Dispose()
    {
        if(Directory.Exists(outputDir))
        {
            Directory.Delete(outputDir, recursive: true);
        }
    }

    [Fact]
    [Trait("Tier", "3")]
    public void AUnionOverACopyThatIsNotEmitted_HasNoCarrierInTheEmittedProgram()
    {
        var self = built.Model.AddSelfAssembly("Probe", isLibrary: true);
        var unit = new CompilationUnit { SourcePath = "Program.mist", RelativePath = "" };
        self.CompilationUnits.Add(unit);
        var grow = new ClassType("Grow<>", "Probe", new Scope(null), null, null) { Assembly = self, Modifiers = Public };
        var parameter = new TypeParameter("T", 0, grow.Scope, grow);
        grow.TypeParametersList.Add(parameter);
        var node = new ClassType("Node", "Probe", grow.Scope, grow, null) { Assembly = self, Modifiers = Public };
        grow.NestedTypes.Add(node);
        _ = built.Model.RegisterType(grow);
        _ = built.Model.RegisterType(node);
        unit.Types.Add(grow);
        _ = Union(parameter);
        _ = Union(node);
        _ = Union(nodeOf(grown(node)));
        _ = grown(built.Type("Int32"));

        Assert.NotNull(Transpile());

        Assert.Empty(diagnostics.ToImmutableArray());
        var unions = File.ReadAllText(Path.Combine(outputDir, "__Unions.g.cs"));
        Assert.Contains("Grow__Standard_Int32.Node", unions, StringComparison.Ordinal);
        Assert.DoesNotContain("Grow__Probe_Grow", unions, StringComparison.Ordinal);

        ConstructedType grown(IMistType argument)
        {
            return built.Interner.GetOrCreateConstructedType(grow, [argument]);
        }

        ConstructedType nodeOf(ConstructedType enclosing)
        {
            return built.Interner.GetOrCreateConstructedType(node, [], enclosing);
        }
    }

    private IMistType Union(IMistType type)
    {
        return built.Interner.GetOrCreateUnionType([type, built.Type("String")]);
    }

    private Startup? Transpile()
    {
        var options = new CompilerOptions(
            ProjectFolder: outputDir,
            SourcePaths: ImmutableArray.Create("Program.mist"),
            Backend: new BackendId("csharp"),
            OutputDirectory: outputDir,
            BinDirectory: Path.Combine(outputDir, "bin"),
            ProjectName: "Probe",
            NamespaceRoot: "Probe",
            OutputType: ProjectOutputType.Library);

        return new CSharpEmitterV2(built.Model, options, [], diagnostics, _ => null).Transpile();
    }
}