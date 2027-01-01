using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class AnalysisContextGraphTests
{
    [Fact]
    public void AnalyzerContextsInDifferentScopesBuildEachRootOnce()
    {
        var built = new List<object>();
        var graphs = new FlowGraphs(build: (root, introducer, introduced) =>
        {
            built.Add(root);
            return FlowGraphBuilder.Build(root, introducer, introduced, null);
        });
        var model = new HandBuiltModel();
        var body = HandBuiltModel.Block();
        var other = HandBuiltModel.Block();
        var first = model.Context(new DefiniteAssignmentAnalyzer(), new DiagnosticBag(), body, graphs: graphs);
        var second = model.Context(new RefinementAnalyzer(), new DiagnosticBag(), other, graphs: graphs);

        Assert.Empty(built);
        var graph = first.GraphOf(first.Bodies[0]);
        Assert.Same(graph, second.GraphOf(first.Bodies[0]));
        Assert.Same(graph, second.GraphOf(body));
        Assert.NotSame(graph, second.GraphOf(second.Bodies[0]));
        Assert.Equal([body, other], built);
    }

    [Fact]
    public void ContextsShareTheGraphValueTheyAreGiven()
    {
        var model = new HandBuiltModel();
        var body = HandBuiltModel.Block();
        var graphs = new FlowGraphs();
        var first = model.Context(new DefiniteAssignmentAnalyzer(), new DiagnosticBag(), body, graphs: graphs);
        var second = model.Context(new RefinementAnalyzer(), new DiagnosticBag(), body, graphs: graphs);

        Assert.Same(first.GraphOf(body), second.GraphOf(body));
        Assert.Same(first.GraphOf(body), graphs.GraphOf(body));
    }

    [Fact]
    public void ConsumersUseTheGraphsTheyAreGiven()
    {
        var built = new List<object>();
        var graphs = new FlowGraphs(build: (root, introducer, introduced) =>
        {
            built.Add(root);
            return FlowGraphBuilder.Build(root, introducer, introduced, null);
        });
        var f = new LifetimeFragments();
        var source = f.Local("source", f.DisciplinedValue("class", SubstructuralDiscipline.Linear));
        var body = HandBuiltModel.Block(LifetimeFragments.Declare(source, LifetimeFragments.Fresh(source.Type)));
        var integer = f.Model.Type("Int32");
        var lifted = HandBuiltModel.Block(new ReturnStatement(HandBuiltModel.Literal(integer, 1), integer));
        var method = new Method("Lifted", integer, [], default) { Body = lifted };

        Assert.Equal(LifetimeRelease.AtExit, LocalLifetimes.Plan(graphs, body).ReleaseOf(source));
        Assert.Equal([body], built);
        var ownership = f.Model.Context(new OwnershipCheckAnalyzer(), new DiagnosticBag(), body, graphs: graphs);
        var results = OwnershipResults.Of(ownership);
        Assert.Equal(Holder.Owner, results.TierOf(source));
        _ = new LiftedReturns(graphs).Of(method);
        Assert.Equal([body, lifted], built);

        var context = f.Model.Context(new DefiniteAssignmentAnalyzer(), new DiagnosticBag(), body, graphs: graphs);
        Assert.Same(graphs.GraphOf(body), context.GraphOf(body));
        Assert.Same(graphs.GraphOf(lifted), context.GraphOf(lifted));

        Assert.Equal([body, lifted], built);
        Assert.NotSame(graphs, f.Model.Context(new DefiniteAssignmentAnalyzer(), new DiagnosticBag(), body).Graphs);
    }

    [Fact]
    public void SharingOneGraphValueKeepsItsGraphsAcrossReads()
    {
        var model = new HandBuiltModel();
        var other = new HandBuiltModel();
        var body = HandBuiltModel.Block();
        var graphs = new FlowGraphs(model.Model);
        var unrelated = new FlowGraphs(other.Model);
        var analysed = graphs.GraphOf(body);

        Assert.Same(analysed, graphs.GraphOf(body));
        Assert.NotSame(analysed, unrelated.GraphOf(body));
        Assert.Same(analysed, graphs.GraphOf(body));
    }

    [Fact]
    public void ACompilesGraphsResolveASourceBodyToItsMember()
    {
        var model = new HandBuiltModel();
        var assembly = model.Model.AddSelfAssembly("Probe", isLibrary: false);
        var body = HandBuiltModel.Block();
        var method = new Method("Main", model.Type("Void"), [], default) { Body = body };
        assembly.CompilationUnits.Add(new CompilationUnit { SourcePath = "probe.mist", HasTopLevelStatements = true, TopLevelMethod = method });
        var loose = new FlowGraphs();

        var graphs = new FlowGraphs(model.Model);

        Assert.Same(method, graphs.MemberOf(body));
        Assert.Null(graphs.MemberOf(HandBuiltModel.Block()));
        Assert.Null(loose.MemberOf(body));
    }

    [Fact]
    public void AStandaloneExpressionGraphCannotReplaceALambdasParameterIntroductions()
    {
        var integer = new HandBuiltModel().Type("Int32");
        var parameter = new LocalVariable("n", integer);
        var result = new LocalReferenceExpression(HandBuiltModel.Node(), parameter);
        var lambda = new LambdaExpression(HandBuiltModel.Node(), [parameter], result, null, false, integer);
        var graphs = new FlowGraphs();
        var standalone = graphs.GraphOf(result);

        var nested = graphs.GraphOf(lambda).Nested[lambda];

        Assert.NotSame(standalone, nested);
        Assert.Same(nested, graphs.GraphOf(result));
        Assert.Contains(nested.Entry.Steps, step => step.Kind == FlowStepKind.Introduce && ReferenceEquals(step.Variable, parameter));
    }

    [Fact]
    public void NestedBodiesShareTheGraphsThatIntroduceTheirParametersEvenWhenRequestedFirst()
    {
        var model = new HandBuiltModel();
        var integer = model.Type("Int32");
        var local = new LocalVariable("n", integer);
        var functionBody = HandBuiltModel.Block();
        var function = new LocalFunctionStatement(new Method("Inner", integer, [], default) { Body = functionBody }, [local]);
        var lambdaLocal = new LocalVariable("x", integer);
        var lambdaBody = HandBuiltModel.Block();
        var lambda = new LambdaExpression(HandBuiltModel.Node(), [lambdaLocal], null, lambdaBody, false, integer);
        var asyncBody = HandBuiltModel.Block();
        var asyncBlock = new AsyncBlockExpression(HandBuiltModel.Node(), asyncBody, integer, false);
        var body = HandBuiltModel.Block(function, new ExpressionStatement(lambda), new ExpressionStatement(asyncBlock));
        var assembly = model.Model.AddSelfAssembly("Probe", isLibrary: false);
        var main = new Method("Main", integer, [], default) { Body = body };
        assembly.CompilationUnits.Add(new CompilationUnit { SourcePath = "probe.mist", HasTopLevelStatements = true, TopLevelMethod = main });
        var graphs = new FlowGraphs(model.Model);

        var nested = graphs.GraphOf(functionBody);
        var lambdaGraph = graphs.GraphOf(lambdaBody);
        var graph = graphs.GraphOf(body);

        Assert.Same(nested, graph.Nested[function]);
        Assert.Same(lambdaGraph, graph.Nested[lambda]);
        Assert.Same(graphs.GraphOf(asyncBody), graph.Nested[asyncBlock]);
        Assert.Contains(nested.Entry.Steps, step => step.Kind == FlowStepKind.Introduce && ReferenceEquals(step.Variable, local));
        Assert.Contains(graph.Nested[lambda].Entry.Steps, step => step.Kind == FlowStepKind.Introduce && ReferenceEquals(step.Variable, lambdaLocal));
    }
}