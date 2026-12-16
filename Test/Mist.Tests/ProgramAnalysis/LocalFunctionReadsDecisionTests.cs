using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.PatternAssignmentFixture;

namespace Mist.Tests.ProgramAnalysis;

/// <summary>
/// The enclosing storage each local function reads (local-functions Requirement 5.2): its own captures, those a
/// lambda or async block inside it creates, and those of every function it enters, to a fixpoint; never its own
/// names, a nested function it only declares, or the storage receiver of a field it reads.
/// </summary>
[Trait("Tier", "2")]
public sealed class LocalFunctionReadsDecisionTests
{
    private readonly PatternAssignmentFixture fixture = new();

    [Theory]
    [InlineData("lambda")]
    [InlineData("async")]
    public void AClosureCreatedInsideTheFunctionContributesItsCaptures(string kind)
    {
        var captured = fixture.Variable("captured");
        var function = fixture.Function(fixture.Wrap(kind, HandBuiltModel.Block(Use(Read(captured)))));

        var reads = ReadsOf(HandBuiltModel.Block(function));

        Assert.Equal(["captured"], Names(reads, function));
    }

    [Fact]
    public void EveryFunctionOnAChainOrCycleReadsWhatAnyFunctionItReachesReads()
    {
        var first = fixture.Variable("first");
        var last = fixture.Variable("last");
        var (a, aBody) = Declared("A");
        var (b, bBody) = Declared("B");
        var (c, cBody) = Declared("C");
        aBody.Statements = [Use(Read(first)), Use(fixture.Call(b))];
        bBody.Statements = [Use(fixture.Reference(c))];
        cBody.Statements = [Use(Read(last)), Use(fixture.Call(a))];

        var reads = ReadsOf(HandBuiltModel.Block(a, b, c));

        Assert.Equal(["first", "last"], Names(reads, a));
        Assert.Equal(["first", "last"], Names(reads, b));
        Assert.Equal(["first", "last"], Names(reads, c));
    }

    [Fact]
    public void ANestedFunctionContributesOnlyWhenEnteredAndNotTheEnteringFunctionsOwnLocals()
    {
        var captured = fixture.Variable("captured");
        var idleCapture = fixture.Variable("idle");
        var own = fixture.Variable("own");
        var inner = fixture.Function(HandBuiltModel.Block(Use(Read(own)), Use(Read(captured))), "Inner");
        var idle = fixture.Function(HandBuiltModel.Block(Use(Read(idleCapture))), "Idle");
        var outer = fixture.Function(HandBuiltModel.Block(
            new LocalDeclarationStatement(own, HandBuiltModel.Literal(fixture.Integer, 1L)), inner, idle, Use(fixture.Call(inner))), "Outer");

        var reads = ReadsOf(HandBuiltModel.Block(outer));

        Assert.Equal(["captured"], Names(reads, outer));
        Assert.Equal(["captured", "own"], Names(reads, inner));
        Assert.Equal(["idle"], Names(reads, idle));
    }

    [Fact]
    public void AFieldReadIsTheFieldsPathNotItsStorageReceiverOrAWrittenSibling()
    {
        var (point, first, second) = fixture.StructVariable();
        var write = Use(new AssignmentExpression(HandBuiltModel.Node(), FieldRead(point, second),
            HandBuiltModel.Literal(fixture.Integer, 1L), fixture.Integer));
        var function = fixture.Function(HandBuiltModel.Block(write, Use(FieldRead(point, first))));

        var reads = ReadsOf(HandBuiltModel.Block(function));

        Assert.Equal(["point.first"], Names(reads, function));
    }

    private (LocalFunctionStatement Function, Block Body) Declared(string name)
    {
        var body = HandBuiltModel.Block();
        return (fixture.Function(body, name), body);
    }

    private static IReadOnlyDictionary<Method, IReadOnlySet<LocalStoragePath>> ReadsOf(Block body)
    {
        return LocalFunctionReads.Of(FlowGraphBuilder.Build(body));
    }

    private static string[] Names(IReadOnlyDictionary<Method, IReadOnlySet<LocalStoragePath>> reads, LocalFunctionStatement function)
    {
        return [.. reads[function.Function].Select(path => path.Name).Order(StringComparer.Ordinal)];
    }
}