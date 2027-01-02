using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

using static Mist.Tests.Helpers.CallFragments;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class InferenceBoundsCallTests
{
    [Fact]
    public void AContextualLambdaUsesTheWiderBoundAndItsNestedCallTeachesTheResult()
    {
        var f = new CallFragments();
        var api = f.Class("Api");
        var wide = f.Type("Int64");
        var map = Generic(api, "Map", true, ["T", "R"], p => p[1],
            p => [p[0], p[0], new FunctionType([p[0]], p[1])]);
        var pick = Generic(api, "Pick", true, ["U"], p => p[0], p => [p[0], p[0]]);

        var call = f.Initializer<InvocationExpression>("var value = Api.Map(1, 2L, x => Api.Pick(x, 3L));");

        Assert.Empty(f.Errors());
        Assert.Same(map, call.Method);
        Assert.Equal([wide, wide], Assert.IsType<MemberAccessExpression>(call.Receiver).TypeArguments);
        var lambda = Assert.IsType<LambdaExpression>(call.Arguments[2]);
        Assert.Same(wide, Assert.Single(lambda.Parameters).Type);
        var nested = Assert.Single(f.Built.Model.GenericCalls.All(), generic => ReferenceEquals(generic.Method, pick));
        Assert.Same(wide, Assert.Single(nested.TypeArguments));
    }

    [Theory]
    [InlineData("x => x", false, "MIST0392")]
    [InlineData("(x, y) => x", true, "MIST0391")]
    public void AConflictIsReportedOnlyWhenTheCallableHasEvidenceForAllItsInputs(string lambda, bool needsHole, string expected)
    {
        var f = new CallFragments();
        var api = f.Class("Api");
        _ = Generic(api, "Map", true, ["T", "U", "R"], p => p[2],
            p => [p[0], p[0], new FunctionType(needsHole ? [p[0], p[1]] : [p[0]], p[2])]);

        _ = f.Declare($"var value = Api.Map(1, \"mist\", {lambda});");

        var diagnostic = Assert.Single(f.Errors());
        Assert.Equal(expected, diagnostic.Number.Value);
        if(!needsHole)
        {
            Assert.Contains("'T' the types 'int', 'string'", diagnostic.Message);
        }
    }
}