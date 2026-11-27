using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "1")]
public sealed class PendingCloneEmissionTests
{
    [Fact]
    public void AnElidedPendingCloneIsEmittedAsItsBareSource()
    {
        var local = new LocalVariable("shared", HandBuiltModel.OwnedClass("Engine"));
        var clone = new CloneExpression(HandBuiltModel.Node(), new LocalReferenceExpression(HandBuiltModel.Node(), local)) { PendingFrom = local, IsElided = true };
        var writer = new CSharpWriter();

        BodyEmitter.EmitExpression(clone, writer, new DiagnosticBag());

        Assert.Equal("shared", writer.ToString());
    }
}