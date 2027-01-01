using Mist.Backends.CSharpTranspiler.Emitter.Data;
using Mist.Backends.CSharpTranspiler.Emitter.Steps;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend.Emitter.Steps;

public sealed class InspectionTests
{
    [Fact]
    [Trait("Tier", "2")]
    public void InspectionFindsBothOperandsAndTheFollowingStatement()
    {
        var f = new LifetimeFragments();
        var node = HandBuiltModel.Node();
        var left = new TypeReferenceExpression(node, f.Int32);
        var right = new CloneExpression(node, HandBuiltModel.Literal(f.Int32, 9));
        var sum = new BinaryExpression(node, left, BinaryOperatorKind.Add, right, f.Int32);
        var block = HandBuiltModel.Block(LifetimeFragments.Run(sum), new UnsupportedStatement(node));
        var method = f.Function("Check", block);
        var request = TestRequests.Create(method, block, TypeSubstitution.Empty, LifetimePlan.Empty,
            new([]), f.Boolean, f.Int32);
        var refusals = new BodyRefusals();

        var first = Assert.Throws<UnsupportedConstructException>(() => BodyLowering.Lower(request));
        BodyLowering.Inspect(request, refusals);

        Assert.Equal("expression: TypeReferenceExpression", first.Message);
        Assert.Equal(["expression: CloneExpression", "expression: TypeReferenceExpression", "statement: UnsupportedStatement"],
            refusals.Reasons.Order(StringComparer.Ordinal));
    }
}