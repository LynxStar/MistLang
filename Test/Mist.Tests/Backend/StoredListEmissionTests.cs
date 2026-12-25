using System.Collections.Immutable;
using Mist.Backends.Contracts;
using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Common.Diagnostics;
using Mist.Driver.Contracts;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

using CompilationUnit = Mist.ProgramModel.Model.CompilationUnit;

namespace Mist.Tests.Backend;

[Trait("Tier", "3")]
public sealed class StoredListEmissionTests : IDisposable
{
    private static readonly MemberModifiers Public = new() { Accessibility = Accessibility.Public };

    private readonly string outputDir = Path.Combine(Path.GetTempPath(), "mist-stored-list-" + Guid.NewGuid().ToString("N"));
    private readonly HandBuiltModel built = new();

    public void Dispose()
    {
        if(Directory.Exists(outputDir))
        {
            Directory.Delete(outputDir, recursive: true);
        }
    }

    [Fact]
    public void AStoredListIsNamedInSignaturesAndNeverDeclared()
    {
        var self = built.Model.AddSelfAssembly("Probe", isLibrary: true);
        var unit = new CompilationUnit { SourcePath = "Shelf.mist", RelativePath = "" };
        self.CompilationUnits.Add(unit);
        var list = Declare(unit, self, "List<>", "Standard");
        list.StoredByTarget = true;
        list.TypeParametersList.Add(new TypeParameter("T", 0, new Scope(null), list));
        var other = Declare(unit, self, "List", "Probe");
        var shelf = Declare(unit, self, "Shelf", "Probe");
        var names = built.Interner.GetOrCreateConstructedType(list, [built.Type("String")]);
        shelf.FieldsList.Add(new Field("Names", names, OwnershipKind.Unrestricted, Public) { DeclaringType = shelf });
        shelf.FieldsList.Add(new Field("Other", other, OwnershipKind.Unrestricted, Public) { DeclaringType = shelf });

        var emitted = Emit();

        Assert.Contains("public System.Collections.Generic.List<string> Names", emitted, StringComparison.Ordinal);
        Assert.Matches(@"public (?!System)\S*List Other", emitted);
        Assert.Equal(1, emitted.Split("public class List").Length - 1);
    }

    private ClassType Declare(CompilationUnit unit, MistAssembly assembly, string name, string namespaceName)
    {
        var type = new ClassType(name, namespaceName, new Scope(null), null, null) { Assembly = assembly, Modifiers = Public };
        _ = built.Model.RegisterType(type);
        unit.Types.Add(type);
        return type;
    }

    private string Emit()
    {
        var diagnostics = new DiagnosticBag();
        var options = new CompilerOptions(
            ProjectFolder: outputDir,
            SourcePaths: ImmutableArray.Create("Shelf.mist"),
            Backend: new BackendId("csharp"),
            OutputDirectory: outputDir,
            BinDirectory: Path.Combine(outputDir, "bin"),
            ProjectName: "Probe",
            NamespaceRoot: "Probe",
            OutputType: ProjectOutputType.Library);

        Assert.NotNull(new CSharpEmitterV2(built.Model, options, [], diagnostics, _ => null).Transpile());
        Assert.Empty(diagnostics.ToImmutableArray());
        return string.Join("\n", Directory.EnumerateFiles(outputDir, "*.cs", SearchOption.AllDirectories).Select(File.ReadAllText));
    }
}