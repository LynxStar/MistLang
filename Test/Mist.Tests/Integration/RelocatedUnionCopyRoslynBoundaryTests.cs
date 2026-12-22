using Microsoft.CodeAnalysis.CSharp;
using Mist.Backends.CSharpTranspiler;
using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.Tests.Helpers;

namespace Mist.Tests.Integration;

[Trait("Tier", "4")]
public sealed class RelocatedUnionCopyRoslynBoundaryTests
{
    [Theory]
    [InlineData(Accessibility.Private)]
    [InlineData(Accessibility.Protected)]
    public void TheAccessWrittenForARelocatedCopysHelpers_IsConsistentToRoslyn(Accessibility access)
    {
        var copy = new RelocatedUnionCopy(access);
        var diagnostics = new DiagnosticBag();
        var writer = new CSharpWriter();
        var anyEmitted = false;

        using(UnionSpecialization.Enter(copy.Built.Model, diagnostics))
        {
            var unions = copy.Built.Interner.UnionTypes.Where(union => !CSharpEmitterV2.IsOpen(union)).ToList();
            using var names = UnionCarrierNames.Disambiguating(unions);
            using var carriers = UnionCarriers.Enter(unions);
            writer.WriteLine("namespace Probe {");
            TypeEmitter.Emit(copy.Outer, new ConstraintClosureMap(), new VariadicUseRegistry(), writer, diagnostics, ref anyEmitted);
            writer.WriteLine("}");
            UnionCarriers.EmitGlobal(writer);
        }

        Assert.Empty(diagnostics.Admitted);
        var compilation = CSharpCompilation.Create("RelocatedUnionCopy", [CSharpSyntaxTree.ParseText(writer.ToString(), CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview))],
            CSharpCompilationDriver.CoreReferences, new CSharpCompilationOptions(Microsoft.CodeAnalysis.OutputKind.DynamicallyLinkedLibrary));
        Assert.DoesNotContain(compilation.GetDiagnostics(), diagnostic => diagnostic.Severity == Microsoft.CodeAnalysis.DiagnosticSeverity.Error);
    }
}