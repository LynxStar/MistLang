using System.Collections.Immutable;
using Mist.Backends.Contracts;
using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Common.Diagnostics;
using Mist.Driver.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

using CompilationUnit = Mist.ProgramModel.Model.CompilationUnit;

namespace Mist.Tests.Backend;

[Trait("Tier", "3")]
public sealed class SlotBridgeTranspilationTests : IDisposable
{
    private static readonly MemberModifiers Public = new() { Accessibility = Accessibility.Public };

    private readonly string outputDir = Path.Combine(Path.GetTempPath(), "mist-slot-bridge-" + Guid.NewGuid().ToString("N"));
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
    public void APropertyTypedByAParameterizedTypeSlot_ReadsTheConformersOwnPropertyThroughTheErasedInterface()
    {
        var self = built.Model.AddSelfAssembly("Probe", isLibrary: true);
        var unit = new CompilationUnit { SourcePath = "Program.mist", RelativePath = "" };
        self.CompilationUnits.Add(unit);
        var bound = Declare(unit, new AbstractType("IValue", "Probe", new Scope(null), null, null) { Assembly = self, Modifiers = Public });
        var boxer = Declare(unit, new AbstractType("IBoxer", "Probe", new Scope(null), null, null) { Assembly = self, Modifiers = Public });
        var slot = new TypeSlot("Held<>", 0, boxer.Scope, boxer);
        slot.TypeParametersList.Add(new TypeParameter("V", 0, boxer.Scope, slot));
        slot.ConstraintsList.Add(new TypeConstraint(bound));
        boxer.TypeSlotsList.Add(slot);
        AddValue(boxer, new ConstructedType(slot, [built.Type("String")]));

        var crater = Declare(unit, new ClassType("Crater", "Probe", new Scope(null), null, null) { Assembly = self, Modifiers = Public });
        crater.BaseAbstractTypes.Add(boxer);
        var held = new ClassType("Held<>", "Probe", new Scope(crater.Scope), crater, null) { Assembly = self, Modifiers = Public };
        held.TypeParametersList.Add(new TypeParameter("V", 0, held.Scope, held));
        held.BaseAbstractTypes.Add(bound);
        crater.NestedTypes.Add(held);
        AddValue(crater, new ConstructedType(held, [built.Type("String")]));

        Assert.NotNull(Transpile());

        Assert.Empty(diagnostics.ToImmutableArray());
        var emitted = string.Join('\n', Directory.EnumerateFiles(outputDir, "*.cs", SearchOption.AllDirectories).Select(File.ReadAllText));
        Assert.Contains("public IValue Value { get; }", emitted, StringComparison.Ordinal);
        Assert.Contains("public Crater.Held<string> Value { get; }", emitted, StringComparison.Ordinal);
        Assert.Contains("IValue IBoxer.Value => this.Value;", emitted, StringComparison.Ordinal);
    }

    private T Declare<T>(CompilationUnit unit, T type) where T : DeclaredType
    {
        _ = built.Model.RegisterType(type);
        unit.Types.Add(type);
        return type;
    }

    private static void AddValue(MemberType owner, IMistType type)
    {
        owner.PropertiesList.Add(new Property("Value", type, Public)
        {
            DeclaringType = owner,
            Getter = new PropertyAccessor { IsAuto = true },
        });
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