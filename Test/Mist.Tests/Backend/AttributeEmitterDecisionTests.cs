using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Common.Diagnostics;

namespace Mist.Tests.Backend;

[Trait("Tier", "1")]
public sealed class AttributeEmitterDecisionTests
{
    [Fact]
    public void DeclarationWithNoAttributes_EmitsNothing()
    {
        var writer = new CSharpWriter();

        AttributeEmitter.EmitLines([], writer, new DiagnosticBag());

        Assert.Equal("", writer.ToString());
    }
}