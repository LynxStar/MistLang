using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class ExitDropEndedValueTests
{
    private readonly LifetimeFragments f = new();

    [Theory]
    [InlineData("Borrowed", "lent held")]
    [InlineData("Owner", "held")]
    public void AnInferredTierNamesTheHolderThatOwesTheExitDrop(string tier, string end)
    {
        var local = f.Local("held");
        var made = f.New(1);
        var body = HandBuiltModel.Block(Declare(local, made));
        var tiers = new LocalTiers(asked => ReferenceEquals(asked, local) ? Enum.Parse<Holder>(tier) : null, _ => null);

        var exit = Assert.Single(LocalLifetimes.Releases(new FlowGraphs(), body, member: null, tiers: tiers));

        Assert.Equal(end, exit.Name);
        Assert.Same(made.Node, exit.At);
    }

    [Fact]
    public void ADiscardedResultsEndIsAnExitDrop()
    {
        var call = f.Call(f.Make);

        var exit = Assert.Single(LocalLifetimes.Releases(new FlowGraphs(), HandBuiltModel.Block(Run(call)), member: null));

        Assert.Same(f.Token.MethodsList.Single(method => method.Name == "Drop"), exit.Drop);
        Assert.Same(call.Node, exit.At);
    }

    [Theory]
    [InlineData("statement", "discarded task")]
    [InlineData("loop-step", "discarded result")]
    [InlineData("void-lambda", "discarded result")]
    [InlineData("async-void-lambda", "discarded task")]
    public void ADiscardedValueTasksPayloadDropIsAnExitDropEffect(string site, string end)
    {
        var pending = new AsyncBlockExpression(HandBuiltModel.Node(), HandBuiltModel.Block(), f.ValueTaskOf(f.Token), isValueTask: true);
        object root = site switch
        {
            "statement" => HandBuiltModel.Block(Run(pending)),
            "loop-step" => HandBuiltModel.Block(new ForStatement(null, f.Condition(), pending, HandBuiltModel.Block())),
            "void-lambda" => new LambdaExpression(HandBuiltModel.Node(), [], pending, null, false, f.Model.Interner.GetOrCreateFunctionType([], f.Void)),
            _ => new LambdaExpression(HandBuiltModel.Node(), [], pending, null, false,
                f.Model.Interner.GetOrCreateFunctionType([], f.Model.Interner.GetOrCreateConstructedType(f.Model.Type("Task<>"), [f.Void])))
            {
                IsAsync = true,
            },
        };

        var graphs = new FlowGraphs(f.Model.Model, ownership: OwnershipReading.Declared);
        var exit = Assert.Single(LocalLifetimes.ReleaseEffects(graphs, root, member: null));
        var releases = LocalLifetimes.Releases(graphs, root, member: null).ToList();

        Assert.Collection(releases, wait => Assert.True(wait.IsAwait), payload => Assert.Equal(exit, payload));
        Assert.All(releases, release => Assert.Same(pending, release.Holder));

        Assert.Equal(end, exit.Name);
        Assert.Same(f.Token.MethodsList.Single(method => method.Name == "Drop"), exit.Drop);
        Assert.Same(pending.Node, exit.At);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ADiscardedTasksResultDropIsAnExitEffect(bool named)
    {
        var task = f.TaskOf(f.Shared);
        var method = new Method("Start", task, [], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink };
        var started = new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), method), [], task, method, [])
        {
            InAsyncContext = true,
        };
        var body = HandBuiltModel.Block(named ? Declare(f.Local("held", task), started) : Run(started));

        Assert.Same(f.Shared.MethodsList[0], Assert.Single(LocalLifetimes.ReleaseEffects(new FlowGraphs(), body, null)).Drop);
    }

    [Fact]
    public void ADiscardedValueTaskWithNoPayloadDropOwesOnlyItsAwait()
    {
        var pending = new AsyncBlockExpression(HandBuiltModel.Node(), HandBuiltModel.Block(), f.ValueTaskOf(f.Int32), isValueTask: true);
        var body = HandBuiltModel.Block(Run(pending));

        var exit = Assert.Single(LocalLifetimes.Releases(new FlowGraphs(), body, member: null));

        Assert.True(exit.IsAwait);
        Assert.Empty(LocalLifetimes.ReleaseEffects(new FlowGraphs(), body, member: null));
    }

    [Fact]
    public void AMovingPatternsBindingReleaseIsAnExitDrop()
    {
        var source = f.Local("source", f.Optional(f.Token), OwnershipKind.Owned);
        var binding = f.Local("binding", f.Token, OwnershipKind.Owned);
        var pattern = new TypeTestPattern(HandBuiltModel.Node(), f.Token, binding) { MovesScrutinee = true };
        var test = new IsPatternExpression(HandBuiltModel.Node(), Ref(source), pattern, f.Boolean);
        var body = HandBuiltModel.Block(Declare(source, f.New(1)), new IfStatement(test, HandBuiltModel.Block(), null));

        var exits = LocalLifetimes.Releases(new FlowGraphs(), body, member: null).ToList();

        Assert.Contains(exits, exit => exit.Name == "binding" && ReferenceEquals(exit.At, pattern.Node));
    }

    [Theory]
    [InlineData("if", true, 1)]
    [InlineData("switch", true, 1)]
    [InlineData("if", false, 0)]
    [InlineData("switch", false, 0)]
    public void APatternsNameForARelevantCallResultIsAnExitDrop(string form, bool fresh, int drops)
    {
        var binding = f.Local("binding", f.Shared);
        var pattern = new TypeTestPattern(HandBuiltModel.Node(), f.Shared, binding);
        Expression matched = fresh ? f.Call(new Method("MakeShared", f.Shared, [], new MemberModifiers { IsStatic = true })) : Ref(f.Local("kept", f.Shared));
        var zero = HandBuiltModel.Literal(f.Int32, 0);
        Statement statement = form == "if"
            ? new IfStatement(new IsPatternExpression(HandBuiltModel.Node(), matched, pattern, f.Boolean), HandBuiltModel.Block(), null)
            : Return(new SwitchExpression(HandBuiltModel.Node(), matched, [new SwitchArm(HandBuiltModel.Node(), pattern, null, zero)], f.Int32));

        var exits = LocalLifetimes.ReleaseEffects(new FlowGraphs(), HandBuiltModel.Block(statement), member: null).Where(exit => ReferenceEquals(exit.At, pattern.Node)).ToList();

        Assert.Equal(drops, exits.Count);
        Assert.All(exits, exit => Assert.Same(f.Shared.MethodsList.Single(method => method.Name == "Drop"), exit.Drop));
    }

    [Fact]
    public void AFreshReceiverOfAStatementIsOneLentReceiverExitDrop()
    {
        var made = f.New(1);

        var exit = Assert.Single(LocalLifetimes.Releases(new FlowGraphs(), HandBuiltModel.Block(Run(f.CallOn(made, conditional: false))), member: null));

        Assert.Equal("lent receiver", exit.Name);
        Assert.Same(made.Node, exit.At);
    }

    [Theory]
    [InlineData("declaration", 1)]
    [InlineData("if", 1)]
    public void AFreshReceiverIsAnExitDropWhereTheBackendHoldsIt(string root, int drops)
    {
        var call = f.CallOn(f.New(1), conditional: false);
        Statement statement = root == "declaration" ? Declare(f.Local("kept", f.Int32), call) : new IfStatement(call, HandBuiltModel.Block(), null);

        Assert.Equal(drops, LocalLifetimes.Releases(new FlowGraphs(), HandBuiltModel.Block(statement), member: null).Count(exit => exit.Name == "lent receiver"));
    }

    [Fact]
    public void ASettersExpressionBodyEndsItsDiscardedResultAsTheBlockFormDoes()
    {
        var call = f.Call(f.Make);
        var property = new Property("Slot", f.Int32, default) { Setter = new PropertyAccessor { ExpressionBody = call } };

        var exit = Assert.Single(LocalLifetimes.Releases(new FlowGraphs(), call, property));

        Assert.Equal("discarded result", exit.Name);
        Assert.Same(call.Node, exit.At);
        Assert.Empty(LocalLifetimes.Releases(new FlowGraphs(), call, new Property("Slot", f.Int32, default) { Getter = new PropertyAccessor { ExpressionBody = call } }));
    }

    [Theory]
    [InlineData("getter", 1)]
    [InlineData("initializer", 0)]
    public void AReceiverInAnExpressionBodyIsAnExitDropWhereTheBackendHoldsIt(string root, int drops)
    {
        var made = f.New(1);
        var call = f.CallOn(made, conditional: false);
        var member = root == "getter" ? new Property("Read", f.Int32, default) { Getter = new PropertyAccessor { ExpressionBody = call } } : null;

        Assert.Equal(drops, LocalLifetimes.Releases(new FlowGraphs(), call, member).Count(exit => exit.Name == "lent receiver" && ReferenceEquals(exit.At, made.Node)));
    }
}