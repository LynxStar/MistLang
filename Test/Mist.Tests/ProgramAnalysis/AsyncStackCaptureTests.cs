using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.FrameFragments;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class AsyncStackCaptureTests
{
    private readonly FrameFragments f = new();

    [Theory]
    [InlineData("async block")]
    [InlineData("async operand")]
    public void ATaskThatReadsAnEnclosingRefStructIsRefusedAtTheRead(string task)
    {
        var span = Local("s", f.Span);
        var body = HandBuiltModel.Block(Declare(span, f.Stackalloc()), Run(Task(task, Ref(span, 37))));

        var diagnostic = Assert.Single(f.Model.Analyze(new EscapeAnalyzer(), body));

        Assert.Equal("MIST0269", diagnostic.Number.Value);
        Assert.Contains($"ref struct variable 's' in a {task}", diagnostic.Message, StringComparison.Ordinal);
        Assert.Equal(38, diagnostic.Position().Start.Column);
    }

    [Fact]
    public void ARefStructDeclaredInsideTheTaskIsItsOwn()
    {
        var span = Local("s", f.Span);
        var inside = new AsyncBlockExpression(
            HandBuiltModel.Node(), HandBuiltModel.Block(Declare(span, f.Stackalloc()), Run(Ref(span))), f.Model.Type("Task"), isValueTask: false);

        Assert.Empty(f.Model.Analyze(new EscapeAnalyzer(), HandBuiltModel.Block(Run(inside))));
    }

    [Theory]
    [InlineData("async block")]
    [InlineData("async operand")]
    public void ARefLocalOfAnOrdinaryValueIsLeftToTheBackendsReplay(string task)
    {
        var alias = new LocalVariable("alias", f.Model.Type("Int32")) { IsRef = true };

        Assert.Empty(f.Model.Analyze(new EscapeAnalyzer(), HandBuiltModel.Block(Run(Task(task, Ref(alias))))));
    }

    [Fact]
    public void OneReadInsideNestedClosuresIsReportedOnce()
    {
        var span = Local("s", f.Span);
        var type = f.Model.Type("Task");
        var lambda = new LambdaExpression(
            HandBuiltModel.Node(), [], Task("async operand", Ref(span, 37)), null, false, f.Model.Interner.GetOrCreateFunctionType([], type));
        var body = HandBuiltModel.Block(Declare(span, f.Stackalloc()), Run(lambda));

        Assert.Contains("in a lambda", Assert.Single(f.Model.Analyze(new EscapeAnalyzer(), body)).Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AnAsyncThatOnlyKeepsATaskFromBeingAwaitedCapturesNothing()
    {
        var span = Local("s", f.Span);
        var body = HandBuiltModel.Block(
            Declare(span, f.Stackalloc()), Run(new AsyncExpression(HandBuiltModel.Node(), Ref(span), f.Model.Type("Task"), isLift: false)));

        Assert.Empty(f.Model.Analyze(new EscapeAnalyzer(), body));
    }

    private Expression Task(string form, Expression read)
    {
        var type = f.Model.Type("Task");
        return form == "async block"
            ? new AsyncBlockExpression(HandBuiltModel.Node(), HandBuiltModel.Block(Run(read)), type, isValueTask: false)
            : new AsyncExpression(HandBuiltModel.Node(), read, type, isLift: true);
    }
}