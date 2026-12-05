using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Model.Members;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "1")]
public sealed class ReadonlyRefReturnDecisionTests
{
    [Fact]
    public void AStructMethodWithAmbiguousModifiersIsRefused()
    {
        var owner = HandBuiltModel.Struct("Cell");
        var method = new Method("View", new HandBuiltModel().Type("Int32"), [],
            new MemberModifiers { IsRef = true, IsReadonly = true })
        { DeclaringType = owner };
        var diagnostics = new DiagnosticBag(PipelineStage.Backend);

        MethodEmitter.ReportReadonlyRefReturn(method, HandBuiltModel.Node(), diagnostics);

        Assert.Equal("MIST0009", Assert.Single(diagnostics.ToImmutableArray()).Number.Value);
    }

    [Fact]
    public void AResolvedReadonlyRefReturnIsSpelledAsRefReadonly()
    {
        var owner = HandBuiltModel.Class("Program");
        var method = new Method("View", new HandBuiltModel().Type("Int32"), [],
            new MemberModifiers { IsRef = true, ReturnsReadonlyRef = true })
        { DeclaringType = owner };

        Assert.Equal("ref readonly int", MethodEmitter.EmitReturnType(method));
    }
}