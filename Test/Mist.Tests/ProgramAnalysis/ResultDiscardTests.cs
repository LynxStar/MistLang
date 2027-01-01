using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.HandBuiltModel;

namespace Mist.Tests.ProgramAnalysis;

public sealed class ResultDiscardTests
{
    private readonly ResultModel shapes = new(projected: true);

    [Fact]
    [Trait("Tier", "1")]
    public void OnlyAnUnacknowledgedResultRequiresDiscard()
    {
        var result = shapes.Result(shapes.Void, shapes.Text);
        var call = Call(result);
        var store = new AssignmentExpression(Node(), new LocalReferenceExpression(Node(), new LocalVariable("saved", result)), call, result);

        Assert.Same(ProgramAnalysisDiagnostics.DiscardedResult, ResultAnalyzer.JudgeDiscard(new ExpressionStatement(call)));
        Assert.Null(ResultAnalyzer.JudgeDiscard(new ExpressionStatement(call) { IsExplicitDiscard = true }));
        Assert.Null(ResultAnalyzer.JudgeDiscard(new ExpressionStatement(store)));
        Assert.Null(ResultAnalyzer.JudgeDiscard(new ExpressionStatement(Call(shapes.Void))));
        Assert.Null(ResultAnalyzer.JudgeDiscard(new ExpressionStatement(Call(shapes.Integer))));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void OnlyDeclaredBoundsThatEstablishResultRequireAcknowledgement()
    {
        var t = new TypeParameter("T", 0, shapes.Definition.Scope, null);
        var u = new TypeParameter("U", 1, shapes.Definition.Scope, null);
        var statement = new ExpressionStatement(Call(t));

        Assert.Null(ResultAnalyzer.JudgeDiscard(statement));
        t.ConstraintsList.Add(new TypeConstraint(u));
        u.ConstraintsList.Add(new TypeConstraint(t));
        Assert.Null(ResultAnalyzer.JudgeDiscard(statement));
        u.ConstraintsList.Add(new TypeConstraint(shapes.Result(shapes.Integer, shapes.Text)));
        Assert.Same(ProgramAnalysisDiagnostics.DiscardedResult, ResultAnalyzer.JudgeDiscard(statement));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void AUnionThatMayHoldAResultRequiresAcknowledgement()
    {
        var result = shapes.Result(shapes.Integer, shapes.Text);
        var optional = shapes.Built.Interner.GetOrCreateUnionType([result, shapes.Void]);
        var plain = shapes.Built.Interner.GetOrCreateUnionType([shapes.Integer, shapes.Void]);
        var bounded = new TypeParameter("T", 0, shapes.Definition.Scope, null);
        bounded.ConstraintsList.Add(new TypeConstraint(result));

        Assert.Same(ProgramAnalysisDiagnostics.DiscardedResult, ResultAnalyzer.JudgeDiscard(new ExpressionStatement(Call(optional))));
        Assert.Same(ProgramAnalysisDiagnostics.DiscardedResult, ResultAnalyzer.JudgeDiscard(new ExpressionStatement(Call(shapes.Built.Interner.GetOrCreateUnionType([bounded, shapes.Void])))));
        Assert.Null(ResultAnalyzer.JudgeDiscard(new ExpressionStatement(Call(optional)) { IsExplicitDiscard = true }));
        Assert.Null(ResultAnalyzer.JudgeDiscard(new ExpressionStatement(Call(plain))));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void OverwritingABoundResultIsAcknowledged()
    {
        var result = shapes.Result(shapes.Integer, shapes.Text);
        var slot = new LocalReferenceExpression(Node(), new LocalVariable("saved", result));

        Assert.Null(ResultAnalyzer.JudgeDiscard(new ExpressionStatement(new ReplaceExpression(Node(), slot, Call(result), result))));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void OnlyTheBareStatementIsReportedInABodyThatAlsoUsesResults()
    {
        var result = shapes.Result(shapes.Integer, shapes.Text);
        var bare = Call(result, 31);
        var body = Block(
            new LocalDeclarationStatement(new LocalVariable("saved", result), Call(result)),
            new LocalDeclarationStatement(new LocalVariable("_", result) { IsDiscard = true }, Call(result)),
            new ExpressionStatement(new InvocationExpression(Node(), Literal(shapes.Void), [Call(result)], shapes.Void, null, [result])),
            new ExpressionStatement(new MemberAccessExpression(Node(), Call(result), "IsSuccess", shapes.Boolean)),
            new ExpressionStatement(Call(result)) { IsExplicitDiscard = true },
            new ExpressionStatement(bare),
            new ReturnStatement(Call(result), result));

        var finding = Assert.Single(shapes.Built.Analyze(new ResultAnalyzer(), body));
        Assert.Equal("MIST0730", finding.Number.Value);
        Assert.Equal(DiagnosticHelper.ResolveLocation(bare.Node).Location, finding.Location);
    }

    [Fact]
    [Trait("Tier", "1")]
    public void ExplicitDiscardEndsTheFreshLinearResultOnce()
    {
        var lifetime = new LifetimeFragments();
        var result = shapes.Result(lifetime.Token, shapes.Text);
        var make = new Method("Make", result, [], new MemberModifiers { IsStatic = true, IsOwned = true }) { DeclaringType = lifetime.Sink };
        var call = lifetime.Call(make);
        var statement = new ExpressionStatement(call) { IsExplicitDiscard = true };

        Assert.Same(call, Assert.Single(EndedValues.EndingAt(new FlowGraphs(), statement)).Value);
    }

    private InvocationExpression Call(IMistType type, int offset = 0)
    {
        return new InvocationExpression(Node(offset), Literal(shapes.Void), [], type, null, []);
    }
}