using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Rules;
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
public sealed class ResultExchangeProvenanceTests
{
    private readonly ResultModel shapes = new();

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void SwapTransfersErrorProvenanceToTheOppositeLocal(bool leftStartsWithError)
    {
        var error = Error();
        var left = new LocalVariable("left", shapes.Text);
        var right = new LocalVariable("right", shapes.Text);
        var leftIdentity = new ResultIdentityExpression(Node(10), Read(left));
        var rightIdentity = new ResultIdentityExpression(Node(20), Read(right));
        var body = InFailureArm(error,
            new LocalDeclarationStatement(left, leftStartsWithError ? Read(error) : Plain()),
            new LocalDeclarationStatement(right, leftStartsWithError ? Plain() : Read(error)),
            new ExpressionStatement(new SwapExpression(Node(), Read(left), Read(right), shapes.Void)),
            new LocalDeclarationStatement(new LocalVariable("leftValue", shapes.Text), leftIdentity),
            new LocalDeclarationStatement(new LocalVariable("rightValue", shapes.Text), rightIdentity));

        AssertOnlyRefused(body, leftStartsWithError ? rightIdentity : leftIdentity);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ReplaceYieldsOldProvenanceAndStoresNewProvenance(bool slotStartsWithError)
    {
        var error = Error();
        var slot = new LocalVariable("slot", shapes.Text);
        var replace = new ReplaceExpression(Node(), Read(slot), slotStartsWithError ? Plain() : Read(error), shapes.Text);
        var yieldedIdentity = new ResultIdentityExpression(Node(10), replace);
        var storedIdentity = new ResultIdentityExpression(Node(20), Read(slot));
        var body = InFailureArm(error,
            new LocalDeclarationStatement(slot, slotStartsWithError ? Read(error) : Plain()),
            new LocalDeclarationStatement(new LocalVariable("yieldedValue", shapes.Text), yieldedIdentity),
            new LocalDeclarationStatement(new LocalVariable("storedValue", shapes.Text), storedIdentity));

        AssertOnlyRefused(body, slotStartsWithError ? yieldedIdentity : storedIdentity);
    }

    private LocalVariable Error()
    {
        return new LocalVariable("error", shapes.Text) { IsKnownResultError = true };
    }

    private static LocalReferenceExpression Read(LocalVariable local)
    {
        return new LocalReferenceExpression(Node(), local);
    }

    private LiteralExpression Plain()
    {
        return Literal(shapes.Text, "plain");
    }

    private Block InFailureArm(LocalVariable error, params Statement[] statements)
    {
        var resultType = shapes.Result(shapes.Integer, shapes.Text);
        var result = new LocalVariable("result", resultType) { Parameter = new Parameter("result", resultType) };
        var inspection = shapes.Inspect(Read(result));
        var failure = shapes.Built.Interner.GetOrCreateTupleType([shapes.False, shapes.Text]);
        var pattern = new TuplePattern(Node(), [shapes.Tag(false), new CatchAllPattern(Node(), shapes.Text, error)], failure, null, null)
        {
            CorrelatedInput = (UnionType)inspection.Type,
            Constituent = failure,
        };
        var condition = new IsPatternExpression(Node(), inspection, pattern, shapes.Boolean);
        return Block(new IfStatement(condition, Block(statements), null));
    }

    private void AssertOnlyRefused(Block body, ResultIdentityExpression rejected)
    {
        var finding = Assert.Single(shapes.Built.Analyze(new ResultAnalyzer(), body));
        Assert.Equal(ProgramAnalysisDiagnostics.ResultErrorIsNotIdentity.Number, finding.Number);
        Assert.Equal(DiagnosticHelper.ResolveLocation(rejected.Node).Location, finding.Location);
    }
}