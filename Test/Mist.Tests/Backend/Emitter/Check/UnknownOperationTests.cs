using Mist.Backends.CSharpTranspiler.Emitter.Check;
using Mist.Backends.CSharpTranspiler.Emitter.Data;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend.Emitter.Check;

[Trait("Tier", "2")]
public sealed class UnknownOperationTests
{
    private sealed class Unknown(IMistType type) : Operation(null, type);

    [Fact]
    public void ShapeAndPathsIndependentlyRefuseAnOperationWithoutAnInputDescription()
    {
        var type = HandBuiltModel.Class("Item");
        var method = new Method("Probe", type, [], default);
        var request = TestRequests.Create(method, HandBuiltModel.Block(), TypeSubstitution.Empty, LifetimePlan.Empty,
            new([]), HandBuiltModel.Class("Boolean"), HandBuiltModel.Class("Int32"));
        var block = new LoweredBlock(null);
        block.Statements.Add(new Evaluate(null, new Unknown(type)));
        var body = new LoweredBody(request.Body, [], null, block, new BodyReferences([], [], []));

        var shape = Assert.Throws<InvalidOperationException>(() => new BodyShape(request, (_, _) => { }).Check(body));
        var paths = Assert.Throws<InvalidOperationException>(() => new BodyPaths(request, body, (_, _) => { }).Check());

        Assert.Equal("BodyShape has no row for the operation Unknown.", shape.Message);
        Assert.Equal("BodyPaths has no row for the operation Unknown.", paths.Message);
    }
}