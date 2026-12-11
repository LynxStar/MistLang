using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.HandBuiltModel;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class ResultExplicitConversionProvenanceTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WideningConversionPreservesProvenErrorThroughALocalCopy(bool useAsExpression)
    {
        var shapes = new ResultModel();
        var baseError = Class("BaseError");
        var derivedError = Class("DerivedError", baseError);
        var resultType = shapes.Result(shapes.Integer, derivedError);
        var result = new LocalVariable("result", resultType) { Parameter = new Parameter("result", resultType) };
        var plain = new LocalVariable("plain", derivedError) { Parameter = new Parameter("plain", derivedError) };
        var error = new LocalVariable("error", derivedError) { IsKnownResultError = true };
        var inspection = shapes.Inspect(new LocalReferenceExpression(Node(), result));
        var failure = shapes.Built.Interner.GetOrCreateTupleType([shapes.False, derivedError]);
        var pattern = new TuplePattern(Node(), [shapes.Tag(false), new CatchAllPattern(Node(), derivedError, error)], failure, null, null)
        {
            CorrelatedInput = (UnionType)inspection.Type,
            Constituent = failure,
        };
        var condition = new IsPatternExpression(Node(), inspection, pattern, shapes.Boolean);

        var errorCopy = new LocalVariable("errorCopy", baseError);
        var plainCopy = new LocalVariable("plainCopy", baseError);
        var rejected = new ResultIdentityExpression(Node(10), new LocalReferenceExpression(Node(9), errorCopy));
        var admitted = new ResultIdentityExpression(Node(20), new LocalReferenceExpression(Node(19), plainCopy));
        var body = Block(new IfStatement(condition, Block(
            new LocalDeclarationStatement(errorCopy, Widen(error, baseError, useAsExpression)),
            new LocalDeclarationStatement(plainCopy, Widen(plain, baseError, useAsExpression)),
            new LocalDeclarationStatement(new LocalVariable("rejected", baseError), rejected),
            new LocalDeclarationStatement(new LocalVariable("admitted", baseError), admitted)), null));

        var finding = Assert.Single(shapes.Built.Analyze(new ResultAnalyzer(), body));
        Assert.Equal("MIST0482", finding.Number.Value);
        Assert.Equal(DiagnosticHelper.ResolveLocation(rejected.Node).Location, finding.Location);
    }

    private static Expression Widen(LocalVariable local, IMistType target, bool useAsExpression)
    {
        var operand = new LocalReferenceExpression(Node(), local);
        return useAsExpression
            ? new AsExpression(Node(), operand, target, AsConversionKind.Widening, null, target)
            : new CastExpression(Node(), operand, target, [], target);
    }
}