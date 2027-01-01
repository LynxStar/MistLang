using Mist.Backends.CSharpTranspiler.Emitter.Data;
using Mist.Common.Diagnostics;

namespace Mist.Tests.Backend.Emitter;

[Trait("Tier", "1")]
public sealed class UnsupportedConstructTests
{
    [Fact]
    public void AnUnsupportedConstructNamesTheEmitterAndTheConstruct()
    {
        var diagnostics = new DiagnosticBag(PipelineStage.Backend);

        new UnsupportedConstructException("a statement lambda in an expression tree").Report(diagnostics);

        var finding = Assert.Single(diagnostics.Admitted);
        Assert.Same(BackendDiagnostics.UnsupportedConstruct, finding.Descriptor);
        Assert.Equal("The C# emitter does not support a statement lambda in an expression tree.", finding.Message);
    }
}