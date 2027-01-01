using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.PatternAssignmentFixture;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class NestedCallsTests
{
    private readonly PatternAssignmentFixture fixture = new();

    [Fact]
    public void AConversionAndACallReachTheSameSiblingEvenInACycle()
    {
        var first = fixture.Function(HandBuiltModel.Block(), "First");
        var second = fixture.Function(HandBuiltModel.Block(Use(fixture.Call(first))), "Second");
        var call = fixture.Call(second);
        var conversion = fixture.Reference(second);
        first.Body.Statements = [Use(call), Use(conversion)];
        var root = HandBuiltModel.Block(Use(fixture.Call(first)), first, second);
        var graphs = new FlowGraphs();
        var graph = graphs.GraphOf(root);
        var nested = graphs.NestedOf(root);

        Assert.Same(nested, graphs.WithOwnership(OwnershipReading.Declared).NestedOf(root));
        Assert.Same(second, nested.DeclarationAt(call));
        Assert.Same(second, nested.DeclarationAt(conversion));
        Assert.Null(nested.DeclarationAt(second));
        Assert.Same(second.Function, Assert.Single(nested.Source.HandedOn));
        Assert.Same(second.Function, Assert.Single(nested.Source[first].Calls));
        Assert.Same(second, nested.ReferencesIn(graph.Nested[first])[call.Receiver]);
        Assert.Equal([first, second], nested.LaunchedBy(graph, first));
    }

    [Fact]
    public void ADelegateConversionReachesASiblingOnlyWithinTheScopeThatDeclaresIt()
    {
        var sibling = fixture.Function(HandBuiltModel.Block(), "Sibling");
        var conversion = fixture.Reference(sibling);
        var inner = fixture.Function(HandBuiltModel.Block(Use(conversion)), "Inner");
        var outer = fixture.Function(HandBuiltModel.Block(inner, Use(fixture.Call(inner))), "Outer");
        var root = HandBuiltModel.Block(outer, sibling);
        var graphs = new FlowGraphs();
        var graph = graphs.GraphOf(root);
        var nested = graphs.NestedOf(root);

        Assert.Equal([outer, inner, sibling], nested.LaunchedBy(graph, outer));
        Assert.Same(inner, Assert.Single(nested.LaunchedBy(graph.Nested[outer], inner)));
        Assert.DoesNotContain(conversion, nested.ReferencesIn(nested[inner]).Keys);
    }

    [Fact]
    public void ADeadCallStillCountsForCapturedWritesButCannotLaunchTheCallee()
    {
        var captured = fixture.Variable("outer");
        var own = fixture.Variable("own");
        var writer = fixture.Function(HandBuiltModel.Block(Write(captured), new LocalDeclarationStatement(own, null), Write(own)), "Writer");
        var caller = fixture.Function(HandBuiltModel.Block(new ReturnStatement(null, fixture.Integer), Use(fixture.Call(writer))), "Caller");
        var root = HandBuiltModel.Block(caller, writer);
        var graphs = new FlowGraphs();
        var nested = graphs.NestedOf(root);

        Assert.Same(writer.Function, Assert.Single(nested.Source[caller].Calls));
        Assert.Same(captured, Assert.Single(nested.Source[writer].Writes));
        Assert.Same(caller, Assert.Single(nested.LaunchedBy(graphs.GraphOf(root), caller)));
        Assert.Same(writer, nested.ReferencesIn(graphs.GraphOf(root))[writer]);
        Assert.Null(nested.LaunchAt(graphs.GraphOf(root), writer));
    }

    [Fact]
    public void AClosedMethodSelectsTheDeclarationWithoutChangingTheIdentityAtEntry()
    {
        var function = fixture.Function(HandBuiltModel.Block());
        var closed = new Method("Read", fixture.Integer, [], default) { SourceDeclaration = function.Function };
        var receiver = new MethodReferenceExpression(HandBuiltModel.Node(), closed);
        var call = new InvocationExpression(HandBuiltModel.Node(), receiver, [], fixture.Integer, closed, []);
        var root = HandBuiltModel.Block(Use(call), function);
        var graphs = new FlowGraphs();
        var nested = graphs.NestedOf(root);

        Assert.Same(function, nested.DeclarationAt(call));
        Assert.Null(nested.DeclarationAt(receiver));
        Assert.Same(function.Function, nested.Source.At(call).Selected);
        Assert.Same(function, nested.ReferencesIn(graphs.GraphOf(root))[receiver]);
        Assert.Empty(nested.Source.HandedOn);
        Assert.Null(nested.LaunchAt(graphs.GraphOf(root), call));
    }
}